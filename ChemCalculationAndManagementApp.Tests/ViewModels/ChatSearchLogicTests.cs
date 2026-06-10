using Xunit;
using FluentAssertions;
using System.Collections.Generic;

namespace ChemCalculationAndManagementApp.Tests.ViewModels
{
    /// <summary>
    /// Tests for chat search navigation logic extracted from ChatViewModel.
    /// These test the pure algorithmic behavior without MAUI dependencies.
    /// </summary>
    public class ChatSearchLogicTests
    {
        // Mirror the SearchHit struct from ChatViewModel for testing
        private readonly record struct SearchHit(int MessageIndex, int CharIndex, string Source);
        private readonly record struct SearchNavigationTarget(int MessageIndex, int CharIndex, string Source);

        private static SearchNavigationTarget ToNavigationTarget(SearchHit hit)
            => new(hit.MessageIndex, hit.CharIndex, hit.Source);

        private static void AddSearchHitsForText(
            List<SearchHit> target,
            int messageIndex,
            string sourceText,
            string source,
            string query)
        {
            if (string.IsNullOrEmpty(sourceText) || string.IsNullOrEmpty(query))
                return;

            int currentIndex = 0;
            while (currentIndex < sourceText.Length)
            {
                var found = sourceText.IndexOf(query, currentIndex, System.StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;

                target.Add(new SearchHit(messageIndex, found, source));
                currentIndex = found + System.Math.Max(1, query.Length);
            }
        }

        // ── Hit Scanning Tests ────────────────────────────────────────────────

        [Fact]
        public void AddSearchHitsForText_FindsAllOccurrences()
        {
            var hits = new List<SearchHit>();
            AddSearchHitsForText(hits, 0, "hello world hello", "content", "hello");

            hits.Should().HaveCount(2);
            hits[0].CharIndex.Should().Be(0);
            hits[1].CharIndex.Should().Be(12);
        }

        [Fact]
        public void AddSearchHitsForText_IsCaseInsensitive()
        {
            var hits = new List<SearchHit>();
            AddSearchHitsForText(hits, 0, "Hello HELLO hElLo", "content", "hello");

            hits.Should().HaveCount(3);
        }

        [Fact]
        public void AddSearchHitsForText_ReturnsEmpty_WhenNoMatch()
        {
            var hits = new List<SearchHit>();
            AddSearchHitsForText(hits, 0, "hello world", "content", "xyz");

            hits.Should().BeEmpty();
        }

        [Fact]
        public void AddSearchHitsForText_ReturnsEmpty_WhenQueryIsEmpty()
        {
            var hits = new List<SearchHit>();
            AddSearchHitsForText(hits, 0, "hello world", "content", "");

            hits.Should().BeEmpty();
        }

        [Fact]
        public void AddSearchHitsForText_HandlesOverlappingMatches()
        {
            var hits = new List<SearchHit>();
            // "aa" in "aaa" should find at index 0 and 2 (non-overlapping after match length)
            AddSearchHitsForText(hits, 0, "aaa", "content", "aa");

            hits.Should().HaveCount(1);
            hits[0].CharIndex.Should().Be(0);
        }

        [Fact]
        public void AddSearchHitsForText_SetsCorrectMessageIndexAndSource()
        {
            var hits = new List<SearchHit>();
            AddSearchHitsForText(hits, 5, "test content", "thinking", "test");

            hits.Should().HaveCount(1);
            hits[0].MessageIndex.Should().Be(5);
            hits[0].Source.Should().Be("thinking");
        }

        // ── Navigation Logic Tests ────────────────────────────────────────────

        [Fact]
        public void MoveNext_FromNegativeCursor_GoesToZero()
        {
            var hits = new List<SearchHit>
            {
                new(0, 5, "content"),
                new(1, 10, "content"),
                new(2, 3, "thinking")
            };
            int cursor = -1;

            // Simulate MoveSearchNext logic
            cursor = cursor < 0 ? 0 : (cursor + 1) % hits.Count;

            cursor.Should().Be(0);
            ToNavigationTarget(hits[cursor]).MessageIndex.Should().Be(0);
        }

        [Fact]
        public void MoveNext_WrapsAround_AtEnd()
        {
            var hits = new List<SearchHit>
            {
                new(0, 5, "content"),
                new(1, 10, "content"),
                new(2, 3, "thinking")
            };
            int cursor = 2; // last index

            cursor = cursor < 0 ? 0 : (cursor + 1) % hits.Count;

            cursor.Should().Be(0); // wrapped to first
        }

        [Fact]
        public void MovePrevious_FromNegativeCursor_GoesToLast()
        {
            var hits = new List<SearchHit>
            {
                new(0, 5, "content"),
                new(1, 10, "content"),
                new(2, 3, "thinking")
            };
            int cursor = -1;

            cursor = cursor < 0 ? hits.Count - 1 : (cursor - 1 + hits.Count) % hits.Count;

            cursor.Should().Be(2);
        }

        [Fact]
        public void MovePrevious_WrapsAround_AtStart()
        {
            var hits = new List<SearchHit>
            {
                new(0, 5, "content"),
                new(1, 10, "content"),
                new(2, 3, "thinking")
            };
            int cursor = 0;

            cursor = cursor < 0 ? hits.Count - 1 : (cursor - 1 + hits.Count) % hits.Count;

            cursor.Should().Be(2); // wrapped to last
        }

        [Fact]
        public void MoveNext_SequentiallyVisitsAllHits()
        {
            var hits = new List<SearchHit>
            {
                new(0, 5, "content"),
                new(1, 10, "content"),
                new(2, 3, "thinking")
            };
            int cursor = -1;
            var visited = new List<int>();

            for (int i = 0; i < hits.Count; i++)
            {
                cursor = cursor < 0 ? 0 : (cursor + 1) % hits.Count;
                visited.Add(cursor);
            }

            visited.Should().Equal(0, 1, 2);
        }

        // ── Scroll Guard Logic Tests ──────────────────────────────────────────

        [Fact]
        public void ScrollGuard_ShouldSkip_WhenSameMessageAndNoThinkingExpansion()
        {
            int lastIndex = 3;
            int newIndex = 3;
            bool thinkingExpanded = false;

            bool sameMessage = newIndex == lastIndex;
            bool shouldSkip = sameMessage && !thinkingExpanded;

            shouldSkip.Should().BeTrue();
        }

        [Fact]
        public void ScrollGuard_ShouldNotSkip_WhenDifferentMessage()
        {
            int lastIndex = 3;
            int newIndex = 4;
            bool thinkingExpanded = false;

            bool sameMessage = newIndex == lastIndex;
            bool shouldSkip = sameMessage && !thinkingExpanded;

            shouldSkip.Should().BeFalse();
        }

        [Fact]
        public void ScrollGuard_ShouldNotSkip_WhenThinkingExpanded_EvenIfSameMessage()
        {
            int lastIndex = 3;
            int newIndex = 3;
            bool thinkingExpanded = true;

            bool sameMessage = newIndex == lastIndex;
            bool shouldSkip = sameMessage && !thinkingExpanded;

            shouldSkip.Should().BeFalse();
        }

        [Fact]
        public void ScrollGuard_ShouldNotSkip_OnFirstNavigation()
        {
            int lastIndex = -1;
            int newIndex = 0;
            bool thinkingExpanded = false;

            bool sameMessage = newIndex == lastIndex;
            bool shouldSkip = sameMessage && !thinkingExpanded;

            shouldSkip.Should().BeFalse();
        }

        // ── Multi-Message Search Integration ──────────────────────────────────

        [Fact]
        public void SearchAcrossMultipleMessages_ProducesCorrectHitOrder()
        {
            var messages = new[]
            {
                (Content: "alpha beta", Thinking: (string?)null),
                (Content: "gamma alpha", Thinking: "delta alpha"),
                (Content: "epsilon", Thinking: (string?)"alpha omega")
            };

            var hits = new List<SearchHit>();
            for (int i = 0; i < messages.Length; i++)
            {
                AddSearchHitsForText(hits, i, messages[i].Content, "content", "alpha");
                AddSearchHitsForText(hits, i, messages[i].Thinking ?? string.Empty, "thinking", "alpha");
            }

            hits.Should().HaveCount(4);
            hits[0].Should().Be(new SearchHit(0, 0, "content"));   // msg 0 content
            hits[1].Should().Be(new SearchHit(1, 6, "content"));   // msg 1 content
            hits[2].Should().Be(new SearchHit(1, 6, "thinking"));  // msg 1 thinking
            hits[3].Should().Be(new SearchHit(2, 0, "thinking"));  // msg 2 thinking
        }

        [Fact]
        public void NavigationTarget_CorrectlyMapsFromHit()
        {
            var hit = new SearchHit(7, 42, "thinking");
            var target = ToNavigationTarget(hit);

            target.MessageIndex.Should().Be(7);
            target.CharIndex.Should().Be(42);
            target.Source.Should().Be("thinking");
        }
    }
}
