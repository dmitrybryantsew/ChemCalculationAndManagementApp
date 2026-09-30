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
        ///
        /// Every value here must be either a kind the store can hold or a word
        /// <see cref="ResolveKinds"/> translates into one. Measured 2026-09-30, the list failed both
        /// ways: <c>book</c> is not a stored kind (see <see cref="ResolveKinds"/>), and
        /// <c>plan</c>, <c>idea</c>, <c>account</c> and <c>finance</c> are emitted by
        /// <c>PersonalOrganizerClassifier</c> but were unreachable by any filter. <c>plan</c> and
        /// <c>idea</c> are added here.
        ///
        /// <c>account</c> is still left out, and the reason changed on 2026-09-30 when the store
        /// began withholding sensitive records. <c>PersonalOrganizerClassifier</c> forces
        /// <c>Account</c> onto every record it flags sensitive, so a filter for it can now only ever
        /// return withheld stubs — a grammar slot and a result slot spent telling the model about a
        /// record it is not allowed to read.
        ///
        /// <c>finance</c> is the one entry here that is a gap rather than a decision. Those records
        /// are ordinary and readable — the classifier files anything mentioning an invoice, payment,
        /// bank, card, budget or price as <c>Finance</c> — so "what are my invoices" has no filter
        /// that means it. It is left out only because adding an enum member without re-running the
        /// device selection probe is how the <c>book</c> defect got in, and that probe has not been
        /// run for this word.
        ///
        /// <c>contact</c> is left out too: the classifier declares the kind but never emits it.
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
              "enum": ["any", "book", "task", "project", "plan", "idea", "note", "link", "resource", "learning", "media", "document"],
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

            var kinds = ResolveKinds(kind);

            // The model's own word, kept for the sentences below — but only when it actually narrowed
            // the search. `any` resolves to no filter, and it is not a kind the user asked about, so a
            // no-match answer must read "No records matched", never "No any records matched".
            var kindWord = kinds is null ? null : kind;

            var matches = await _store.SearchAsync(
                query, kinds, MaxResults, cancellationToken);

            // The filter can still miss even after translation: the taxonomy is user data and will
            // not always cooperate, and a cloud provider can emit a kind this app does not store. So
            // an empty result is more likely to mean "that is not a stored kind" than "there is no
            // such record", and reporting the negative would answer the user's question with
            // something simply untrue. Retry without the filter and *say so*.
            // SetBookProgressTool.ResolveAsync falls back the same way, for the same reason.
            var fellBackFromKind = false;
            if (matches.Count == 0 && kinds is not null && !string.IsNullOrWhiteSpace(query))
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
                    kindWord is null
                        ? $"No records matched \"{query}\"."
                        : $"No {kindWord} records matched \"{query}\".",
                    selfContained: true);
            }

            var sb = new StringBuilder();
            sb.Append("Found ").Append(matches.Count);

            if (fellBackFromKind)
            {
                sb.Append($" (nothing is filed as \"{kindWord}\"; searched every kind)");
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

            // Say what was withheld, and why. Without this line the answer is a list that happens to
            // contain a blank row, and the user has to guess whether the agent lost the record or is
            // declining to read it. Those are opposite conclusions from the same text, and only one
            // of them is a bug.
            var withheld = matches.Count(item => item.IsRedacted);
            if (withheld > 0)
            {
                sb.AppendLine();
                sb.AppendLine(withheld == 1
                    ? "One of these is marked sensitive, so its contents are not read out here. "
                      + "Open the Organizer to see it."
                    : $"{withheld} of these are marked sensitive, so their contents are not read out "
                      + "here. Open the Organizer to see them.");
            }

            return LlmToolResult.Ok(sb.ToString().TrimEnd(), selfContained: true);
        }

        /// <summary>
        /// Translates the model's <c>kind</c> word into the kinds the store can actually match.
        /// <c>any</c>, and a missing value, become null — "no filter".
        ///
        /// There is exactly one alias, and it is the reason this returns a set: <c>book</c>.
        /// <c>PersonalOrganizerKinds</c> has no <c>Book</c> member and
        /// <c>PersonalOrganizerClassifier</c> never emits one — a real book row is filed as
        /// <c>Media</c> or <c>Learning</c>. So "book" has to become *both*; folding it onto either
        /// one alone would be wrong for every book filed as the other.
        ///
        /// What this replaced: the impossible word was passed straight through, matched nothing, and
        /// a second unfiltered search rescued it. That worked, but it cost two searches and put
        /// "nothing is filed as \"book\"" into the answer — a sentence about this app's schema, in a
        /// reply about the user's books. Measured on device 2026-09-30: the model *did* choose
        /// <c>book</c> for "what page am I on in Dune?", so the fallback was firing on ordinary
        /// questions, not on edge cases.
        ///
        /// <c>Book</c> is accepted alongside the two real kinds because the taxonomy is user data:
        /// an imported or hand-edited row can carry a kind this app never assigns, and
        /// <see cref="SetBookProgressTool"/> already tolerates exactly that spelling.
        ///
        /// Every other value is a real kind and passes through unchanged.
        /// </summary>
        private static IReadOnlyList<string>? ResolveKinds(string? kind)
        {
            if (string.IsNullOrWhiteSpace(kind)
                || kind.Equals("any", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (kind.Equals("book", StringComparison.OrdinalIgnoreCase))
            {
                return new[] { "Book", "Media", "Learning" };
            }

            return new[] { kind.Trim() };
        }
    }
}
