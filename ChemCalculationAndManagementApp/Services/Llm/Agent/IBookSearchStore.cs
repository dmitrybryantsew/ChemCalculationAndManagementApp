using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services.Retrieval;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// The book-retrieval view the tools work against.
    ///
    /// The same shape and the same two reasons as <see cref="IPersonalOrganizerStore"/>: the agent
    /// layer is compiled by the test project under plain <c>net9.0</c> where no MAUI file APIs exist,
    /// and the surface an agent can reach should be a short list you can read rather than "whatever
    /// the library exposes today".
    ///
    /// Separate from the organizer store rather than folded into it, because the two answer different
    /// questions. <c>search_organizer</c> finds *records* — "which book am I reading". This finds
    /// *passages inside* a book — "what does this book say about X". The organizer's scoring matches
    /// title, description and notes; it never reads book text, so it cannot answer the second question
    /// at all, however good the book metadata is.
    /// </summary>
    public interface IBookSearchStore
    {
        /// <summary>
        /// Finds passages in the library matching a question, best first.
        /// </summary>
        /// <param name="query">Free text — a question, not keywords. Stopwords are dropped by the index.</param>
        /// <param name="limit">Maximum passages. Keep small: passages become prompt text.</param>
        Task<BookSearchResult> SearchAsync(
            string query,
            int limit,
            CancellationToken cancellationToken = default);
    }
}
