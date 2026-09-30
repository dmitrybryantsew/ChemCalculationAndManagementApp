using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent.Tools
{
    /// <summary>
    /// Updates reading progress on a book in the personal organizer.
    ///
    /// This is the write half of the pipeline — the "set pages of a specific book from a prefilled
    /// table" case. It is the only mutation the agent is allowed to perform, and it is
    /// confirmation-gated: the model proposes, a human approves, this method runs.
    ///
    /// Resolution is deliberately strict. The model supplies a book <i>name</i>, not an id, because
    /// asking a 2B model to round-trip an opaque identifier is a good way to get a write aimed at
    /// the wrong record. The name is resolved against the store, and an ambiguous name fails
    /// instead of guessing — a wrong-but-plausible match is the dangerous outcome here, and
    /// "I found three books called Dune" is a recoverable answer while silently updating the wrong
    /// one is not.
    /// </summary>
    public sealed class SetBookProgressTool : ILlmTool, IResolvableLlmTool
    {
        /// <summary>
        /// How many candidates to pull when resolving a name. Higher than the search tool's cap
        /// because this feeds an ambiguity check, not a prompt.
        /// </summary>
        private const int ResolveLimit = 10;

        private readonly IPersonalOrganizerStore _store;

        public SetBookProgressTool(IPersonalOrganizerStore store)
        {
            _store = store;
        }

        public string Name => "set_book_progress";

        /// <summary>
        /// The wording is load-bearing, not decoration. A 1.7B model asked "what page am I on in
        /// Dune?" picked this tool in 8 runs out of 8 when the description was the bare sentence
        /// "Set the current page the user has read to in a book" — the words *book* and *page* were
        /// enough, and it read "set" as describing the field rather than an action. Measured on
        /// device 2026-09-29. So the description now states the *trigger* (the user must have said a
        /// page they reached) and names the tool to use instead for a lookup.
        /// </summary>
        public string Description =>
            "Record that the user has reached a new page in a book. Use only when the user says a "
            + "page they have got to, such as \"I am on page 120 of Dune\". Do not use this to look "
            + "up what page they are on -- use search_organizer for that.";

        /// <summary>
        /// <c>total_pages</c> is required by the grammar even though the model often cannot know
        /// it, so <c>0</c> is defined as "leave the existing total alone".
        ///
        /// This is a direct consequence of the grammar requiring every declared parameter. Making
        /// the parameter optional instead would be worse: the grammar cannot express an optional
        /// argument, so it would be sent anyway — only without a defined meaning for its empty
        /// value. A documented sentinel is the honest version of an unavoidable constraint.
        /// </summary>
        public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "book": {
              "type": "string",
              "description": "Book title as the user said it"
            },
            "page": {
              "type": "integer",
              "description": "Page number now reached"
            },
            "total_pages": {
              "type": "integer",
              "description": "Total pages in the book, or 0 if unknown"
            }
          },
          "required": ["book", "page", "total_pages"]
        }
        """;

        /// <summary>
        /// Always true. This tool changes stored data, and no amount of grammar makes a quantized
        /// model's reading of a title trustworthy enough to write unattended.
        /// </summary>
        public bool RequiresConfirmation => true;

        /// <summary>
        /// The outcome of matching the model's arguments against stored records. Either a single
        /// target, or the reason there is not one.
        /// </summary>
        private sealed record Resolution(OrganizerItem? Target, string? Problem, int Page, int RequestedTotal)
        {
            public static Resolution Failed(string problem) => new(null, problem, 0, 0);
        }

        /// <summary>
        /// Resolves the model's arguments against the store.
        ///
        /// Shared by <see cref="PreviewAsync"/> and <see cref="InvokeAsync"/> on purpose. If the
        /// preview and the apply could disagree, the confirmation would describe a different action
        /// from the one that runs — which is worse than having no preview at all, because the user
        /// would be approving one thing and getting another. Everything that decides what happens
        /// lives here: argument validation, the kind filter and its fallback, the ambiguity check,
        /// and the page clamp.
        /// </summary>
        private async Task<Resolution> ResolveAsync(
            LlmToolInvocation invocation,
            CancellationToken cancellationToken)
        {
            var bookName = invocation.GetString("book")?.Trim() ?? string.Empty;
            var page = invocation.GetInt("page");
            var requestedTotal = invocation.GetInt("total_pages") ?? 0;

            if (string.IsNullOrWhiteSpace(bookName))
            {
                return Resolution.Failed("No book name was supplied.");
            }

            if (page is null or < 0)
            {
                return Resolution.Failed("A page number is required, and it cannot be negative.");
            }

            var candidates = await _store.SearchAsync(
                bookName, kinds: null, ResolveLimit, cancellationToken);

            // A record whose contents were withheld is not a candidate for a write. The store blanks
            // a sensitive record's fields precisely so that nothing downstream can be decided from
            // them, and picking one here would undo that from the far end: this tool would name it
            // in the confirmation prompt and then write a page number onto it.
            //
            // It cannot be a book in practice -- PersonalOrganizerClassifier forces every sensitive
            // record to Kind = Account -- but a safety property that leans on an invariant held in
            // another file is not a safety property. The check is one predicate; the invariant is a
            // promise someone else can break.
            var readable = candidates.Where(c => !c.IsRedacted).ToList();

            var matches = readable
                .Where(c => c.Kind.Equals("Book", StringComparison.OrdinalIgnoreCase)
                            || c.Kind.Equals("Media", StringComparison.OrdinalIgnoreCase)
                            || c.Kind.Equals("Learning", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Fall back to all candidates when nothing looks like a book. The kind taxonomy is
            // user data and will not always cooperate; refusing to act because a record was filed
            // as a "Resource" would be pedantry, not safety.
            if (matches.Count == 0)
            {
                matches = readable;
            }

            if (matches.Count == 0)
            {
                return Resolution.Failed($"No book matching \"{bookName}\" was found.");
            }

            if (matches.Count > 1)
            {
                var list = string.Join("; ", matches.Take(5).Select(m => m.Describe()));

                // Addressed to the user, not the model: this text is shown verbatim by the agent
                // (and by the confirmation prompt), so "ask the user which one they mean" would be
                // an instruction aimed at the wrong reader.
                return Resolution.Failed(
                    $"\"{bookName}\" matches more than one record: {list}. "
                    + "Please say which one you mean.");
            }

            return new Resolution(matches[0], null, page.Value, requestedTotal);
        }

        /// <summary>
        /// The page and total that would be written. Shared by the preview and the apply so the
        /// clamp cannot differ between them.
        /// </summary>
        private static (int Page, int? Total) ComputeTarget(Resolution resolution)
        {
            var total = resolution.RequestedTotal > 0
                ? resolution.RequestedTotal
                : resolution.Target!.TotalPages;

            var page = total is > 0
                ? Math.Min(resolution.Page, total.Value)
                : resolution.Page;

            return (page, total);
        }

        /// <summary>
        /// Says what would happen, in terms of the record that would actually change.
        ///
        /// This is the sentence the user approves, so it names the resolved record and its current
        /// page rather than repeating the name the model supplied — "Set 'Dune' from page 10 to page
        /// 120 of 412" instead of "set_book_progress(book=Dune, page=120, total_pages=412)".
        /// </summary>
        public async Task<LlmToolPreview> PreviewAsync(
            LlmToolInvocation invocation,
            CancellationToken cancellationToken = default)
        {
            var resolution = await ResolveAsync(invocation, cancellationToken);

            if (resolution.Target is null)
            {
                return LlmToolPreview.Blocked(resolution.Problem!);
            }

            var target = resolution.Target;
            var (page, total) = ComputeTarget(resolution);

            var from = target.CurrentPage is { } current
                ? $"page {current.ToString(CultureInfo.InvariantCulture)}"
                : "no page recorded";

            var to = total is > 0
                ? $"page {page} of {total.Value}"
                : $"page {page}";

            var clampNote = page != resolution.Page
                ? $" (the model asked for {resolution.Page}; clamped to the book's length)"
                : string.Empty;

            return LlmToolPreview.Ready($"Set \"{target.Title}\" from {from} to {to}{clampNote}.");
        }

        public async Task<LlmToolResult> InvokeAsync(
            LlmToolInvocation invocation,
            CancellationToken cancellationToken = default)
        {
            var resolution = await ResolveAsync(invocation, cancellationToken);

            if (resolution.Target is null)
            {
                return LlmToolResult.Fail(resolution.Problem!);
            }

            var target = resolution.Target;
            var (page, total) = ComputeTarget(resolution);

            var updated = await _store.SetProgressAsync(
                target.StableId, page, total, cancellationToken);

            var note = page != resolution.Page
                ? $" (requested {resolution.Page}, clamped to the book's length)"
                : string.Empty;

            // Self-contained: this sentence is the finished answer. Sending it back through the
            // model to be re-phrased would cost a full prefill of the conversation plus this
            // result — tens of seconds — to reproduce a fact C# already stated exactly.
            return LlmToolResult.Ok(
                $"Updated \"{updated.Title}\" to {updated.Describe()}{note}.",
                selfContained: true);
        }
    }
}
