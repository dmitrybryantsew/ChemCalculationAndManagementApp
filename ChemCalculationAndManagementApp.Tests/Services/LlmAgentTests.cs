using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Llm;
using ChemCalculationAndManagementApp.Services.Llm.Agent;
using ChemCalculationAndManagementApp.Services.Llm.Agent.Tools;
using ChemCalculationAndManagementApp.Services.Llm.Models;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// The agent loop.
    ///
    /// The assertions that matter most here are about how <i>few</i> times the model is called and
    /// what it is sent. On this hardware a prefill of the tool schema plus the conversation is tens
    /// of seconds, so "did it avoid the second call" and "did it send a schema when no tool was
    /// needed" are functional requirements, not optimisations.
    /// </summary>
    public class LocalAgentServiceTests
    {
        private static LocalAgentService CreateAgent(
            StubChatService chat,
            IPersonalOrganizerStore store,
            out LlmToolRegistry registry)
            => CreateAgent(chat, store, extra: null, out registry);

        /// <summary>
        /// Builds the agent with the two real organizer tools, plus an optional third.
        ///
        /// The extra exists for the tests that need a <b>non-self-contained</b> tool result, which is
        /// the only way to reach the phrasing round. They used to borrow that property from
        /// <c>search_organizer</c>'s no-match branch; passing a <see cref="StubTool"/> instead keeps
        /// an agent-level assertion from depending on a production tool's wording.
        /// </summary>
        private static LocalAgentService CreateAgent(
            StubChatService chat,
            IPersonalOrganizerStore store,
            ILlmTool? extra,
            out LlmToolRegistry registry)
        {
            var tools = new List<ILlmTool>
            {
                new SearchOrganizerTool(store),
                new SetBookProgressTool(store)
            };

            if (extra is not null)
            {
                tools.Add(extra);
            }

            registry = new LlmToolRegistry(tools);

            return new LocalAgentService(chat, registry);
        }

        [Fact]
        public async Task RunAsync_OrdinaryQuestion_DoesNotSendAToolSchema()
        {
            var chat = new StubChatService("A mole is an amount of substance.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var run = await agent.RunAsync("what is a mole?");

            run.Status.Should().Be(AgentStatus.Answered);
            run.UsedTools.Should().BeFalse();
            chat.Requests.Should().HaveCount(1);

            // The whole point of the rule-based gate: no schema, no grammar, no tool call.
            chat.Requests[0].Tools.Should().BeEmpty();
            chat.Requests[0].ForceToolCall.Should().BeFalse();
        }

        /// <summary>
        /// A conversational turn is tagged for the <b>chat lane</b>.
        ///
        /// The two lanes can point at different backends — that is what lets chat run on a small
        /// fast local model while tool calling runs in the cloud. Tagging this turn for the agent
        /// lane would send every "hello" to the cloud and leave the local model unused, which is
        /// the exact failure the lane split exists to fix.
        /// </summary>
        [Fact]
        public async Task RunAsync_OrdinaryQuestion_TagsTheRequestForTheChatLane()
        {
            var chat = new StubChatService("A mole is an amount of substance.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            await agent.RunAsync("what is a mole?");

            chat.Requests.Should().HaveCount(1);
            chat.Requests[0].Purpose.Should().Be(LlmPurpose.Chat);
        }

        /// <summary>
        /// <b>Both</b> rounds of a tool exchange are tagged for the agent lane.
        ///
        /// The selection round is the obvious one. The phrasing round is not, and it is the one a
        /// later change would plausibly "fix" to the chat lane on the reasoning that it is just an
        /// answer — but it re-prompts with a call the agent lane's model produced, and on the cloud
        /// path the provider id in that call is only meaningful to the provider that issued it.
        /// </summary>
        [Fact]
        public async Task RunAsync_ToolRound_TagsBothRoundsForTheAgentLane()
        {
            var chat = new StubChatService()
                .ThenToolCall("stub_tool", """{"query":"anything"}""")
                .ThenText("Here is the phrased result.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), new StubTool(), out _);

            await agent.RunAsync("look up my reading progress");

            // A non-self-contained result is what makes the phrasing round run, so this is the only
            // exchange that has two requests to compare.
            chat.Requests.Should().HaveCount(2);
            chat.Requests.Should().OnlyContain(r => r.Purpose == LlmPurpose.Agent);
        }

        [Fact]
        public async Task RunAsync_ReadToolThatAnswersItself_SkipsTheSecondModelCall()
        {
            var chat = new StubChatService(
                """{"name":"search_organizer","arguments":{"query":"Dune","kind":"book"}}""");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune", currentPage: 120), out _);

            var run = await agent.RunAsync("what page am I on in Dune?");

            run.Status.Should().Be(AgentStatus.ToolCompleted);
            run.Answer.Should().Contain("Dune");

            // One call, not two. This is the single largest latency saving in the loop.
            chat.Requests.Should().HaveCount(1);
            chat.Requests[0].ForceToolCall.Should().BeTrue();
            chat.Requests[0].Tools.Should().NotBeEmpty();
        }

        /// <summary>
        /// The tool result must not claim a provider call id.
        ///
        /// The call was derived from the model's <i>text</i>, so there is no provider
        /// <c>tool_call_id</c> to answer. This used to pass the tool <i>name</i>, which asserted an
        /// id that does not exist — harmless only because nothing reads <c>ToolCallId</c> today, and
        /// it would break every phrasing round trip the moment a backend emits native tool calls
        /// and a provider validates the id it is given.
        /// </summary>
        [Fact]
        public async Task RunAsync_PhrasingRound_DoesNotFabricateAProviderToolCallId()
        {
            // A tool result that is not self-contained is the only path that reaches the phrasing
            // round — and that round is the only place the tool message is built.
            var chat = new StubChatService(
                """{"name":"stub_tool","arguments":{"query":"anything"}}""",
                "Here is the phrased result.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), new StubTool(), out _);

            var run = await agent.RunAsync("look up my reading progress");

            run.Status.Should().Be(AgentStatus.ToolCompleted);
            chat.Requests.Should().HaveCount(2);

            var toolMessages = chat.Requests[1].Messages.Where(m => m.Role == LlmRole.Tool).ToList();
            toolMessages.Should().HaveCount(1, "the phrasing round should carry exactly one tool result");
            toolMessages[0].ToolCallId.Should().BeNull(
                "the call came from parsed text, so there is no provider id to echo");
        }

        /// <summary>
        /// A backend that returns a structured call is used without any text parsing.
        ///
        /// The local grammar emits text, so the parser has to stay. A cloud model emits a
        /// <c>tool_calls</c> delta instead, and re-parsing that as text would fail outright: the
        /// arguments are not wrapped in the <c>{"name":…,"arguments":…}</c> envelope the text parser
        /// looks for, so the envelope-based reader finds no arguments at all.
        /// </summary>
        [Fact]
        public async Task RunAsync_StructuredToolCall_IsUsedWithoutTextParsing()
        {
            var chat = new StubChatService()
                .ThenToolCall("search_organizer", """{"query":"Dune","kind":"book"}""");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune", currentPage: 120), out _);

            var run = await agent.RunAsync("what page am I on in Dune?");

            run.Status.Should().Be(AgentStatus.ToolCompleted);
            run.Answer.Should().Contain("Dune");
            chat.Requests.Should().HaveCount(1, "a self-contained result needs no phrasing round");
        }

        /// <summary>
        /// The provider's call id must reach the phrasing round — on <i>both</i> messages that need
        /// it.
        ///
        /// A <c>tool</c> message is only accepted when a preceding assistant message carries the
        /// matching id inside its <c>tool_calls</c>. So this asserts the pair rather than just the
        /// id: getting one right and the other wrong is still a 400, and it is the kind of mistake
        /// that only shows up against a real provider.
        /// </summary>
        [Fact]
        public async Task RunAsync_NativeToolCall_PairsTheProviderIdOnBothMessages()
        {
            // A non-self-contained result is what makes the phrasing round run, and that round is the
            // only place the tool message is built.
            var chat = new StubChatService()
                .ThenToolCall(
                    "stub_tool",
                    """{"query":"anything"}""",
                    id: "call_abc123")
                .ThenText("Here is the phrased result.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), new StubTool(), out _);

            var run = await agent.RunAsync("look up my reading progress");

            run.Status.Should().Be(AgentStatus.ToolCompleted);
            chat.Requests.Should().HaveCount(2);

            var phrasing = chat.Requests[1].Messages;

            var assistant = phrasing.Single(m => m.Role == LlmRole.Assistant && m.ToolCalls.Count > 0);
            assistant.ToolCalls[0].Id.Should().Be("call_abc123");
            assistant.ToolCalls[0].Name.Should().Be(StubTool.ToolName);
            assistant.ToolCalls[0].ArgumentsJson.Should().Contain("anything");

            var tool = phrasing.Single(m => m.Role == LlmRole.Tool);
            tool.ToolCallId.Should().Be("call_abc123");
        }

        /// <summary>
        /// A structured call with no id must not invent one.
        ///
        /// Reachable whenever a provider omits the id. The phrasing round then has to fall back to
        /// the prose shape rather than assert a pairing it cannot support — the failure mode this
        /// guards is a fabricated id that only a real provider would reject.
        /// </summary>
        [Fact]
        public async Task RunAsync_StructuredToolCallWithoutAnId_DoesNotAssertOne()
        {
            var chat = new StubChatService()
                .ThenToolCall(
                    "stub_tool",
                    """{"query":"anything"}""",
                    id: string.Empty)
                .ThenText("Here is the phrased result.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), new StubTool(), out _);

            var run = await agent.RunAsync("look up my reading progress");

            run.Status.Should().Be(AgentStatus.ToolCompleted);
            chat.Requests.Should().HaveCount(2);

            var phrasing = chat.Requests[1].Messages;

            phrasing.Single(m => m.Role == LlmRole.Tool).ToolCallId.Should().BeNull();
            phrasing.Should().NotContain(
                m => m.ToolCalls.Count > 0,
                "with no provider id there is no call to echo back");
        }

        /// <summary>
        /// A structured call is validated exactly like a parsed one.
        ///
        /// "The provider sent it as a tool call" is not evidence that the arguments fit the schema.
        /// <c>tool_choice</c> makes a call happen; unlike the local grammar it does not constrain the
        /// call's shape. This is the check that keeps that distinction from quietly disappearing once
        /// a second backend starts producing calls.
        /// </summary>
        [Fact]
        public async Task RunAsync_StructuredToolCallMissingRequiredArguments_IsRejected()
        {
            var chat = new StubChatService()
                .ThenToolCall("set_book_progress", """{"book":"Dune"}""");
            var store = StubOrganizerStore.WithBook("Dune", currentPage: 10, totalPages: 412);
            var agent = CreateAgent(chat, store, out _);

            var run = await agent.RunAsync("set Dune to page 120");

            run.Status.Should().Be(AgentStatus.InvalidToolCall);
            run.Diagnostic.Should().Contain("missing required argument");

            // The safety property, unchanged by which path produced the call: nothing ran, and
            // nothing was proposed for confirmation.
            store.ProgressWrites.Should().BeEmpty();
            run.ProposedAction.Should().BeNull();
        }

        /// <summary>
        /// Truncated arguments are rejected rather than executed.
        ///
        /// This is what a stream cut short mid-arguments produces once the fragments are joined:
        /// invalid JSON. The error has to be reported, because the alternative — treating a partial
        /// argument set as complete — would run a write with silently wrong parameters.
        /// </summary>
        [Fact]
        public async Task RunAsync_StructuredToolCallWithTruncatedArguments_IsRejected()
        {
            var chat = new StubChatService()
                .ThenToolCall("search_organizer", """{"query":"Dune""");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var run = await agent.RunAsync("what page am I on in Dune?");

            run.Status.Should().Be(AgentStatus.InvalidToolCall);
            run.Diagnostic.Should().Contain("Malformed JSON");
        }

        /// <summary>
        /// A structured call naming a tool that does not exist is reported with the available tools,
        /// exactly as the text path does.
        ///
        /// The message is the recoverable part: naming the alternatives is what makes a second
        /// attempt easier than the first.
        /// </summary>
        [Fact]
        public async Task RunAsync_StructuredToolCallNamingAnUnknownTool_IsRejected()
        {
            var chat = new StubChatService()
                .ThenToolCall("delete_everything", "{}");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var run = await agent.RunAsync("what page am I on in Dune?");

            run.Status.Should().Be(AgentStatus.InvalidToolCall);
            run.Diagnostic.Should().Contain("Unknown tool");
            run.Diagnostic.Should().Contain("search_organizer");
        }

        /// <summary>
        /// A plain answer is streamed as it arrives, not delivered in one piece.
        ///
        /// A regression guard with teeth: the agent is now the default path for cloud as well as
        /// local, so if it buffers, enabling tool calling silently costs every reply its
        /// token-by-token render. The reply is deliberately split into three deltas — a single-delta
        /// test cannot tell "streamed" from "buffered and handed over once".
        /// </summary>
        [Fact]
        public async Task RunAsync_OrdinaryQuestion_StreamsTheAnswerAsDeltas()
        {
            var chat = new StubChatService()
                .ThenTextChunks("A mole is ", "an amount ", "of substance.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var deltas = new List<string>();
            var run = await agent.RunAsync("what is a mole?", onAnswerDelta: deltas.Add);

            run.Status.Should().Be(AgentStatus.Answered);
            deltas.Should().HaveCount(3);
            string.Concat(deltas).Should().Be(run.Answer);
        }

        /// <summary>
        /// The tool-selection turn is never streamed, but the answer that follows it is.
        ///
        /// This is the property that keeps raw JSON out of the chat. On the local path the selection
        /// turn's output <i>is</i> the tool call — text, not a structured delta — so forwarding every
        /// turn's text to the UI would print `{"name":"stub_tool",…}` before the real answer.
        /// Two calls happen here, so the test can tell them apart.
        /// </summary>
        [Fact]
        public async Task RunAsync_TextToolCall_IsNotStreamedButItsAnswerIs()
        {
            var chat = new StubChatService(
                """{"name":"stub_tool","arguments":{"query":"anything"}}""",
                "Here is the phrased result.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), new StubTool(), out _);

            var deltas = new List<string>();
            var run = await agent.RunAsync("look up my reading progress", onAnswerDelta: deltas.Add);

            run.Status.Should().Be(AgentStatus.ToolCompleted);
            chat.Requests.Should().HaveCount(2);

            deltas.Should().ContainSingle().Which.Should().Be("Here is the phrased result.");
        }

        /// <summary>
        /// The native path streams too, and only the phrasing answer.
        ///
        /// Worth pinning separately from the text path: the two backends reach the phrasing round by
        /// completely different routes, so a streaming callback wired into only one of them would be
        /// invisible in the other's tests.
        /// </summary>
        [Fact]
        public async Task RunAsync_NativeToolCall_StillStreamsThePhrasingAnswer()
        {
            var chat = new StubChatService()
                .ThenToolCall("stub_tool", """{"query":"anything"}""")
                .ThenTextChunks("Here is ", "the phrased ", "result.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), new StubTool(), out _);

            var deltas = new List<string>();
            var run = await agent.RunAsync("look up my reading progress", onAnswerDelta: deltas.Add);

            run.Status.Should().Be(AgentStatus.ToolCompleted);
            deltas.Should().HaveCount(3);
            string.Concat(deltas).Should().Be("Here is the phrased result.");
        }

        /// <summary>
        /// A rejected tool request answers the question instead of failing the turn.
        ///
        /// Neither <c>tools</c> nor <c>tool_choice: "required"</c> is universally supported — a
        /// provider that rejects either answers the whole request with a 400. The user asked a
        /// question; only the routing of it through a tool has broken.
        ///
        /// ⚠ This comment used to assert that <c>SupportsToolCalling</c> "is a capability of the
        /// <i>adapter</i>, not of whichever model the user picked". That was never true of the local
        /// backend, and acting on it is what let a chat-only model drive the agent — see
        /// <c>LocalModelCatalog.IsAgentCapable</c>. The flag is asked of the adapter, but since
        /// 2026-09-30 the local backend's answer depends on the selected model too.
        /// </summary>
        [Fact]
        public async Task RunAsync_ToolSelectionRejected_AnswersTheQuestionPlainly()
        {
            var chat = new StubChatService()
                .ThenThrow(new InvalidOperationException("Cloud provider error: HTTP 400: tools unsupported"))
                .ThenText("A mole is an amount of substance.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var deltas = new List<string>();
            var run = await agent.RunAsync("what page am I on in Dune?", onAnswerDelta: deltas.Add);

            run.Status.Should().Be(AgentStatus.Answered);
            run.UsedTools.Should().BeFalse();
            run.Answer.Should().Be("A mole is an amount of substance.");

            // Two attempts: the rejected one, then the plain one. The second must carry no schema,
            // or it would be rejected for the same reason.
            chat.Requests.Should().HaveCount(2);
            chat.Requests[0].Tools.Should().NotBeEmpty();
            chat.Requests[0].ForceToolCall.Should().BeTrue();
            chat.Requests[1].Tools.Should().BeEmpty();
            chat.Requests[1].ForceToolCall.Should().BeFalse();

            // The degraded answer still streams. Losing token-by-token feedback precisely when the
            // turn has already gone wrong once would be a poor place to lose it.
            deltas.Should().ContainSingle().Which.Should().Be("A mole is an amount of substance.");
        }

        /// <summary>
        /// An unavailable backend is <i>not</i> degraded past.
        ///
        /// The distinction is what makes the degradation above safe rather than a blanket swallow: a
        /// backend that cannot run cannot answer the plain call either, so retrying would buy a
        /// second failing round trip and then report the identical error. One request, not two.
        /// </summary>
        [Fact]
        public async Task RunAsync_ToolSelectionBackendUnavailable_PropagatesWithoutARetry()
        {
            var chat = new StubChatService()
                .ThenThrow(new LlmBackendUnavailableException("Local model is not compiled into this build."));
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var act = async () => await agent.RunAsync("what page am I on in Dune?");

            await act.Should().ThrowAsync<LlmBackendUnavailableException>()
                .WithMessage("*not compiled into this build*");

            chat.Requests.Should().ContainSingle();
        }

        /// <summary>
        /// Cancellation is never treated as a failure to work around.
        /// </summary>
        [Fact]
        public async Task RunAsync_ToolSelectionCancelled_Propagates()
        {
            var chat = new StubChatService().ThenThrow(new OperationCanceledException());
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var act = async () => await agent.RunAsync("what page am I on in Dune?");

            await act.Should().ThrowAsync<OperationCanceledException>();
            chat.Requests.Should().ContainSingle();
        }

        /// <summary>
        /// A failed phrasing round falls back to the tool's own text, which is already written for the
        /// user.
        ///
        /// The action <i>happened</i> — the store was read, the record was resolved — so reporting a
        /// transport failure would misrepresent a successful action as one that did not happen. The
        /// empty answer routes into the same fallback the model's own silence does.
        /// </summary>
        [Fact]
        public async Task RunAsync_PhrasingCallFails_FallsBackToTheToolsOwnText()
        {
            var tool = new StubTool("the tool's own text");
            var chat = new StubChatService()
                .ThenToolCall("stub_tool", """{"query":"anything"}""")
                .ThenThrow(new InvalidOperationException("Cloud provider error: HTTP 400: bad tool role"));
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), tool, out _);

            var run = await agent.RunAsync("look up my reading progress");

            run.Status.Should().Be(AgentStatus.ToolCompleted);
            run.ToolName.Should().Be(StubTool.ToolName);

            // Exactly the tool's own text, because the phrasing call produced nothing. Naming the
            // content here — rather than depending on some production tool's sentence — is what lets
            // the assertion be exact without also pinning another component's copy.
            run.Answer.Should().Be("the tool's own text");
            chat.Requests.Should().HaveCount(2);
        }

        /// <summary>
        /// The agent reports every stage the status line needs, in order.
        ///
        /// This is the test that makes the status line real rather than decorative. The line can only
        /// show what the agent reports, and the stage it depends on most is
        /// <see cref="AgentStage.SelectingTool"/> — the prefill that takes tens of seconds on this
        /// device. If that report were dropped the line would simply stay blank for the entire wait,
        /// which is the exact failure it exists to fix, and nothing else in the suite would notice.
        ///
        /// The call is deliberately one whose result is <b>not</b> self-contained, because that is the
        /// only shape that reaches the phrasing round — and the phrasing round is the only way all
        /// five stages can occur. A <see cref="StubTool"/> supplies that shape explicitly, so this
        /// stays a test about the agent's stage reporting rather than about any one tool.
        /// </summary>
        [Fact]
        public async Task RunAsync_ReportsEveryStageInOrder()
        {
            var chat = new StubChatService()
                .ThenToolCall("stub_tool", """{"query":"anything"}""")
                .ThenText("Here is the phrased result.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), new StubTool(), out _);

            var stages = new List<AgentStage>();
            var run = await agent.RunAsync(
                "look up my reading progress", progress: new SynchronousProgress<AgentStage>(stages.Add));

            run.Status.Should().Be(AgentStatus.ToolCompleted);
            stages.Should().ContainInOrder(
                AgentStage.Routing,
                AgentStage.SelectingTool,
                AgentStage.RunningTool,
                AgentStage.Phrasing,
                AgentStage.Done);
        }

        /// <summary>
        /// Ordinary conversation never reports a tool stage.
        ///
        /// The status line exists because the tool round is slow; showing "Working out what to do…"
        /// for a question the rule-based detector already rejected would invent a wait that is not
        /// happening, and it would flash on every single message.
        /// </summary>
        [Fact]
        public async Task RunAsync_OrdinaryQuestion_NeverReportsAToolStage()
        {
            var chat = new StubChatService("A mole is an amount of substance.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var stages = new List<AgentStage>();
            await agent.RunAsync(
                "what is a mole?", progress: new SynchronousProgress<AgentStage>(stages.Add));

            stages.Should().ContainInOrder(AgentStage.Routing, AgentStage.Phrasing, AgentStage.Done);
            stages.Should().NotContain(AgentStage.SelectingTool);
            stages.Should().NotContain(AgentStage.RunningTool);
        }

        [Fact]
        public async Task RunAsync_WriteTool_StopsForConfirmationAndChangesNothing()
        {
            var store = StubOrganizerStore.WithBook("Dune", currentPage: 10, totalPages: 412);
            var chat = new StubChatService(
                """{"name":"set_book_progress","arguments":{"book":"Dune","page":120,"total_pages":412}}""");
            var agent = CreateAgent(chat, store, out _);

            var run = await agent.RunAsync("set Dune to page 120");

            run.Status.Should().Be(AgentStatus.AwaitingConfirmation);
            run.ProposedAction.Should().NotBeNull();
            run.ProposedAction!.Name.Should().Be("set_book_progress");

            // The safety property: nothing was written before the user agreed.
            store.ProgressWrites.Should().BeEmpty();
            chat.Requests.Should().HaveCount(1);
        }

        [Fact]
        public async Task ConfirmAsync_AfterApproval_AppliesTheWrite()
        {
            var store = StubOrganizerStore.WithBook("Dune", currentPage: 10, totalPages: 412);
            var chat = new StubChatService(
                """{"name":"set_book_progress","arguments":{"book":"Dune","page":120,"total_pages":412}}""",
                "Done.");
            var agent = CreateAgent(chat, store, out _);

            var pending = await agent.RunAsync("set Dune to page 120");
            var applied = await agent.ConfirmAsync(pending);

            store.ProgressWrites.Should().ContainSingle();
            store.ProgressWrites[0].Page.Should().Be(120);
            applied.Status.Should().Be(AgentStatus.ToolCompleted);

            // The tool's own sentence is the answer, so the write path makes no second call: one
            // request to select the tool, then nothing. Confirming a write should not cost a
            // prefill to say "done".
            chat.Requests.Should().HaveCount(1);
        }

        [Fact]
        public async Task RunAsync_ModelDeclinesTheTool_FallsBackToPlainChat()
        {
            var chat = new StubChatService(
                """{"name":"none","arguments":{}}""",
                "Here is a normal answer.");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var run = await agent.RunAsync("update my understanding of chemistry");

            // The detector said "command", the model disagreed. The user should get an answer, not
            // an error, and nothing should have been executed.
            run.Status.Should().Be(AgentStatus.Answered);
            run.Answer.Should().Be("Here is a normal answer.");
            chat.Requests.Should().HaveCount(2);
            chat.Requests[1].Tools.Should().BeEmpty();
        }

        [Fact]
        public async Task RunAsync_InvalidToolCall_ReportsWithoutExecuting()
        {
            var store = StubOrganizerStore.WithBook("Dune");
            var chat = new StubChatService(
                """{"name":"set_book_progress","arguments":{"book":"Dune","page":"lots","total_pages":1}}""");
            var agent = CreateAgent(chat, store, out _);

            var run = await agent.RunAsync("set the page in Dune");

            run.Status.Should().Be(AgentStatus.InvalidToolCall);
            run.Diagnostic.Should().Contain("page");
            store.ProgressWrites.Should().BeEmpty();

            // No automatic retry: on the local path the grammar should make this rare, and a retry
            // doubles a cost that is already measured in tens of seconds.
            chat.Requests.Should().HaveCount(1);
        }

        [Fact]
        public async Task RunAsync_AmbiguousBookName_FailsBeforeAskingForConfirmation()
        {
            var store = new StubOrganizerStore(
                new OrganizerItem("b1", "Dune", "Book", "Study", "Active", string.Empty),
                new OrganizerItem("b2", "Dune Messiah", "Book", "Study", "Active", string.Empty));

            var chat = new StubChatService(
                """{"name":"set_book_progress","arguments":{"book":"Dune","page":50,"total_pages":0}}""");
            var agent = CreateAgent(chat, store, out _);

            var run = await agent.RunAsync("set dune to page 50");

            // Resolving before confirming is the point: the user is never asked to authorise an
            // action that could not have happened. This used to return AwaitingConfirmation, and the
            // ambiguity only surfaced after the user had already said yes.
            run.Status.Should().Be(AgentStatus.ToolFailed);
            run.ProposedAction.Should().BeNull();
            run.Answer.Should().Contain("more than one");

            // Updating the wrong record silently is the failure this guards against.
            store.ProgressWrites.Should().BeEmpty();

            // And it is free: resolution is a store lookup, not another model call.
            chat.Requests.Should().HaveCount(1);
        }

        [Fact]
        public async Task RunAsync_WriteTool_ConfirmationNamesTheResolvedRecord()
        {
            var store = StubOrganizerStore.WithBook("Dune", currentPage: 10, totalPages: 412);
            var chat = new StubChatService(
                """{"name":"set_book_progress","arguments":{"book":"Dune","page":120,"total_pages":412}}""");
            var agent = CreateAgent(chat, store, out _);

            var run = await agent.RunAsync("set Dune to page 120");

            run.Status.Should().Be(AgentStatus.AwaitingConfirmation);

            // The prompt describes what will change, not what the model asked for: the resolved
            // title, the page it is moving from, and the destination. Echoing the invocation would
            // be accurate about the request and silent about which record it lands on.
            run.Answer.Should().Contain("Dune");
            run.Answer.Should().Contain("page 10");
            run.Answer.Should().Contain("120");
            run.Answer.Should().NotContain("set_book_progress");

            store.ProgressWrites.Should().BeEmpty();
        }

        [Fact]
        public async Task RunAsync_ClampsAPageBeyondTheBookLength()
        {
            var store = StubOrganizerStore.WithBook("Dune", currentPage: 10, totalPages: 412);
            var chat = new StubChatService(
                """{"name":"set_book_progress","arguments":{"book":"Dune","page":4000,"total_pages":412}}""",
                "Done.");
            var agent = CreateAgent(chat, store, out _);

            var pending = await agent.RunAsync("set dune to page 4000");
            var run = await agent.ConfirmAsync(pending);

            store.ProgressWrites.Single().Page.Should().Be(412);
            run.Answer.Should().Contain("clamped");
        }

        [Fact]
        public async Task RunAsync_BackendWithoutToolCalling_AnswersWithoutAToolCall()
        {
            // Models the cloud adapter, which discards tool definitions. Forcing a call there would
            // produce prose that fails validation, so the agent must fall back to plain chat
            // instead — which is what keeps the default cloud configuration on its original path.
            var chat = new StubChatService("A mole is an amount of substance.")
            {
                SupportsToolCalling = false
            };
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var run = await agent.RunAsync("set the page in Dune to 120");

            run.Status.Should().Be(AgentStatus.Answered);
            run.UsedTools.Should().BeFalse();
            chat.Requests.Should().HaveCount(1);
            chat.Requests[0].Tools.Should().BeEmpty();
            chat.Requests[0].ForceToolCall.Should().BeFalse();
        }

        [Fact]
        public async Task SupportsToolCalling_ReflectsTheBackend()
        {
            var capable = CreateAgent(new StubChatService(), StubOrganizerStore.WithBook("Dune"), out _);
            capable.SupportsToolCalling.Should().BeTrue();

            var incapable = CreateAgent(
                new StubChatService { SupportsToolCalling = false },
                StubOrganizerStore.WithBook("Dune"),
                out _);
            incapable.SupportsToolCalling.Should().BeFalse();
        }

        [Fact]
        public async Task RunAsync_NoToolsRegistered_DegradesToChat()
        {
            var chat = new StubChatService("Plain answer.");
            var agent = new LocalAgentService(chat, LlmToolRegistry.Empty);

            var run = await agent.RunAsync("set the page in Dune to 120");

            run.Status.Should().Be(AgentStatus.Answered);
            chat.Requests[0].Tools.Should().BeEmpty();
        }

        [Fact]
        public async Task RunAsync_EmptyInput_ReturnsImmediately()
        {
            var chat = new StubChatService("unused");
            var agent = CreateAgent(chat, StubOrganizerStore.WithBook("Dune"), out _);

            var run = await agent.RunAsync("   ");

            run.Answer.Should().BeEmpty();
            chat.Requests.Should().BeEmpty();
        }

        [Fact]
        public async Task ConfirmAsync_WithoutAProposedAction_Throws()
        {
            var agent = CreateAgent(new StubChatService(), StubOrganizerStore.WithBook("Dune"), out _);

            var act = async () => await agent.ConfirmAsync(AgentRun.Simple("nothing pending"));
            await act.Should().ThrowAsync<ArgumentException>();
        }
    }

    public class SearchOrganizerToolTests
    {
        [Fact]
        public async Task InvokeAsync_ReportsNoMatchAsASuccessfulNegative()
        {
            var tool = new SearchOrganizerTool(StubOrganizerStore.WithBook("Dune"));
            var invocation = MakeInvocation(tool, "search_organizer",
                ("query", "\"Neuromancer\""), ("kind", "\"any\""));

            var result = await tool.InvokeAsync(invocation);

            // "Nothing matched" is information. Modelling it as a failure would push the agent into
            // a retry loop that cannot succeed.
            result.Success.Should().BeTrue();
            result.Content.Should().Contain("No records matched");
        }

        [Fact]
        public async Task InvokeAsync_ReportsNoMatchWithoutAskingTheModelToRephraseIt()
        {
            // Measured on device 2026-09-30: leaving this branch non-self-contained sent the sentence
            // back through the model, which cost a whole model pass (67 s of a 308 s turn) and
            // returned "I don't have any book records available." -- an answer that reads as an empty
            // organizer when records are stored. The tool's own text is the better answer, and it
            // already exists.
            var tool = new SearchOrganizerTool(StubOrganizerStore.WithBook("Dune"));
            var invocation = MakeInvocation(tool, "search_organizer",
                ("query", "\"Neuromancer\""), ("kind", "\"book\""));

            var result = await tool.InvokeAsync(invocation);

            result.Success.Should().BeTrue();
            result.IsSelfContained.Should().BeTrue();
        }

        [Fact]
        public async Task InvokeAsync_ListsMatchesAndIsSelfContained()
        {
            var tool = new SearchOrganizerTool(
                StubOrganizerStore.WithBook("Dune", currentPage: 120, totalPages: 412));
            var invocation = MakeInvocation(tool, "search_organizer",
                ("query", "\"Dune\""), ("kind", "\"book\""));

            var result = await tool.InvokeAsync(invocation);

            result.Success.Should().BeTrue();
            result.IsSelfContained.Should().BeTrue();
            result.Content.Should().Contain("Dune");
            result.Content.Should().Contain("page 120 of 412");
        }

        [Fact]
        public async Task InvokeAsync_FindsABookWhoseStoredKindIsNotTheRequestedKind()
        {
            // The realistic shape: the model says kind="book", because that is the word the enum
            // offers, and the row is filed as Media, because that is what the classifier produces for
            // a book. This used to be rescued by retrying without the filter — which worked, but cost
            // a second search and told the user "nothing is filed as "book"", a sentence about this
            // app's schema in an answer about their books. The word is now translated *before* it
            // reaches the store, so the row is found on the first search and the answer stays about
            // the user's data. This test previously asserted the apology; it now asserts its absence.
            var tool = new SearchOrganizerTool(
                StubOrganizerStore.WithBook("Dune", currentPage: 137, totalPages: 412));
            var invocation = MakeInvocation(tool, "search_organizer",
                ("query", "\"Dune\""), ("kind", "\"book\""));

            var result = await tool.InvokeAsync(invocation);

            result.Success.Should().BeTrue();
            result.Content.Should().Contain("page 137 of 412");
            result.Content.Should().NotContain("searched every kind");
            result.Content.Should().NotContain("nothing is filed as");
        }

        [Fact]
        public async Task InvokeAsync_FindsABookFiledAsLearning()
        {
            // The other half of why "book" resolves to a *set*. Folding it onto Media alone would fix
            // the case above and break this one, which is the whole reason the store filter takes a
            // list rather than a single kind.
            var tool = new SearchOrganizerTool(
                StubOrganizerStore.WithBook(
                    "Dune", currentPage: 12, totalPages: 412, kind: "Learning"));
            var invocation = MakeInvocation(tool, "search_organizer",
                ("query", "\"Dune\""), ("kind", "\"book\""));

            var result = await tool.InvokeAsync(invocation);

            result.Content.Should().Contain("page 12 of 412");
            result.Content.Should().NotContain("searched every kind");
        }

        [Theory]
        [InlineData("plan")]
        [InlineData("idea")]
        public async Task InvokeAsync_CanFilterByAKindTheClassifierProduces(string kind)
        {
            // Measured 2026-09-30: PersonalOrganizerClassifier emits Plan and Idea, but neither was in
            // the enum, so no filter could ever select one — the only route was `any`, a precision
            // loss rather than a wrong answer, but it meant the enum described a taxonomy this app
            // does not have. The kind comparison is case-insensitive, so the model's lower-case word
            // reaches the stored "Plan".
            var stored = char.ToUpperInvariant(kind[0]) + kind[1..];
            var store = new StubOrganizerStore(
                new OrganizerItem("r1", "Quarterly plan", stored, "Work", "Active", string.Empty));

            var tool = new SearchOrganizerTool(store);
            var invocation = MakeInvocation(tool, "search_organizer",
                ("query", "\"Quarterly\""), ("kind", $"\"{kind}\""));

            var result = await tool.InvokeAsync(invocation);

            result.Content.Should().Contain("Quarterly plan");
            result.Content.Should().NotContain("searched every kind");
        }

        [Fact]
        public async Task EveryKindOfferedByTheEnumCanActuallyMatch()
        {
            // The invariant the enum was breaking. It offered `book`, which no record can have, so the
            // model could choose a value that could never succeed — and the fallback is precisely what
            // kept that invisible, because the answer still arrived. A filter vocabulary containing an
            // unmatchable word is a defect whether or not something rescues it, so the assertion is
            // "no fallback was needed", not "a result came back".
            //
            // Kinds PersonalOrganizerClassifier can actually emit (2026-09-30). `Contact` is declared
            // in PersonalOrganizerKinds but never emitted by the classifier, which is why it is absent
            // from the enum and from this list.
            string[] producible =
            {
                "Project", "Task", "Plan", "Idea", "Note", "Link",
                "Resource", "Learning", "Media", "Account", "Finance", "Document", "Unknown"
            };

            var store = new StubOrganizerStore(producible
                .Select((k, i) => new OrganizerItem($"r{i}", "Widget", k, "Work", "Active", string.Empty))
                .ToArray());

            var tool = new SearchOrganizerTool(store);

            using var schema = System.Text.Json.JsonDocument.Parse(tool.ParametersJsonSchema);
            var values = schema.RootElement
                .GetProperty("properties").GetProperty("kind").GetProperty("enum")
                .EnumerateArray()
                .Select(v => v.GetString()!)
                .ToArray();

            // The grammar forces every declared parameter to be supplied, so the escape hatch has to
            // be a legal enum value rather than an omitted one.
            values.Should().Contain("any");

            foreach (var value in values)
            {
                var invocation = MakeInvocation(tool, "search_organizer",
                    ("query", "\"Widget\""), ("kind", $"\"{value}\""));

                var result = await tool.InvokeAsync(invocation);

                result.Content.Should().NotContain(
                    "searched every kind",
                    $"the enum offers '{value}' but it matches no stored kind, so the model can pick a "
                    + "value that can never succeed");
                result.Content.Should().Contain("Widget", $"'{value}' matched nothing");
            }
        }

        [Fact]
        public void Parse_RejectsAKindOutsideTheEnum()
        {
            // Discovered while writing the test below: the local path cannot even deliver an
            // out-of-enum kind, because LlmToolCallParser validates the argument against the schema.
            // That is what makes the enum's contents load-bearing rather than cosmetic — a value in the
            // enum is one the model *can* choose, and a value missing from it is one the model is
            // prevented from choosing. It also means the fallback in InvokeAsync is unreachable from
            // the local backend entirely, and exists only for a provider that calls tools natively.
            var tool = new SearchOrganizerTool(StubOrganizerStore.WithBook("Dune"));

            var parsed = LlmToolCallParser.Parse(
                """{"name":"search_organizer","arguments":{"query":"Dune","kind":"tome"}}""",
                new LlmToolRegistry(new[] { tool }));

            parsed.Invocation.Should().BeNull();
            parsed.Error.Should().Contain("must be one of");
        }

        [Fact]
        public async Task InvokeAsync_StillFallsBackForAKindTheLocalParserWouldNeverDeliver()
        {
            // The fallback is a cloud-path safety net, so it is exercised through a directly built
            // invocation rather than through the parser (which would reject the call — see
            // Parse_RejectsAKindOutsideTheEnum). It must stay: a native tool-calling provider is not
            // constrained by this app's enum, and the taxonomy is user data that "will not always
            // cooperate" — SetBookProgressTool's words. A record filed as Resource has to answer a
            // lookup phrased with a kind this app does not store.
            var store = new StubOrganizerStore(
                new OrganizerItem("r1", "Dune", "Resource", "Work", "Active", string.Empty));

            var tool = new SearchOrganizerTool(store);
            var invocation = new LlmToolInvocation(
                "search_organizer",
                new Dictionary<string, System.Text.Json.JsonElement>
                {
                    ["query"] = System.Text.Json.JsonSerializer.SerializeToElement("Dune"),
                    ["kind"] = System.Text.Json.JsonSerializer.SerializeToElement("tome")
                });

            var result = await tool.InvokeAsync(invocation);

            result.Content.Should().Contain("Dune");
            result.Content.Should().Contain("searched every kind");
        }

        /// <summary>
        /// A withheld record is reported as withheld, not printed as a blank row.
        ///
        /// The store blanks a sensitive record's contents (OrganizerStoreAdapter.ToRedacted); this is
        /// the wording the user then reads. It matters because the two readings of a blank row are
        /// opposites — "the agent lost the record" and "the agent is declining to read it" — and only
        /// one of them is the feature working.
        ///
        /// The item is built here rather than produced by a store because the *survival* half of the
        /// property is proven against a real database in OrganizerStoreAdapterTests. What is under
        /// test in this file is the sentence.
        /// </summary>
        [Fact]
        public async Task InvokeAsync_SaysWhyARowIsBlankInsteadOfPrintingAnEmptyOne()
        {
            var store = new StubOrganizerStore(
                new OrganizerItem("b1", "Dune", "Media", "Study", "Active", string.Empty),
                new OrganizerItem(
                    "s1",
                    OrganizerItem.RedactedTitle,
                    "Account",
                    string.Empty,
                    string.Empty,
                    string.Empty)
                {
                    IsRedacted = true
                });

            var tool = new SearchOrganizerTool(store);
            var result = await tool.InvokeAsync(MakeInvocation(tool, "search_organizer",
                ("query", "\"\""), ("kind", "\"any\"")));

            result.Content.Should().Contain("Dune");
            result.Content.Should().Contain(OrganizerItem.RedactedTitle);
            result.Content.Should().Contain("marked sensitive");
            result.Content.Should().Contain("Organizer");

            // Not dressed up as an ordinary record: a redacted item has no area and no progress, and
            // Describe must not imply otherwise by rendering the separators around them.
            result.Content.Should().NotContain($"{OrganizerItem.RedactedTitle} [Account/");
        }

        /// <summary>
        /// A withheld record is never reported as "no match".
        ///
        /// This is the sentence that would be a lie: the store can see the record, and the user has
        /// no way to tell "nothing matched" apart from "something matched and I am not showing it".
        /// The same reasoning that made the no-match branch self-contained — the tool's text is
        /// already the answer — is what makes the wording here load-bearing.
        /// </summary>
        [Fact]
        public async Task InvokeAsync_DoesNotReportNoMatchWhenARecordWasWithheld()
        {
            var store = new StubOrganizerStore(
                new OrganizerItem(
                    "s1",
                    OrganizerItem.RedactedTitle,
                    "Account",
                    string.Empty,
                    string.Empty,
                    string.Empty)
                {
                    IsRedacted = true
                });

            var tool = new SearchOrganizerTool(store);
            var result = await tool.InvokeAsync(MakeInvocation(tool, "search_organizer",
                ("query", "\"\""), ("kind", "\"any\"")));

            result.Success.Should().BeTrue();
            result.Content.Should().NotContain("No records matched");
            result.Content.Should().Contain("marked sensitive");
        }

        [Fact]
        public async Task InvokeAsync_DoesNotFallBackWhenTheQueryItselfMatchesNothing()
        {
            // The fallback must not turn a genuine negative into a false positive by widening the
            // search whenever it feels like it -- only an empty *kind* result is retried, and only
            // the query decides the outcome.
            var tool = new SearchOrganizerTool(StubOrganizerStore.WithBook("Dune"));
            var invocation = MakeInvocation(tool, "search_organizer",
                ("query", "\"Neuromancer\""), ("kind", "\"book\""));

            var result = await tool.InvokeAsync(invocation);

            result.Success.Should().BeTrue();
            result.Content.Should().Contain("No book records matched");
            result.Content.Should().NotContain("searched every kind");
        }

        [Fact]
        public void RequiresConfirmation_IsFalseForAReadTool()
        {
            new SearchOrganizerTool(StubOrganizerStore.WithBook("Dune"))
                .RequiresConfirmation.Should().BeFalse();
        }

        [Fact]
        public void RequiresConfirmation_IsTrueForAWriteTool()
        {
            new SetBookProgressTool(StubOrganizerStore.WithBook("Dune"))
                .RequiresConfirmation.Should().BeTrue();
        }

        [Fact]
        public void OnlyTheWriteToolIsResolvable()
        {
            new SetBookProgressTool(StubOrganizerStore.WithBook("Dune"))
                .Should().BeAssignableTo<IResolvableLlmTool>();

            // A read tool has nothing to preview, which is exactly why this is a separate interface
            // rather than a member every tool has to implement — most would implement it as a lie.
            new SearchOrganizerTool(StubOrganizerStore.WithBook("Dune"))
                .Should().NotBeAssignableTo<IResolvableLlmTool>();
        }

        [Fact]
        public async Task PreviewAsync_DescribesTheResolvedRecordRatherThanTheModelWording()
        {
            var tool = new SetBookProgressTool(
                StubOrganizerStore.WithBook("Dune", currentPage: 10, totalPages: 412));

            var invocation = MakeInvocation(
                tool, "set_book_progress",
                ("book", "\"Dune\""), ("page", "120"), ("total_pages", "412"));

            var preview = await tool.PreviewAsync(invocation);

            preview.CanApply.Should().BeTrue();

            // Where it is now, where it is going, and the total — none of which the raw invocation
            // says, and all of which the user is being asked to approve.
            preview.Description.Should().Contain("Dune");
            preview.Description.Should().Contain("page 10");
            preview.Description.Should().Contain("120");
            preview.Description.Should().Contain("412");
        }

        [Fact]
        public async Task PreviewAsync_OnAnAmbiguousName_BlocksWithoutWriting()
        {
            var store = new StubOrganizerStore(
                new OrganizerItem("b1", "Dune", "Book", "Study", "Active", string.Empty),
                new OrganizerItem("b2", "Dune Messiah", "Book", "Study", "Active", string.Empty));

            var tool = new SetBookProgressTool(store);
            var invocation = MakeInvocation(
                tool, "set_book_progress",
                ("book", "\"Dune\""), ("page", "50"), ("total_pages", "0"));

            var preview = await tool.PreviewAsync(invocation);

            preview.CanApply.Should().BeFalse();
            preview.Description.Should().Contain("more than one");
            store.ProgressWrites.Should().BeEmpty();
        }

        /// <summary>
        /// The property that makes a preview trustworthy: it must describe the same action that
        /// <see cref="ILlmTool.InvokeAsync"/> performs, including the page clamp. If the two could
        /// diverge, the confirmation would be a confident description of something that never
        /// happens — worse than having no preview, because the user would approve one thing and get
        /// another.
        /// </summary>
        [Fact]
        public async Task PreviewAsync_AndInvokeAsync_AgreeOnTheTargetAndTheClamp()
        {
            var store = StubOrganizerStore.WithBook("Dune", currentPage: 10, totalPages: 412);
            var tool = new SetBookProgressTool(store);

            // Deliberately out of range, so the shared clamp is what is under test.
            var invocation = MakeInvocation(
                tool, "set_book_progress",
                ("book", "\"Dune\""), ("page", "4000"), ("total_pages", "412"));

            var preview = await tool.PreviewAsync(invocation);
            var result = await tool.InvokeAsync(invocation);

            var write = store.ProgressWrites.Should().ContainSingle().Subject;
            write.Page.Should().Be(412);

            result.Success.Should().BeTrue();
            preview.Description.Should().Contain("412");

            // The preview warned about the clamp before the write happened.
            preview.Description.Should().Contain("clamped");
        }

        /// <summary>
        /// Builds a real invocation by round-tripping through the parser, so these tests exercise
        /// the same validation the agent does rather than hand-constructing arguments.
        /// </summary>
        private static LlmToolInvocation MakeInvocation(
            ILlmTool tool,
            string name,
            params (string Key, string Json)[] arguments)
        {
            var json = "{\"name\":\"" + name + "\",\"arguments\":{"
                + string.Join(",", arguments.Select(a => $"\"{a.Key}\":{a.Json}"))
                + "}}";

            var parsed = LlmToolCallParser.Parse(json, new LlmToolRegistry(new[] { tool }));
            parsed.Invocation.Should().NotBeNull(parsed.Error);
            return parsed.Invocation!;
        }
    }

    public class LlmRouterServiceTests
    {
        [Fact]
        public void SelectBackend_LocalRequestedButUnavailable_FallsBackToCloud()
        {
            var settings = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderLocal,
                LocalLlmFallbackToCloud = true
            };

            var router = CreateRouter(settings);

            // LocalLlamaService compiles to a throwing stub under net9.0, so IsAvailable is false
            // and the router should silently escalate rather than fail the user's request.
            router.IsAvailable.Should().BeTrue();
        }

        [Fact]
        public async Task StreamAsync_LocalRequestedWithoutFallback_ThrowsActionableError()
        {
            var settings = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderLocal,
                LocalLlmFallbackToCloud = false
            };

            var router = CreateRouter(settings);
            var request = new LlmChatRequest { Messages = new[] { LlmMessage.User("hi") } };

            var act = async () =>
            {
                await foreach (var _ in router.StreamAsync(request)) { }
            };

            await act.Should().ThrowAsync<LlmBackendUnavailableException>()
                .WithMessage("*not compiled into this build*");
        }

        [Fact]
        public async Task StreamAsync_CloudProvider_DoesNotReportALocalBackendProblem()
        {
            // The router must dispatch to cloud without ever consulting the local backend's
            // availability. With no API key configured the cloud adapter fails for its own reason,
            // which is how the test tells the two paths apart.
            var settings = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderCloud,
                OpenRouterApiKey = string.Empty
            };

            var router = CreateRouter(settings);
            var request = new LlmChatRequest
            {
                Model = "some/model",
                Messages = new[] { LlmMessage.User("hi") }
            };

            var act = async () =>
            {
                await foreach (var _ in router.StreamAsync(request)) { }
            };

            await act.Should().ThrowAsync<LlmBackendUnavailableException>()
                .WithMessage("*API key*");
        }

        /// <summary>
        /// The two lanes are genuinely independent: a command reaches the cloud even when chat is
        /// pinned to a local backend that cannot run.
        ///
        /// This is the whole point of the split. Conversation wants the smallest local model, which
        /// answers 4.75× faster; tool calling is the capability the smallest quantisations lose
        /// first, so it wants the largest model available. One setting for both forced a choice
        /// between a slow chat and an unreachable agent.
        /// </summary>
        [Fact]
        public async Task StreamAsync_AgentLaneOnCloud_IsReachedEvenWhenTheChatLaneIsLocalAndUnusable()
        {
            var settings = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderLocal,
                AgentLlmProvider = LlmRouterService.ProviderCloud,
                LocalLlmFallbackToCloud = false,
                OpenRouterApiKey = string.Empty
            };

            var router = CreateRouter(settings);
            var request = new LlmChatRequest
            {
                Purpose = LlmPurpose.Agent,
                Model = "some/model",
                Messages = new[] { LlmMessage.User("what page am I on in Dune?") }
            };

            var act = async () =>
            {
                await foreach (var _ in router.StreamAsync(request)) { }
            };

            // The cloud adapter's own complaint, not the local backend's — so the request really
            // took the agent lane and never consulted the chat lane's availability.
            await act.Should().ThrowAsync<LlmBackendUnavailableException>()
                .WithMessage("*API key*");
        }

        /// <summary>
        /// ...and the converse, so the test above cannot pass by the router ignoring the lane and
        /// always choosing cloud.
        /// </summary>
        [Fact]
        public async Task StreamAsync_ChatLaneStaysLocal_WhenTheAgentLaneIsCloud()
        {
            var settings = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderLocal,
                AgentLlmProvider = LlmRouterService.ProviderCloud,
                LocalLlmFallbackToCloud = false
            };

            var router = CreateRouter(settings);
            var request = new LlmChatRequest
            {
                Purpose = LlmPurpose.Chat,
                Messages = new[] { LlmMessage.User("hello") }
            };

            var act = async () =>
            {
                await foreach (var _ in router.StreamAsync(request)) { }
            };

            await act.Should().ThrowAsync<LlmBackendUnavailableException>()
                .WithMessage("*not compiled into this build*");
        }

        /// <summary>
        /// <see cref="LlmRouterService.SupportsToolCalling"/> answers for the agent lane, and
        /// <see cref="LlmRouterService.UnavailabilityReason"/> for the chat lane.
        ///
        /// They are answered for different lanes on purpose, and the two cases below share no
        /// answer by accident: the chat lane is identical within each pair, so a property that read
        /// the wrong lane — or returned a constant — inverts one of the two assertions.
        /// </summary>
        [Fact]
        public void SupportsToolCalling_FollowsTheAgentLane_NotTheChatLane()
        {
            var agentOnCloud = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderLocal,
                AgentLlmProvider = LlmRouterService.ProviderCloud,
                LocalLlmFallbackToCloud = false
            };

            // Agent lane unset, so it defers to a chat lane that cannot run under net9.0.
            var agentDefersToLocal = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderLocal,
                LocalLlmFallbackToCloud = false
            };

            CreateRouter(agentOnCloud).SupportsToolCalling.Should().BeTrue(
                "the cloud adapter has a native tools/tool_choice round trip");
            CreateRouter(agentDefersToLocal).SupportsToolCalling.Should().BeFalse(
                "the agent lane defers to a chat lane that cannot serve a request");
        }

        [Fact]
        public void UnavailabilityReason_FollowsTheChatLane_NotTheAgentLane()
        {
            var chatBrokenAgentFine = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderLocal,
                AgentLlmProvider = LlmRouterService.ProviderCloud,
                LocalLlmFallbackToCloud = false
            };

            var chatFineAgentBroken = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderCloud,
                AgentLlmProvider = LlmRouterService.ProviderLocal,
                LocalLlmFallbackToCloud = false
            };

            // Every turn starts conversational, so a broken chat lane must be reported even though
            // the agent lane is healthy — the caller aborts the turn on a non-null reason.
            CreateRouter(chatBrokenAgentFine).UnavailabilityReason.Should().NotBeNull();
            CreateRouter(chatFineAgentBroken).UnavailabilityReason.Should().BeNull();
        }

        /// <summary>
        /// The default agent lane is "whatever chat uses", so a configuration that predates the
        /// lane routes exactly as it did before.
        ///
        /// That matters most for a local agent: a cloud default would have silently taken offline
        /// use away from anyone who had deliberately chosen Local.
        /// </summary>
        [Fact]
        public async Task StreamAsync_AgentLaneUnset_DefersToTheChatLane()
        {
            var settings = new LlmTestSettings
            {
                LlmProvider = LlmRouterService.ProviderLocal,
                AgentLlmProvider = string.Empty,
                LocalLlmFallbackToCloud = false
            };

            var router = CreateRouter(settings);
            var request = new LlmChatRequest
            {
                Purpose = LlmPurpose.Agent,
                Messages = new[] { LlmMessage.User("what page am I on in Dune?") }
            };

            var act = async () =>
            {
                await foreach (var _ in router.StreamAsync(request)) { }
            };

            await act.Should().ThrowAsync<LlmBackendUnavailableException>()
                .WithMessage("*not compiled into this build*");
        }

        private static LlmRouterService CreateRouter(ISettingsService settings)
        {
            var downloadService = new StubModelDownloadService();
            var local = new LocalLlamaService(settings, downloadService);

            // The router takes the concrete CloudLlmService, which needs an OpenRouterService.
            // Building a real one is fine here because the cloud branch fails on the missing API
            // key before any HTTP call is made.
            var openRouter = new OpenRouterService(new System.Net.Http.HttpClient(), settings);
            var cloudService = new CloudLlmService(openRouter, settings);

            return new LlmRouterService(settings, local, cloudService);
        }

        /// <summary>Minimal download-service double: the router only asks for a path.</summary>
        private sealed class StubModelDownloadService : IModelDownloadService
        {
            public string GetInstalledPath(LocalModelDescriptor model) =>
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), model.Id + ".gguf");

            public Task<LocalModelState> GetStateAsync(
                LocalModelDescriptor model,
                System.Threading.CancellationToken cancellationToken = default) =>
                Task.FromResult(new LocalModelState(
                    model, ModelInstallState.NotInstalled, 0, 0, GetInstalledPath(model)));

            public Task<string> DownloadAsync(
                LocalModelDescriptor model,
                IProgress<ModelDownloadProgress>? progress = null,
                System.Threading.CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task DeleteAsync(
                LocalModelDescriptor model,
                System.Threading.CancellationToken cancellationToken = default) =>
                Task.CompletedTask;

            public Task<long> GetFreeSpaceBytesAsync() => Task.FromResult(-1L);

            public Task ClearOrphanedPartialsAsync(
                System.Threading.CancellationToken cancellationToken = default) =>
                Task.CompletedTask;
        }
    }

    public class LocalModelCatalogTests
    {
        [Fact]
        public void FindById_IsCaseInsensitiveAndTolerantOfEmptyInput()
        {
            LocalModelCatalog.FindById("TERNARY-BONSAI-1.7B").Should().NotBeNull();
            LocalModelCatalog.FindById(null).Should().BeNull();
            LocalModelCatalog.FindById("  ").Should().BeNull();
            LocalModelCatalog.FindById("does-not-exist").Should().BeNull();
        }

        [Fact]
        public void EveryCatalogEntryHasDistinctIdAndUsableSuffix()
        {
            LocalModelCatalog.All.Select(m => m.Id).Should().OnlyHaveUniqueItems();
            LocalModelCatalog.All.Should().OnlyContain(m =>
                m.FileNameSuffix.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void ForToolCalling_ExcludesChatOnlyModels()
        {
            var toolCallers = LocalModelCatalog.ForToolCalling().ToList();

            // The Bonsai quants are chat models: quantization costs them ~29% of their
            // tool-calling ability, so they must not be offered to the agent loop.
            toolCallers.Should().NotContain(m => m.Id.Contains("bonsai"));
            toolCallers.Should().Contain(m => m.Id == "minicpm5-2b-q4");
        }

        /// <summary>
        /// The rule is decided by the tier and nothing else, for <b>every</b> entry in the catalogue.
        ///
        /// Iterating <see cref="LocalModelCatalog.All"/> rather than naming models is the point:
        /// adding an entry then forces a tier decision instead of inheriting a default, and the tier
        /// is what decides whether the agent may run on it.
        ///
        /// ⚠ What this test does <b>not</b> cover, and cannot: that anything *consults* the rule. It
        /// was written after finding that the rule existed as <c>ForToolCalling()</c> with a test
        /// like this one and no production caller at all — so a chat-only model reached the agent
        /// while this stayed green. The wiring lives in <c>LocalLlamaService.SupportsToolCalling</c>,
        /// which compiles to a stub under net9.0, so the only instrument for it is the device:
        /// set <c>LocalLlmModelId</c> to a chat-only model and read back
        /// <c>supportsToolCalling</c> from the DevConsole — it must be <c>false</c>.
        /// </summary>
        [Fact]
        public void IsAgentCapable_IsDecidedByTierForEveryModel()
        {
            foreach (var model in LocalModelCatalog.All)
            {
                LocalModelCatalog.IsAgentCapable(model.Id)
                    .Should().Be(
                        model.Tier == LocalModelTier.ToolCalling,
                        $"'{model.Id}' is tier {model.Tier}, and IsAgentCapable must follow the tier");
            }

            // An unknown or unset model is not agent-capable. This is the state a fresh install is
            // in — LocalLlmModelId defaults to empty — and reading it as "capable" is exactly the
            // mistake being guarded against.
            LocalModelCatalog.IsAgentCapable(null).Should().BeFalse();
            LocalModelCatalog.IsAgentCapable(string.Empty).Should().BeFalse();
            LocalModelCatalog.IsAgentCapable("no-such-model").Should().BeFalse();
        }

        /// <summary>
        /// Named individually, because the failure this guards against is one specific model
        /// reaching the agent — and because "chat only" is a claim in the catalogue's own Notes that
        /// nothing else checks.
        /// </summary>
        [Fact]
        public void IsAgentCapable_RejectsEveryChatOnlyModel()
        {
            LocalModelCatalog.IsAgentCapable("bonsai-1.7b-q1").Should().BeFalse();
            LocalModelCatalog.IsAgentCapable("ternary-bonsai-1.7b").Should().BeFalse();
            LocalModelCatalog.IsAgentCapable("qwen3.5-0.8b-q4").Should().BeFalse();

            LocalModelCatalog.IsAgentCapable("qwen3-1.7b-q4").Should().BeTrue();
            LocalModelCatalog.IsAgentCapable("minicpm5-2b-q4").Should().BeTrue();
        }

        [Fact]
        public void BuildDownloadUrl_EscapesTheFileName()
        {
            var model = LocalModelCatalog.All.First();
            var url = LocalModelCatalog.BuildDownloadUrl(model, "a file.gguf");

            url.Should().Contain("a%20file.gguf");
            url.Should().StartWith("https://huggingface.co/");
        }

        /// <summary>
        /// Every entry pins the file name and its hash, so a download is verified by content rather
        /// than by length alone, and resolving the name needs no repo-API round-trip.
        /// </summary>
        [Fact]
        public void EveryEntryPinsAFileNameAndASha256()
        {
            LocalModelCatalog.All.Should().OnlyContain(m =>
                !string.IsNullOrWhiteSpace(m.FileName) && !string.IsNullOrWhiteSpace(m.Sha256));
        }

        /// <summary>
        /// The hash must be a file hash, not a git blob id. The Hugging Face tree API returns both
        /// on the same entry — <c>oid</c> is the SHA-1 of the git blob (40 hex) and <c>lfs.oid</c>
        /// is the SHA-256 of the file (64 hex) — so the wrong one is easy to paste, and it would
        /// reject every download with a spurious "hash mismatch" that deletes the file.
        /// </summary>
        [Fact]
        public void EveryPinnedHashIsASha256AndNotAGitBlobId()
        {
            const string hex = "0123456789abcdef";

            foreach (var model in LocalModelCatalog.All)
            {
                model.Sha256!.Length.Should().Be(64, $"{model.Id}: a git blob oid is 40 characters");
                model.Sha256!.All(c => hex.Contains(c)).Should().BeTrue(
                    $"{model.Id}: '{model.Sha256}' is not lowercase hex");
            }
        }

        /// <summary>
        /// The suffix is what the downloader falls back to and what its error message quotes, so it
        /// has to keep describing the same file as the pinned name. When these drift, the failure is
        /// a download that throws "could not find a file ending in …" — which is exactly what an
        /// entry pointing at <c>Qwen/Qwen3-1.7B-GGUF</c> used to do, since that repo carries only a
        /// Q8_0 quant and the entry advertised Q4_K_M.
        /// </summary>
        [Fact]
        public void PinnedFileNameAgreesWithTheSuffix()
        {
            LocalModelCatalog.All.Should().OnlyContain(m =>
                m.FileName!.EndsWith(m.FileNameSuffix, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void NoTwoEntriesResolveToTheSameFile()
        {
            // Two entries pointing at one file means one of them is mislabelled, and the per-id
            // install paths would disagree about which model is actually on disk.
            LocalModelCatalog.All
                .Select(m => $"{m.RepoId}/{m.FileName}")
                .Should().OnlyHaveUniqueItems();
        }
    }
}
