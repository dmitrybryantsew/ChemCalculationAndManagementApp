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
                .ToList();
        }

        public async Task<OrganizerItem?> FindByIdAsync(
            string stableId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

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
