using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ChemCalculationAndManagementApp.Services.Retrieval;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// BM25 behaviour on a synthetic corpus. Deterministic and dependency-free, so these run
    /// everywhere and pin the ranking arithmetic rather than the data.
    /// </summary>
    public class Bm25IndexTests
    {
        private static IndexedPassage P(string id, string text, int page = 1, int ordinal = 0) =>
            new(id, text, "Test Book", page, ordinal);

        [Fact]
        public void Search_RanksThePassageContainingTheQueryTermFirst()
        {
            var index = new Bm25Index(new[]
            {
                P("a", "The view model exposes commands to the view.", 1, 0),
                P("b", "Dependency injection is configured in MauiProgram using AddSingleton.", 2, 1),
                P("c", "Navigation is performed by the navigation service.", 3, 2)
            });

            var hits = index.Search("AddSingleton dependency injection", 3);

            hits.Should().NotBeEmpty();
            hits[0].Passage.Id.Should().Be("b");
        }

        [Fact]
        public void Search_ReturnsNothingForAnEmptyQuery()
        {
            // A caller that asked nothing should get nothing, not the whole book at score zero.
            var index = new Bm25Index(new[] { P("a", "some text about maui") });

            index.Search("").Should().BeEmpty();
            index.Search("   ").Should().BeEmpty();
            index.Search(null!).Should().BeEmpty();
        }

        [Fact]
        public void Search_ReturnsNothingWhenTheQueryIsAllStopwords()
        {
            var index = new Bm25Index(new[] { P("a", "the and of to in is are") });

            index.Search("the and of").Should().BeEmpty();
        }

        [Fact]
        public void Search_ReturnsNothingWhenNoPassageMatches()
        {
            var index = new Bm25Index(new[] { P("a", "maui shell navigation") });

            index.Search("kubernetes helm chart").Should().BeEmpty();
        }

        [Fact]
        public void Search_PrefersTheShorterPassageWhenBothMatchEqually()
        {
            // Length normalisation. Without the b term, the long passage wins every query simply
            // because it contains more of everything.
            var index = new Bm25Index(new[]
            {
                P("long", "maui " + string.Join(' ', Enumerable.Repeat("filler", 400)), 1, 0),
                P("short", "maui", 2, 1)
            });

            index.Search("maui", 2)[0].Passage.Id.Should().Be("short");
        }

        [Fact]
        public void Search_LetsARareTermOutweighACommonOne()
        {
            // IDF. "the" appears in every passage and must not decide the ranking; "configureawait"
            // appears in one and should carry the query.
            var passages = new List<IndexedPassage>();
            for (var i = 0; i < 20; i++)
            {
                passages.Add(P($"filler{i}", "the the the the the the", i, 0));
            }

            passages.Add(P("target", "the ConfigureAwait(false) call", 99, 1));

            var index = new Bm25Index(passages);

            index.Search("the configureawait", 1)[0].Passage.Id.Should().Be("target");
        }

        [Fact]
        public void Search_IsDeterministicAcrossRepeatedQueries()
        {
            // Ties are broken by position. An unstable order turns a real retrieval failure into
            // something that looks like a flake.
            var index = new Bm25Index(new[]
            {
                P("a", "navigation service", 1, 0),
                P("b", "navigation service", 2, 1),
                P("c", "navigation service", 3, 2)
            });

            var first = index.Search("navigation", 3).Select(h => h.Passage.Id).ToList();
            var second = index.Search("navigation", 3).Select(h => h.Passage.Id).ToList();

            first.Should().Equal(second);
        }

        [Fact]
        public void Search_RespectsTheLimit()
        {
            var index = new Bm25Index(Enumerable.Range(0, 50)
                .Select(i => P($"p{i}", "navigation service maui", i, i)));

            index.Search("navigation", 5).Should().HaveCount(5);
            index.Search("navigation", 1).Should().HaveCount(1);
        }

        [Fact]
        public void Tokenise_SplitsOnPunctuationSoCodeIsSearchable()
        {
            // ConfigureAwait(false) has to be findable by either word; splitting on whitespace alone
            // would index it as one unmatchable token.
            var tokens = Bm25Index.Tokenise("await task.ConfigureAwait(false);");

            tokens.Should().Contain("configureawait");
            tokens.Should().Contain("false");
            tokens.Should().Contain("await");
            tokens.Should().Contain("task");
        }

        [Fact]
        public void Tokenise_DropsSingleCharactersAndStopwords()
        {
            // Single characters are loop variables and list markers; indexing them adds noise to
            // every query that happens to contain a letter.
            var tokens = Bm25Index.Tokenise("i = a + b; the of to");

            tokens.Should().BeEmpty();
        }

        [Fact]
        public void Tokenise_IsCaseInsensitive()
        {
            Bm25Index.Tokenise("MAUI Maui maui").Should().Equal("maui", "maui", "maui");
        }

        [Fact]
        public void EmptyCorpus_SearchesWithoutThrowing()
        {
            var index = new Bm25Index(Array.Empty<IndexedPassage>());

            index.PassageCount.Should().Be(0);
            index.Search("anything").Should().BeEmpty();
        }
    }

    /// <summary>
    /// Retrieval against the real book, which is the only test that says anything about whether this
    /// works rather than whether the arithmetic is self-consistent.
    ///
    /// The target is a specific, checkable fact: the .NET MAUI Enterprise Application Patterns book
    /// states on page 41 that <c>MauiNavigationService</c> is registered as a singleton with
    /// <c>AddSingleton&lt;INavigationService, MauiNavigationService&gt;</c>. So the assertion is not
    /// "some result came back" — it is that the top hit is that page and contains that registration.
    /// A change that quietly degrades ranking fails here.
    ///
    /// This test fails rather than skips when the corpus is absent. A silent skip would let the suite
    /// go green on a machine where retrieval had never been exercised at all, which is the exact
    /// failure this project keeps running into: a passing test that proves nothing.
    /// </summary>
    public class BookRetrievalTests
    {
        private static (Bm25Index Index, BookCorpusDocument Document) LoadIndex()
        {
            // Locating the corpus throws with instructions if it is missing, rather than skipping:
            // a skipped test would let the suite go green on a machine where retrieval had never been
            // exercised at all, which is the exact failure this project keeps running into.
            var document = BookCorpus.Load(TestCorpus.Locate(TestCorpus.MauiBookFileName));

            return (new Bm25Index(BookCorpus.ToPassages(document)), document);
        }

        [Fact]
        public void Corpus_LoadsWithTheExpectedShape()
        {
            var (index, document) = LoadIndex();

            document.PageCount.Should().BeGreaterThan(100);
            index.PassageCount.Should().Be(document.Chunks.Count);
            index.PassageCount.Should().BeGreaterThan(200);
        }

        [Fact]
        public void Retrieval_FindsTheKnownRegistrationFactOnItsRealPage()
        {
            var (index, _) = LoadIndex();

            var hits = index.Search("How is MauiNavigationService registered with the dependency injection container?", 3);

            hits.Should().NotBeEmpty("the book explains this on page 41");

            var top = hits[0].Passage;
            top.Page.Should().Be(41, "this is the page that documents the registration");
            top.Text.Should().Contain("AddSingleton<INavigationService, MauiNavigationService>",
                "the retrieved passage must actually contain the answer, not merely be near it");
        }

        [Fact]
        public void Retrieval_CitesThePageItTookTheAnswerFrom()
        {
            // A citation the user cannot check is worse than no citation, so the passage has to carry
            // a page and an id that identify where it came from.
            var (index, document) = LoadIndex();

            var hit = index.Search("What does the AsyncRelayCommand do?", 1)[0].Passage;

            hit.Page.Should().BeInRange(1, document.PageCount);
            hit.SourceTitle.Should().Be(document.Title);
            hit.Id.Should().StartWith($"{document.Id}:");
            hit.Id.Should().Contain($":{hit.Page}:");
        }

        [Fact]
        public void Retrieval_ReturnsNothingForAQuestionTheBookDoesNotAnswer()
        {
            // The negative control. Without this, a scorer that returned the whole book would pass
            // every positive test above.
            var (index, _) = LoadIndex();

            index.Search("kubernetes helm chart ingress controller", 3).Should().BeEmpty();
        }

        /// <summary>
        /// The domain gate, measured on the real book.
        ///
        /// This is the test that says whether retrieval is <i>safe to hand to a model</i>: an agent
        /// that receives irrelevant passages answers from them, so "found nothing" has to be
        /// reachable. The out-of-domain cases are not nonsense strings — they are plausible
        /// questions from other domains, which is what a user will actually type.
        ///
        /// The last two cases are the pair that pins the threshold. <c>sourdough starter</c> scores
        /// 0.60 and <c>wire up DI</c> 0.71, so they are the tightest separation measured on this
        /// corpus, and they are here because a half-gate let the first one through while a
        /// three-quarter gate would have refused the second.
        /// </summary>
        [Theory]
        [InlineData("How is MauiNavigationService registered with the dependency injection container?", true)]
        [InlineData("What does AsyncRelayCommand do?", true)]
        [InlineData("How do I define a Shell route for a detail page?", true)]
        [InlineData("How do I handle the back button?", true)]
        [InlineData("How do I wire up DI in a MAUI app?", true)]
        [InlineData("kubernetes helm chart ingress controller", false)]
        [InlineData("how do I bake sourdough bread at home", false)]
        [InlineData("what is the capital of France", false)]
        [InlineData("nginx reverse proxy tls termination", false)]
        [InlineData("who won the world cup in 2018", false)]
        [InlineData("how do I make a sourdough starter", false)]
        public void Retrieval_GateSeparatesQuestionsTheBookCanAnswerFromOnesItCannot(
            string question, bool expectHits)
        {
            var (index, _) = LoadIndex();

            var coverage = index.KnownTermCoverage(question);
            var hits = index.Search(question, 3);

            if (expectHits)
            {
                coverage.Should().BeGreaterThan(index.MinimumQueryCoverage,
                    $"the book covers this, so the gate must not block it (coverage for \"{question}\")");
                hits.Should().NotBeEmpty($"the book answers \"{question}\"");
            }
            else
            {
                coverage.Should().BeLessThan(index.MinimumQueryCoverage,
                    $"the book does not cover this (coverage for \"{question}\")");
                hits.Should().BeEmpty(
                    $"a question this book cannot answer must return nothing, not the nearest page");
            }
        }
    }
}
