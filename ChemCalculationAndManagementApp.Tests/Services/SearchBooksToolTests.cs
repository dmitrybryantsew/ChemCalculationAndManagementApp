using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services.Llm;
using ChemCalculationAndManagementApp.Services.Llm.Agent;
using ChemCalculationAndManagementApp.Services.Llm.Agent.Tools;
using ChemCalculationAndManagementApp.Services.Retrieval;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// The tool the model actually calls, against a scripted store.
    ///
    /// What is being pinned here is the *contract with the model*: that a passage comes back with a
    /// page attached, that the result is not treated as a finished answer, and that the three
    /// different kinds of nothing — empty library, topic not covered, no match — are told apart.
    /// Those distinctions are the whole difference between an assistant that says "I don't know" and
    /// one that confidently quotes the wrong page.
    /// </summary>
    public class SearchBooksToolTests
    {
        private sealed class FakeStore : IBookSearchStore
        {
            public BookSearchResult Result { get; set; } = new();

            public string? LastQuery { get; private set; }

            public int LastLimit { get; private set; }

            public Task<BookSearchResult> SearchAsync(
                string query,
                int limit,
                CancellationToken cancellationToken = default)
            {
                LastQuery = query;
                LastLimit = limit;
                return Task.FromResult(Result);
            }
        }

        private static LlmToolInvocation Call(string? query)
        {
            var arguments = new Dictionary<string, JsonElement>();
            if (query is not null)
            {
                arguments["query"] = JsonSerializer.SerializeToElement(query);
            }

            return new LlmToolInvocation("search_books", arguments);
        }

        private static BookSearchResult Found(params BookPassage[] passages) => new()
        {
            Passages = passages,
            CoversQuery = true,
            BookCount = 1,
            PassageCount = 500
        };

        [Fact]
        public async Task AFoundPassage_CarriesItsTitleAndPage()
        {
            var store = new FakeStore
            {
                Result = Found(new BookPassage("maui", "MAUI Book", 41,
                    "MauiNavigationService is registered as a singleton."))
            };

            var result = await new SearchBooksTool(store).InvokeAsync(Call("how is it registered?"));

            result.Success.Should().BeTrue();
            result.Content.Should().Contain("MAUI Book");
            result.Content.Should().Contain("page 41");
            result.Content.Should().Contain("MauiNavigationService is registered as a singleton.");
        }

        [Fact]
        public async Task APassageIsNotTreatedAsTheFinishedAnswer()
        {
            // The asymmetry with search_organizer, and the reason it exists: the organizer returns a
            // fact that is already the answer, while this returns raw book prose that still has to be
            // read. Marking it self-contained would paste a page of a textbook into the chat and skip
            // the summarising round.
            var store = new FakeStore
            {
                Result = Found(new BookPassage("maui", "MAUI Book", 41, "Some book prose."))
            };

            var result = await new SearchBooksTool(store).InvokeAsync(Call("a question"));

            result.IsSelfContained.Should().BeFalse();
        }

        [Fact]
        public async Task AsksForAtMostThreePassages()
        {
            // Prompt budget, not a preference: every passage is re-sent on the phrasing round.
            var store = new FakeStore();

            await new SearchBooksTool(store).InvokeAsync(Call("a question"));

            store.LastLimit.Should().Be(3);
        }

        [Fact]
        public async Task LongPassagesAreCutAndTheCutIsMarked()
        {
            var store = new FakeStore
            {
                Result = Found(new BookPassage("maui", "MAUI Book", 12,
                    string.Join(' ', Enumerable.Repeat("word", 500))))
            };

            var result = await new SearchBooksTool(store).InvokeAsync(Call("a question"));

            result.Content.Should().Contain("[…]", "the model must be able to tell a cut from a full stop");
            result.Content.Length.Should().BeLessThan(1200, "one dense page must not consume the prompt");
        }

        [Fact]
        public async Task ShortPassagesAreNotMarkedAsCut()
        {
            var store = new FakeStore
            {
                Result = Found(new BookPassage("maui", "MAUI Book", 12, "A short passage."))
            };

            var result = await new SearchBooksTool(store).InvokeAsync(Call("a question"));

            result.Content.Should().NotContain("[…]");
        }

        [Fact]
        public async Task AnEmptyLibrarySaysSoRatherThanSayingNothingMatched()
        {
            // The user's problem is "no book is loaded", not "your question was bad". Saying the
            // second sends them off rewording a question that was never asked.
            var store = new FakeStore
            {
                Result = new BookSearchResult { BookCount = 0, PassageCount = 0, CoversQuery = false }
            };

            var result = await new SearchBooksTool(store).InvokeAsync(Call("how is it registered?"));

            result.Success.Should().BeTrue("an empty library is information, not a failure to retry");
            result.Content.Should().Contain("empty");
            result.IsSelfContained.Should().BeTrue(
                "this sentence is already the answer; rephrasing it costs a whole model pass");
        }

        [Fact]
        public async Task AnUncoveredTopicSaysTheLibraryDoesNotCoverIt()
        {
            var store = new FakeStore
            {
                Result = new BookSearchResult { BookCount = 2, PassageCount = 400, CoversQuery = false }
            };

            var result = await new SearchBooksTool(store).InvokeAsync(Call("nginx reverse proxy tls"));

            result.Success.Should().BeTrue();
            result.Content.Should().Contain("does not cover");
            result.Content.Should().NotContain("No passage", "this is not a 'no match' outcome");
            result.IsSelfContained.Should().BeTrue();
        }

        [Fact]
        public async Task ACoveredTopicWithNoMatchSaysNoPassageMatched()
        {
            var store = new FakeStore
            {
                Result = new BookSearchResult { BookCount = 1, PassageCount = 264, CoversQuery = true }
            };

            var result = await new SearchBooksTool(store).InvokeAsync(Call("a covered but unmatched question"));

            result.Success.Should().BeTrue();
            result.Content.Should().Contain("No passage");
            result.Content.Should().NotContain("does not cover");
            result.IsSelfContained.Should().BeTrue();
        }

        [Fact]
        public async Task ACappedListSaysItIsCapped()
        {
            // Otherwise a user concludes their book does not contain the rest.
            var store = new FakeStore
            {
                Result = Found(
                    new BookPassage("maui", "MAUI Book", 1, "one"),
                    new BookPassage("maui", "MAUI Book", 2, "two"),
                    new BookPassage("maui", "MAUI Book", 3, "three"))
            };

            var result = await new SearchBooksTool(store).InvokeAsync(Call("a question"));

            result.Content.Should().Contain("capped");
        }

        [Fact]
        public async Task ABlankQueryFailsWithoutSearching()
        {
            var store = new FakeStore();

            var result = await new SearchBooksTool(store).InvokeAsync(Call("   "));

            result.Success.Should().BeFalse();
            store.LastQuery.Should().BeNull("nothing should have been searched");
        }

        [Fact]
        public void TheSchemaDeclaresOnlyARequiredQuery()
        {
            // Constrained decoding forces every declared parameter to be supplied, so an unneeded
            // parameter is not free — the model has to invent a value for it.
            var tool = new SearchBooksTool(new FakeStore());

            tool.Name.Should().Be("search_books");
            tool.ParametersJsonSchema.Should().Contain("\"query\"");
            tool.ParametersJsonSchema.Should().Contain("\"required\": [\"query\"]");
            ToolSchema.FindOptionalParameters(tool.ParametersJsonSchema).Should().BeEmpty();
            tool.RequiresConfirmation.Should().BeFalse("it only reads");
        }
    }

    /// <summary>
    /// The end-to-end task: a question goes in, a page of a real book comes back, and the answer that
    /// reaches the user is traceable to it.
    ///
    /// The model is scripted, because no model can be run in a unit test — what is under test is the
    /// machinery around it, which is exactly the part that would silently break. The *content* is
    /// real: the corpus is the actual .NET MAUI book, and the assertion is a specific fact on a
    /// specific page rather than "something was returned".
    ///
    /// This is the falsifiable version of "does the app retrieve information from a book". If the
    /// index stops finding that page, or the tool stops putting it in the prompt, this fails.
    /// </summary>
    public class BookRetrievalAgentTests : IDisposable
    {
        private readonly string _libraryDirectory;

        public BookRetrievalAgentTests()
        {
            // One book, copied into a scratch folder — not tools/corpus directly.
            //
            // That folder also holds a 2500-chunk C# reference, and document frequencies are computed
            // across everything loaded, so a ranking taken from it depends on which corpora happen to
            // have been built on this machine. This test asserts a specific page, so it pins its input.
            _libraryDirectory = Path.Combine(
                Path.GetTempPath(),
                "chemagent-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(_libraryDirectory);

            File.Copy(
                TestCorpus.Locate(TestCorpus.MauiBookFileName),
                Path.Combine(_libraryDirectory, TestCorpus.MauiBookFileName));
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_libraryDirectory, recursive: true);
            }
            catch (IOException)
            {
                // A leaked temp directory is not worth failing a test run over.
            }
        }

        /// <summary>
        /// Phrased the way a user would, and with the word "book" in it on purpose:
        /// <c>CommandDetector</c> requires two independent signals before it will spend a tool schema,
        /// and a question about a book's contents that never mentions the book scores one.
        /// </summary>
        private const string Question =
            "What does the MAUI book say about how MauiNavigationService is registered?";

        private LocalAgentService CreateAgent(StubChatService chat)
        {
            var library = new BookLibrary(new[] { _libraryDirectory });

            var registry = new LlmToolRegistry(new ILlmTool[]
            {
                new SearchBooksTool(new BookLibraryAdapter(library))
            });

            return new LocalAgentService(chat, registry);
        }

        [Fact]
        public async Task AnswersABookQuestionFromThePageItRetrieved()
        {
            var chat = new StubChatService()
                .ThenToolCall(
                    "search_books",
                    """{"query":"How is MauiNavigationService registered with the dependency injection container?"}""")
                .ThenText("It is registered as a singleton in MauiProgram (page 41).");

            var run = await CreateAgent(chat).RunAsync(Question);

            run.UsedTools.Should().BeTrue();
            run.ToolName.Should().Be("search_books");
            run.Status.Should().Be(AgentStatus.ToolCompleted);

            // Two rounds: the call, then the phrasing. Book prose is not an answer, so the second
            // round has to happen.
            chat.Requests.Should().HaveCount(2);

            var toolMessage = chat.Requests[1].Messages.Single(m => m.Role == LlmRole.Tool);

            toolMessage.Content.Should().Contain("page 41", "the page is the citation the user checks");
            toolMessage.Content.Should().Contain(
                "AddSingleton<INavigationService, MauiNavigationService>",
                "the retrieved passage must actually contain the answer, not merely be near it");

            run.Answer.Should().Contain("page 41");
        }

        [Fact]
        public async Task AQuestionTheBookCannotAnswerProducesNoPassagesAtAll()
        {
            // The negative control through the whole stack. Without it, a tool that always returned
            // the nearest page would pass the test above.
            var chat = new StubChatService()
                .ThenToolCall("search_books", """{"query":"how do I bake sourdough bread at home"}""");

            var run = await CreateAgent(chat).RunAsync("What does the MAUI book say about baking bread?");

            run.ToolResult.Should().NotBeNull();
            run.ToolResult!.Content.Should().Contain("does not cover");

            // No page may be offered for an uncovered topic. This branch is self-contained, so the
            // text never reaches the model at all — a stronger guarantee than "the phrasing round was
            // not shown a page", and the reason there is no second request to inspect.
            run.ToolResult.Content.Should().NotContain("page ");
            chat.Requests.Should().HaveCount(1, "a self-contained result needs no phrasing round");
        }

        [Fact]
        public async Task AnOrdinaryQuestionNeverReachesTheBooksAtAll()
        {
            // The routing gate, at the level that matters: a question with no tool behind it must not
            // pay for a schema prefill. On this hardware that is the difference between a snappy
            // answer and half a minute of spinner.
            var chat = new StubChatService("A mole is an amount of substance.");

            var run = await CreateAgent(chat).RunAsync("what is a mole?");

            run.UsedTools.Should().BeFalse();
            chat.Requests.Should().HaveCount(1);
            chat.Requests[0].Tools.Should().BeEmpty();
        }
    }
}
