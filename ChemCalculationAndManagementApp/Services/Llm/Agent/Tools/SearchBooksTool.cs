using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent.Tools
{
    /// <summary>
    /// Finds passages inside the user's books.
    ///
    /// This is the other half of the reading pipeline, and it is deliberately a *different* tool from
    /// <c>search_organizer</c>. That one looks up records by title and description; this one reads the
    /// text. Asking "what page am I on in the MAUI book" and "how does the MAUI book register a
    /// navigation service" are different questions, and a single tool that answered both would have to
    /// guess which was meant from the wording.
    ///
    /// Read-only, so it runs without confirmation. The worst case is an irrelevant passage, not lost
    /// data — and the domain gate in the index exists to keep even that rare.
    ///
    /// The result is <b>not</b> self-contained, unlike <c>search_organizer</c>'s. That asymmetry is the
    /// point: the organizer returns a fact the user asked for ("Dune, page 120"), which is already the
    /// answer, whereas this returns raw book prose that still has to be read and summarised. Skipping
    /// the second model call here would paste a page of a textbook into the chat.
    /// </summary>
    public sealed class SearchBooksTool : ILlmTool
    {
        /// <summary>
        /// Three passages. Each one is prompt text, and on this device prefill is the dominant latency
        /// term, so the budget is set by what a small model can actually use rather than by how much
        /// context the book has. Three is enough for a question whose answer is spread over two
        /// neighbouring pages and cheap enough to afford on every turn.
        /// </summary>
        private const int MaxPassages = 3;

        /// <summary>
        /// Per-passage ceiling. Chunks are built to roughly a page, which can run to several thousand
        /// characters in a code-heavy book. Truncating keeps the worst case bounded instead of letting
        /// one dense page consume the whole prompt.
        /// </summary>
        private const int MaxPassageChars = 600;

        private readonly IBookSearchStore _store;

        public SearchBooksTool(IBookSearchStore store)
        {
            _store = store;
        }

        public string Name => "search_books";

        public string Description =>
            "Search the text inside the user's books for passages. Use for questions about what a "
            + "book says, explains or recommends.";

        /// <summary>
        /// Only <c>query</c>, and no optional parameters.
        ///
        /// Constrained decoding forces every declared parameter to be supplied, so a parameter that is
        /// not needed here is not free — the model would have to invent a value for it. A single
        /// required string is the whole interface the model needs, and the smaller the schema the less
        /// prefill is spent re-sending it every turn.
        /// </summary>
        public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "query": {
              "type": "string",
              "description": "The question, in the user's own words"
            }
          },
          "required": ["query"]
        }
        """;

        public bool RequiresConfirmation => false;

        public async Task<LlmToolResult> InvokeAsync(
            LlmToolInvocation invocation,
            CancellationToken cancellationToken = default)
        {
            var query = invocation.GetString("query")?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(query))
            {
                return LlmToolResult.Fail("A book search needs a question to search for.");
            }

            var result = await _store.SearchAsync(query, MaxPassages, cancellationToken);

            if (result.BookCount == 0)
            {
                // Distinct from "no match": the library is empty, so nothing was searched. Saying
                // "no passage matched" here would send the user looking for a better question when
                // the actual problem is that no book is loaded.
                //
                // Self-contained: the sentence is already the answer, and sending it back through the
                // model to rephrase costs a whole model pass (~67 s measured) to arrive at the same
                // fact with a chance of garbling it. See the no-match branch below for the full note.
                return LlmToolResult.Ok(
                    "The book library is empty, so nothing was searched. No books have been imported.",
                    selfContained: true);
            }

            if (result.Passages.Count == 0)
            {
                // Both negative cases are successes, not failures. "Nothing found" is information, and
                // modelling it as an error would push the agent into a retry loop that cannot succeed.
                //
                // Self-contained for the same reason as the branch above: this text is the answer.
                return LlmToolResult.Ok(
                    result.CoversQuery
                        ? $"No passage in the book library matched \"{query}\"."
                        : $"The book library does not cover \"{query}\" — it contains almost none of "
                          + $"those words, so nothing was searched. It holds {result.BookCount} "
                          + $"book(s). Try wording the question with terms the book would use.",
                    selfContained: true);
            }

            var sb = new StringBuilder();
            sb.Append("Found ").Append(result.Passages.Count);

            if (result.Passages.Count == MaxPassages)
            {
                // Say so rather than implying this is everything, for the same reason the organizer
                // tool does: a silently truncated list reads as "my book doesn't contain it".
                sb.Append(" (at most; passages are capped)");
            }

            sb.AppendLine(" passage(s) from the book library:");

            foreach (var passage in result.Passages)
            {
                sb.Append("- ").Append(passage.BookTitle)
                  .Append(", page ").Append(passage.Page).AppendLine(":");
                sb.AppendLine(Trim(passage.Text));
            }

            // The answer must carry the page, or the user cannot check it. Small models drop this
            // unless told, and the system prompt only says to be brief and factual.
            sb.Append("Cite the page you took the answer from.");

            return LlmToolResult.Ok(sb.ToString().TrimEnd(), selfContained: false);
        }

        /// <summary>
        /// Shortens a passage at a word boundary and marks the cut.
        ///
        /// Cutting mid-word would leave the model to guess a term's ending, which is exactly the kind
        /// of plausible-looking corruption a small model will not flag. The ellipsis is there so the
        /// model can tell a complete sentence from a truncated one.
        /// </summary>
        private static string Trim(string text)
        {
            var collapsed = text.Replace("\r\n", "\n").Trim();

            if (collapsed.Length <= MaxPassageChars)
            {
                return collapsed;
            }

            var cut = collapsed.LastIndexOf(' ', MaxPassageChars);
            if (cut < MaxPassageChars / 2)
            {
                cut = MaxPassageChars;
            }

            return string.Concat(collapsed.AsSpan(0, cut), " […]");
        }
    }
}
