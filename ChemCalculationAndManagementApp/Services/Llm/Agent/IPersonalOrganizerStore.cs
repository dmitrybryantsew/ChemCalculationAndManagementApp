using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// A view of the personal organizer that the tools work against.
    ///
    /// The tools must not depend on the SQLite repository directly. Two reasons, and the second is
    /// the important one:
    ///
    /// 1. Testability. The agent layer is compiled by the test project under plain <c>net9.0</c>,
    ///    where the MAUI data layer does not exist. An interface keeps the tool logic testable
    ///    without a database or a device.
    ///
    /// 2. Blast radius. Tools are the only place where a probabilistic system reaches stored data.
    ///    Funnelling them through a narrow, deliberate surface means the set of things an agent can
    ///    touch is a list you can read, not "whatever the repository exposes today".
    /// </summary>
    public interface IPersonalOrganizerStore
    {
        /// <summary>
        /// Finds records matching a free-text query, best match first.
        /// </summary>
        /// <param name="query">Free text, matched against title and description.</param>
        /// <param name="kinds">
        /// Optional set of exact kind filters, e.g. ["Media", "Learning"]. Null or empty means any.
        ///
        /// A **set** rather than one kind because one word the model uses does not map onto one stored
        /// kind: <c>PersonalOrganizerKinds</c> has no <c>Book</c>, so a book is filed as <c>Media</c> or
        /// <c>Learning</c>. Folding "book" onto either one alone would be wrong for every book filed as
        /// the other, which is why the filter has to be able to express both at once. Filtering here
        /// rather than in the tool matters: the caller applies <paramref name="limit"/> after ordering,
        /// so a caller-side filter would silently return fewer than <paramref name="limit"/> records.
        /// </param>
        /// <param name="limit">Maximum records to return. Keep small — results become prompt text.</param>
        Task<IReadOnlyList<OrganizerItem>> SearchAsync(
            string query,
            IReadOnlyList<string>? kinds,
            int limit,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads one record by its stable id.
        /// </summary>
        Task<OrganizerItem?> FindByIdAsync(string stableId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Applies a page-progress change to a record. Returns the updated record.
        ///
        /// A deliberately narrow write: "set progress on a book" is the one mutation this app's
        /// agent is allowed to perform, so it gets a named method rather than a general update.
        /// A general-purpose write method would be a much larger surface to get right.
        /// </summary>
        Task<OrganizerItem> SetProgressAsync(
            string stableId,
            int currentPage,
            int? totalPages,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// The slice of a record the tools and the model are allowed to see.
    ///
    /// Not the whole <c>PersonalOrganizerRecord</c>. That record carries URLs, notes, sync ids and
    /// a sensitivity flag; none of it helps answer "what page am I on", and all of it would be
    /// copied into the prompt — where it costs prefill time and can leak into an answer. This type
    /// is the minimum needed, which is also the maximum that should be exposed.
    /// </summary>
    public sealed record OrganizerItem(
        string StableId,
        string Title,
        string Kind,
        string Area,
        string Status,
        string Description)
    {
        /// <summary>
        /// Current page, when the record represents a book. Null otherwise.
        /// </summary>
        public int? CurrentPage { get; init; }

        /// <summary>Total pages, when known. Used to compute a percentage.</summary>
        public int? TotalPages { get; init; }

        public string Describe()
        {
            var progress = CurrentPage is null
                ? string.Empty
                : TotalPages is > 0
                    ? $" (page {CurrentPage} of {TotalPages})"
                    : $" (page {CurrentPage})";

            return $"{Title} [{Kind}/{Area}]{progress}";
        }
    }
}
