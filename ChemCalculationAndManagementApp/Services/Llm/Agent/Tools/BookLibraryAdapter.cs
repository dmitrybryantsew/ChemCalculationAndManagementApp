using System;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services.Retrieval;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent.Tools
{
    /// <summary>
    /// Adapts <see cref="BookLibrary"/> to the tool-facing <see cref="IBookSearchStore"/>.
    ///
    /// The library is already free of MAUI APIs, so this adapter does not exist to hide a platform
    /// dependency — it exists to keep the dependency pointing one way. The retrieval layer must not
    /// know that an agent consumes it, or the next consumer (a search box, a citation panel) would
    /// have to go through the agent to reach it.
    /// </summary>
    public sealed class BookLibraryAdapter : IBookSearchStore
    {
        private readonly BookLibrary _library;

        public BookLibraryAdapter(BookLibrary library)
        {
            _library = library ?? throw new ArgumentNullException(nameof(library));
        }

        /// <summary>
        /// Synchronous work behind an async signature, matching the store's contract.
        ///
        /// The first call builds the index and can take a noticeable moment on a phone; every call
        /// after it is a dictionary lookup. It runs on the calling thread rather than being pushed to
        /// the pool, because the caller is already off the UI thread and a hop would only add latency
        /// to the common case to hide the cost of the rare one.
        /// </summary>
        public Task<BookSearchResult> SearchAsync(
            string query,
            int limit,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_library.Search(query, limit));
        }
    }
}
