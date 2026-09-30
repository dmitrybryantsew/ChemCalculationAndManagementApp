using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent.Tools
{
    /// <summary>
    /// Finds records in the personal organizer.
    ///
    /// This is the "read data from an on-device source" half of the voice-agent pipeline. It is a
    /// read-only tool, so it runs without confirmation — the worst case is a useless list, not lost
    /// data.
    ///
    /// The result is always marked self-contained. That is a deliberate latency decision: the
    /// output is a formatted list produced by deterministic C#, so it is already accurate and
    /// already readable, and sending it back through the model to be re-phrased would cost a second
    /// full prefill — tens of seconds on this device — to arrive at the same facts, only with a
    /// chance of the model miscounting them.
    /// </summary>
    public sealed class SearchOrganizerTool : ILlmTool
    {
        /// <summary>
        /// Capped hard. Every returned record is prompt text, and on this device prompt text is
        /// measured in seconds. Five results is enough to disambiguate and cheap enough to afford.
        /// </summary>
        private const int MaxResults = 5;

        private readonly IPersonalOrganizerStore _store;

        public SearchOrganizerTool(IPersonalOrganizerStore store)
        {
            _store = store;
        }

        public string Name => "search_organizer";

        /// <summary>
        /// Names the reading-position case explicitly. The previous wording ("Search the user's
        /// personal organizer records by text. Use for questions about their books, tasks, projects
        /// or notes.") left "what page am I on in Dune?" to be claimed by <c>set_book_progress</c>,
        /// which is the one tool that must not answer it. Measured on device 2026-09-29.
        /// </summary>
        public string Description =>
            "Look up the user's own records by text: books and the page they are on, tasks, "
            + "projects and notes. Use for any question about what the user has, is reading, or has "
            + "to do.";

        /// <summary>
        /// <c>kind</c> is an enum with an explicit <c>any</c> member rather than being optional.
        ///
        /// This is a workaround with a reason: the GBNF grammar requires every declared parameter,
        /// so an optional parameter would be forced on the model anyway — it would have to invent a
        /// value. Declaring the escape hatch as a legal enum value makes that forced choice a
        /// meaningful one.
        /// </summary>
        public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "query": {
              "type": "string",
              "description": "Words to match against title and description"
            },
            "kind": {
              "type": "string",
              "enum": ["any", "book", "task", "project", "note", "link", "resource", "learning", "media", "document"],
              "description": "Restrict to one record kind"
            }
          },
          "required": ["query", "kind"]
        }
        """;

        public bool RequiresConfirmation => false;

        public async Task<LlmToolResult> InvokeAsync(
            LlmToolInvocation invocation,
            CancellationToken cancellationToken = default)
        {
            var query = invocation.GetString("query")?.Trim() ?? string.Empty;
            var kind = invocation.GetString("kind")?.Trim();

            if (string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(kind))
            {
                return LlmToolResult.Fail("A search needs either a query or a kind.");
            }

            var normalizedKind = NormalizeKind(kind);

            var matches = await _store.SearchAsync(
                query, normalizedKind, MaxResults, cancellationToken);

            // The `kind` enum offers words the stored taxonomy does not use, `book` most of all:
            // PersonalOrganizerKinds has no Book member and the classifier files a book as Media or
            // Learning. So an empty result is far more likely to mean "that is not a stored kind"
            // than "there is no such record", and reporting the negative would answer the user's
            // question with something simply untrue. Retry without the filter and *say so*.
            // SetBookProgressTool.ResolveAsync already falls back the same way, for the same reason.
            var fellBackFromKind = false;
            if (matches.Count == 0 && normalizedKind is not null && !string.IsNullOrWhiteSpace(query))
            {
                matches = await _store.SearchAsync(query, null, MaxResults, cancellationToken);
                fellBackFromKind = matches.Count > 0;
            }

            if (matches.Count == 0)
            {
                // Returning the negative result as a success is intentional. "Nothing matched" is
                // information, not an error, and modelling it as a failure would push the agent
                // into a retry loop that cannot succeed.
                //
                // Self-contained, because this sentence is already the answer. It was not, and the
                // cost was measured: the agent sent it back through the model for rephrasing, which
                // took 67 s and produced "I don't have any book records available." -- an answer that
                // implies an empty organizer while records are stored, and strictly worse than the
                // tool's own text. Anything already written for the user belongs to the user.
                return LlmToolResult.Ok(
                    string.IsNullOrWhiteSpace(normalizedKind)
                        ? $"No records matched \"{query}\"."
                        : $"No {normalizedKind} records matched \"{query}\".",
                    selfContained: true);
            }

            var sb = new StringBuilder();
            sb.Append("Found ").Append(matches.Count);

            if (fellBackFromKind)
            {
                sb.Append($" (nothing is filed as \"{normalizedKind}\"; searched every kind)");
            }

            if (matches.Count == MaxResults)
            {
                // Say so, rather than implying this is everything. A silently truncated list is how
                // a user concludes their data is missing.
                sb.Append(" (at least; results are capped)");
            }

            sb.AppendLine(" matching record(s):");

            foreach (var item in matches)
            {
                sb.Append("- ").AppendLine(item.Describe());
            }

            return LlmToolResult.Ok(sb.ToString().TrimEnd(), selfContained: true);
        }

        /// <summary>
        /// Maps the model's <c>kind</c> onto the store's filter. <c>any</c> becomes null.
        ///
        /// Nothing is folded here, despite what this comment used to claim. The enum offers words the
        /// stored taxonomy does not use, so the mismatch is handled by *retrying without the filter*
        /// in <see cref="InvokeAsync"/> rather than by translating one word into another — a
        /// translation would have to pick a single kind (`book` to `Media`) and would then be wrong
        /// for every book filed as `Learning`.
        /// </summary>
        private static string? NormalizeKind(string? kind)
        {
            if (string.IsNullOrWhiteSpace(kind)
                || kind.Equals("any", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return kind.Trim();
        }
    }
}
