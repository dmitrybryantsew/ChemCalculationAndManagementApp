using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services.Llm.Agent;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent.Tools
{
    /// <summary>
    /// The personal organizer, seen through the narrow window the agent is allowed.
    ///
    /// This is the only bridge between the agent layer and stored data, and it is deliberately
    /// thin: search, read one, and set reading progress. Everything an agent might conceivably
    /// want that is not one of those three things has to be added here on purpose, which is what
    /// makes the agent's blast radius reviewable.
    ///
    /// It also owns the two rules the agent must never be trusted to apply itself: hidden records
    /// are never returned, and sensitive records are returned without their contents. Both are
    /// enforced on the way out rather than by the callers, so they hold for every tool including
    /// ones that do not exist yet.
    /// </summary>
    public sealed class OrganizerStoreAdapter : IPersonalOrganizerStore
    {
        /// <summary>
        /// Best-effort extraction of page progress from free text, for records that predate the
        /// dedicated columns or arrived from a prefilled spreadsheet.
        ///
        /// Understands the shapes people actually write: "page 120", "p. 120", "120/412",
        /// "стр. 120".
        /// </summary>
        private static readonly Regex PageRegex = new(
            @"(?:page|p\.|стр\.?)\s*(\d+)(?:\s*(?:of|/|из)\s*(\d+))?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex RatioRegex = new(
            @"\b(\d+)\s*/\s*(\d+)\b",
            RegexOptions.Compiled);

        private readonly PersonalOrganizerRepository _repository;

        public OrganizerStoreAdapter(PersonalOrganizerRepository repository)
        {
            _repository = repository;
        }

        public async Task<IReadOnlyList<OrganizerItem>> SearchAsync(
            string query,
            IReadOnlyList<string>? kinds,
            int limit,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Hidden records are excluded: the user hid them, and an agent that surfaces them
            // anyway would be undoing a deliberate decision.
            //
            // Sensitive records are deliberately NOT excluded here, and that is a decision with a
            // cost either way. Dropping them would make the agent answer "nothing matched" about a
            // record it can see, and the user has no way to tell that answer apart from a genuine
            // absence -- a silent lie of exactly the kind the `kind` enum and the schema-apology
            // path were both fixed for. So they travel, and ToItem withholds their contents on the
            // way out.
            var records = await _repository.GetAllAsync(includeHidden: false);
            cancellationToken.ThrowIfCancellationRequested();

            var filtered = records.AsEnumerable();

            if (kinds is { Count: > 0 })
            {
                filtered = filtered.Where(r =>
                    kinds.Any(k => r.Kind.Equals(k, StringComparison.OrdinalIgnoreCase)));
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                filtered = filtered
                    .Select(r => (Record: r, Score: Score(r, query)))
                    .Where(pair => pair.Score > 0)
                    .OrderByDescending(pair => pair.Score)
                    .ThenByDescending(pair => pair.Record.UpdatedAt)
                    .Select(pair => pair.Record);
            }
            else
            {
                filtered = filtered.OrderByDescending(r => r.UpdatedAt);
            }

            return filtered
                .Take(Math.Max(1, limit))
                .Select(ToItem)
                // Withheld records sort last. A query can match a sensitive record's title without
                // the user meaning to ask about it, and a redacted line at the top of a five-item
                // list would push out the answer they did want. OrderBy is stable, so the relevance
                // order within each group is untouched.
                .OrderBy(item => item.IsRedacted)
                .ToList();
        }

        public async Task<OrganizerItem?> FindByIdAsync(
            string stableId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // includeHidden: true, unlike SearchAsync. By the time a caller has a stable id it
            // already knows the record exists and what it is; hiding it here would only turn a
            // readable answer into a confusing null. Redaction still applies -- ToItem is the only
            // way out of this class.
            var records = await _repository.GetAllAsync(includeHidden: true);
            var match = records.FirstOrDefault(r =>
                r.StableId.Equals(stableId, StringComparison.OrdinalIgnoreCase));

            return match is null ? null : ToItem(match);
        }

        public async Task<OrganizerItem> SetProgressAsync(
            string stableId,
            int currentPage,
            int? totalPages,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var records = await _repository.GetAllAsync(includeHidden: true);
            var record = records.FirstOrDefault(r =>
                r.StableId.Equals(stableId, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"No organizer record with id '{stableId}'.");

            record.CurrentPage = currentPage;

            // A supplied total wins; otherwise keep whatever the record already had rather than
            // erasing it. Losing a known page count to an update that did not mention it would be
            // a silent regression in the user's data.
            if (totalPages is > 0)
            {
                record.TotalPages = totalPages;
            }

            await _repository.SaveAsync(record);
            Debug.WriteLine($"[OrganizerStore] {record.Title} -> page {currentPage}");

            return ToItem(record);
        }

        /// <summary>
        /// Relevance score, 0 when the record does not match.
        ///
        /// Title matches outrank description matches by a wide margin because the model passes a
        /// title-shaped string, and a book called "Dune" should beat a note that merely mentions
        /// the word. Substring rather than token matching: titles here are short and users type
        /// partial ones.
        /// </summary>
        private static int Score(PersonalOrganizerRecord record, string query)
        {
            var q = query.Trim();
            if (q.Length == 0)
            {
                return 0;
            }

            var score = 0;

            if (record.Title.Equals(q, StringComparison.OrdinalIgnoreCase))
            {
                score += 100;
            }
            else if (record.Title.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                score += 60;
            }
            else if (q.Contains(record.Title, StringComparison.OrdinalIgnoreCase)
                     && record.Title.Length >= 3)
            {
                // The user said more than the title: "the dune book I started" should match "Dune".
                score += 50;
            }

            if (record.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                score += 20;
            }

            if (record.Notes.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                score += 10;
            }

            // Match on individual words too, so "dune herbert" still finds "Dune".
            var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (score == 0 && words.Length > 0)
            {
                var hits = words.Count(w =>
                    w.Length >= 3 && record.Title.Contains(w, StringComparison.OrdinalIgnoreCase));
                if (hits > 0)
                {
                    score += hits * 15;
                }
            }

            return score;
        }

        private static OrganizerItem ToItem(PersonalOrganizerRecord record)
        {
            if (record.IsSensitive)
            {
                return ToRedacted(record);
            }

            var (page, total) = ResolveProgress(record);

            return new OrganizerItem(
                record.StableId,
                record.Title,
                record.Kind,
                record.Area,
                record.Status,
                record.Description)
            {
                CurrentPage = page,
                TotalPages = total
            };
        }

        /// <summary>
        /// The shape a sensitive record takes on its way out to the agent.
        ///
        /// Everything that could carry the secret is emptied: title, description, status, and the
        /// page numbers, which are parsed out of that same free text (see <see cref="ResolveProgress"/>)
        /// and would otherwise be a way to smuggle it past the blanking. <c>Notes</c> never left this
        /// class to begin with.
        ///
        /// What survives is that a record exists and what kind of thing it is — enough for the agent
        /// to say "there is something here and I do not read it", which is true and actionable, and
        /// not enough to reconstruct anything.
        ///
        /// The check lives here rather than at each call site because this is the only door out of
        /// this class. A tool added later cannot forget to redact, because a tool does not get to
        /// choose.
        /// </summary>
        private static OrganizerItem ToRedacted(PersonalOrganizerRecord record)
        {
            return new OrganizerItem(
                record.StableId,
                OrganizerItem.RedactedTitle,
                record.Kind,
                Area: string.Empty,
                Status: string.Empty,
                Description: string.Empty)
            {
                IsRedacted = true
            };
        }

        /// <summary>
        /// Prefers the dedicated columns and falls back to parsing free text.
        ///
        /// The fallback exists because the source spreadsheets are already written: they carry
        /// reading progress in a description or notes column, and requiring the user to re-enter it
        /// into a new field before the agent can answer "what page am I on" would make the feature
        /// useless on exactly the data it was built for.
        /// </summary>
        private static (int? Page, int? Total) ResolveProgress(PersonalOrganizerRecord record)
        {
            if (record.CurrentPage is not null)
            {
                return (record.CurrentPage, record.TotalPages);
            }

            var text = string.Join(' ', new[] { record.Description, record.Notes, record.Status }
                .Where(s => !string.IsNullOrWhiteSpace(s)));

            if (string.IsNullOrWhiteSpace(text))
            {
                return (null, null);
            }

            var match = PageRegex.Match(text);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var page))
            {
                int? total = match.Groups[2].Success && int.TryParse(match.Groups[2].Value, out var parsedTotal)
                    ? parsedTotal
                    : null;
                return (page, total);
            }

            var ratio = RatioRegex.Match(text);
            if (ratio.Success
                && int.TryParse(ratio.Groups[1].Value, out var ratioPage)
                && int.TryParse(ratio.Groups[2].Value, out var ratioTotal)
                && ratioPage <= ratioTotal)
            {
                return (ratioPage, ratioTotal);
            }

            return (null, null);
        }
    }
}
