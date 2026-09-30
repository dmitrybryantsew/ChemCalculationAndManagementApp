using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// Which step of a turn is running. Surfaced to the UI because the steps have wildly different
    /// durations on this device — a tool call is a prefill plus a short decode, while phrasing can
    /// be a second prefill — and a spinner with no explanation is indistinguishable from a hang.
    /// </summary>
    public enum AgentStage
    {
        /// <summary>Deciding whether this is a command at all. Instant, rule-based.</summary>
        Routing,

        /// <summary>Waiting on the model to choose a tool. Dominated by prefill.</summary>
        SelectingTool,

        /// <summary>Running deterministic C#.</summary>
        RunningTool,

        /// <summary>Waiting on the model to phrase the answer.</summary>
        Phrasing,

        Done
    }

    /// <summary>
    /// Runs one agent turn: decide, select, execute, answer.
    ///
    /// The shape of this loop is the whole argument of the design work, so it is worth stating
    /// plainly. On a 6 GB phone the expensive resource is not cleverness, it is <b>prefill</b>:
    /// every token of prompt is re-read by the model before it can say anything, and the measured
    /// rate on comparable silicon is in the tens of tokens per second. So the loop is built to
    /// touch the model as few times as possible:
    ///
    /// 1. <b>A rule decides whether to involve the model at all.</b> <see cref="CommandDetector"/>
    ///    costs nothing and rejects ordinary conversation, which is the majority of traffic.
    ///
    /// 2. <b>One call to pick a tool, under a grammar.</b> The model does exactly one thing here:
    ///    choose a tool and fill in its slots. The grammar removes the syntax failure mode.
    ///
    /// 3. <b>The tool runs in C#.</b> Arithmetic, lookups and formatting are deterministic. The
    ///    model is not asked to count, compare, or remember.
    ///
    /// 4. <b>The second call is skipped when it buys nothing.</b> If the tool's output is already a
    ///    finished answer, returning it directly saves a full prefill. This is the single largest
    ///    latency win available in the loop, and it is why <see cref="LlmToolResult.IsSelfContained"/>
    ///    exists.
    ///
    /// Note what is <i>not</i> here: there is no multi-step reasoning loop. A bounded loop is the
    /// natural extension, but each extra round costs a full prefill of a growing conversation, so
    /// on this hardware a loop is a design decision to be made deliberately rather than a default.
    /// </summary>
    public sealed class LocalAgentService
    {
        /// <summary>
        /// A tool call is a short JSON object. Capping the decode tightly bounds the worst case
        /// when the model starts rambling — which, under a grammar, it should not, but the cap is
        /// what makes that a bounded cost instead of an open-ended one.
        /// </summary>
        private const int ToolCallMaxTokens = 192;

        private const int AnswerMaxTokens = 512;

        /// <summary>
        /// Low but not zero. Tool selection is a classification task and benefits from a little
        /// slack; zero temperature makes small models lock onto a wrong-but-frequent tool.
        /// </summary>
        private const float ToolCallTemperature = 0.1f;

        private const float AnswerTemperature = 0.3f;

        private const string AnswerSystemPrompt =
            "Answer the user's question using the tool result above. Be brief and concrete. "
            + "Use only facts from the tool result; if it is missing something, say so.";

        private readonly ILlmChatService _chatService;
        private readonly LlmToolRegistry _registry;

        public LocalAgentService(ILlmChatService chatService, LlmToolRegistry registry)
        {
            _chatService = chatService;
            _registry = registry;
        }

        public LlmToolRegistry Registry => _registry;

        /// <summary>
        /// Whether the agent lane's backend can actually call tools.
        ///
        /// Exposed so a host can decide whether to route a turn through the agent at all, without
        /// also having to hold an <see cref="ILlmChatService"/> of its own — which would be a
        /// second router instance reporting the same thing.
        /// </summary>
        public bool SupportsToolCalling => _chatService.SupportsToolCalling;

        /// <summary>
        /// Why the backend this agent would use cannot run, or null if it can.
        ///
        /// Exposed alongside <see cref="SupportsToolCalling"/> because the two are not the same
        /// question and a host that only checks the flag will misroute: the flag is false both for
        /// "a chat-only local model on the agent lane" (route to the chat lane — plain streaming
        /// chat is exactly what such a model is good at) and for "a local backend was selected but
        /// is unusable" (do not route anywhere — report it). Only this property tells them apart.
        /// </summary>
        public string? UnavailabilityReason => _chatService.UnavailabilityReason;

        /// <summary>
        /// True when the next request would be served on-device, from the router's own selection.
        ///
        /// Pattern-matched rather than added to <see cref="ILlmChatService"/>: only the router can
        /// answer this, the other implementations would have to return a constant, and widening the
        /// interface would force every test double to grow a member that means nothing for it.
        /// False when the chat service is not a router — a test double, or a directly-injected
        /// backend — which is the honest answer for a service that does not route.
        /// </summary>
        public bool ActiveBackendIsLocal =>
            _chatService is LlmRouterService router && router.ActiveBackendIsLocal;

        /// <summary>
        /// Runs a turn end to end.
        /// </summary>
        /// <param name="userText">What the user said or typed.</param>
        /// <param name="conversationHistory">
        /// Prior turns, oldest first. Kept short by the caller — history is re-sent on every call
        /// and is therefore a direct latency cost.
        /// </param>
        /// <param name="systemPrompt">Application-level system prompt, when the caller has one.</param>
        /// <param name="onAnswerDelta">
        /// Called with each text delta of the <b>answer</b> as it arrives, so the UI can render token
        /// by token rather than waiting for the whole reply.
        ///
        /// Only the answer streams. The tool-selection turn deliberately never does: on the local
        /// path its output <i>is</i> the tool call, so forwarding it would print raw JSON into the
        /// chat, and on the cloud path it is not text at all. A caller that passes this gets the
        /// selection turn silently and then the answer live.
        /// </param>
        public async Task<AgentRun> RunAsync(
            string userText,
            IReadOnlyList<LlmMessage>? conversationHistory = null,
            string? systemPrompt = null,
            IProgress<AgentStage>? progress = null,
            CancellationToken cancellationToken = default,
            Action<string>? onAnswerDelta = null)
        {
            if (string.IsNullOrWhiteSpace(userText))
            {
                return AgentRun.Simple(string.Empty);
            }

            progress?.Report(AgentStage.Routing);

            // Step 1. The cheap gate. Most messages are conversation, not commands, and paying a
            // schema prefill for them would make the assistant feel broken.
            if (!CommandDetector.LooksLikeCommand(userText))
            {
                Debug.WriteLine($"[Agent] Not a command (score {CommandDetector.Score(userText)}); plain chat.");
                return await AnswerPlainlyAsync(
                    userText, conversationHistory, systemPrompt, progress, cancellationToken, onAnswerDelta);
            }

            // The tool path needs a backend that can actually honour ForceToolCall. Both adapters
            // advertise this honestly — cloud with a native `tool_choice`, local by consulting the
            // selected model's tier — so a false here means either a chat-only local model on the
            // agent lane or no reachable backend at all. Either way the honest answer is to answer
            // the question, not to force a tool call the backend cannot make.
            if (!_chatService.SupportsToolCalling)
            {
                Debug.WriteLine("[Agent] Agent-lane backend cannot call tools; plain chat.");
                return await AnswerPlainlyAsync(
                    userText, conversationHistory, systemPrompt, progress, cancellationToken, onAnswerDelta);
            }

            if (_registry.Tools.Count == 0)
            {
                // No tools registered (e.g. the store failed to initialise). Degrade to chat rather
                // than forcing a grammar with nothing to choose from.
                Debug.WriteLine("[Agent] Command detected but no tools are registered; plain chat.");
                return await AnswerPlainlyAsync(
                    userText, conversationHistory, systemPrompt, progress, cancellationToken, onAnswerDelta);
            }

            var messages = BuildMessages(userText, conversationHistory, systemPrompt);
            var definitions = _registry.BuildDefinitions();

            progress?.Report(AgentStage.SelectingTool);

            (string Text, LlmToolCall? ToolCall) selection;
            try
            {
                selection = await CollectWithToolCallAsync(
                    new LlmChatRequest
                    {
                        Messages = messages,
                        Tools = definitions,
                        ForceToolCall = true,

                        // The agent lane, which the router may point at a different backend than
                        // conversation. Tool calling is the capability the smallest local
                        // quantisations lose first, so this is where a cloud model earns its place
                        // even when chat runs on-device.
                        Purpose = LlmPurpose.Agent,
                        MaxTokens = ToolCallMaxTokens,
                        Temperature = ToolCallTemperature
                    },
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (LlmBackendUnavailableException)
            {
                // The backend itself cannot run. Rethrown rather than degraded: the plain-answer call
                // below would fail for exactly the same reason, so degrading would buy a second
                // failing round trip and then report the identical error.
                throw;
            }
            catch (Exception ex)
            {
                // The tool *attempt* failed, which is not the same as the turn failing. `tools` and
                // `tool_choice: "required"` are not universally supported — a provider that rejects
                // either answers the whole request with a 400 — and `SupportsToolCalling` is a
                // capability of *this adapter*, not of whichever model the user picked. The user
                // asked a question; only the routing of it through a tool has broken, so answering
                // plainly is strictly better than showing an error.
                //
                // This cannot mask a fatal failure: if the cause was fatal the plain call fails too
                // and its error reaches the caller unchanged, at the cost of one extra request in a
                // case that was already failing.
                Debug.WriteLine(
                    $"[Agent] Tool-selection request failed ({ex.Message}); answering plainly.");
                return await AnswerPlainlyAsync(
                    userText, conversationHistory, systemPrompt, progress, cancellationToken, onAnswerDelta);
            }

            // Prefer a structured call when the backend supplied one. The text parser still has to
            // exist — the local grammar emits text, and that is the whole point of it — but a cloud
            // model emits its call as a delta, and re-parsing that as text would fail outright: the
            // arguments are not wrapped in the {"name":…,"arguments":…} envelope the text parser
            // looks for.
            var parse = selection.ToolCall is not null
                ? LlmToolCallParser.ParseNative(selection.ToolCall, _registry)
                : LlmToolCallParser.Parse(selection.Text, _registry);

            if (parse.IsNoTool)
            {
                // The model declined. That is the detector being wrong, not a failure — answer the
                // question normally instead of showing the user a tool error.
                Debug.WriteLine("[Agent] Model declined to call a tool; falling back to plain chat.");
                return await AnswerPlainlyAsync(
                    userText, conversationHistory, systemPrompt, progress, cancellationToken, onAnswerDelta);
            }

            if (parse.Invocation is null)
            {
                Debug.WriteLine($"[Agent] Tool call invalid: {parse.Error}");
                return new AgentRun
                {
                    Status = AgentStatus.InvalidToolCall,
                    Answer = "I could not work out which action to take. Try rephrasing.",
                    Diagnostic = $"{parse.Error}\n\nRaw output:\n{Truncate(parse.RawText, 400)}",
                    UsedTools = true
                };
            }

            var invocation = parse.Invocation;
            var tool = _registry.Find(invocation.Name)!;

            // Step 2. Writes stop here and wait for a human. Reads continue.
            if (tool.RequiresConfirmation)
            {
                // Resolve before asking. The model supplied a name, not an id, so what it described
                // may not be what would actually change — and an ambiguous name discovered *after*
                // the user approved is one step worse than one discovered before it. This is also
                // the only place the resolved record can be shown, because ConfirmAsync
                // deliberately does not re-run the model (that would cost a prefill to re-derive
                // the same call).
                var preview = await PreviewSafelyAsync(tool, invocation, cancellationToken);

                if (preview is { CanApply: false })
                {
                    // Nothing to confirm. Asking anyway would invite the user to authorise an action
                    // that cannot happen, so the resolution failure is reported as the answer.
                    Debug.WriteLine($"[Agent] {tool.Name} cannot be applied: {preview.Description}");
                    progress?.Report(AgentStage.Done);

                    return new AgentRun
                    {
                        Status = AgentStatus.ToolFailed,
                        Answer = preview.Description,
                        ToolName = tool.Name,
                        UsedTools = true,
                        Diagnostic = $"Proposed call: {invocation.Describe()}"
                    };
                }

                progress?.Report(AgentStage.Done);

                return new AgentRun
                {
                    Status = AgentStatus.AwaitingConfirmation,

                    // Prefer the resolved description. The fallback is the raw invocation, which is
                    // what this used to always show — accurate about the model's request, but silent
                    // about which record it lands on.
                    Answer = preview is null
                        ? $"Confirm: {invocation.Describe()}?"
                        : $"Confirm: {preview.Description}",

                    ProposedAction = invocation,
                    ProposedDescription = preview?.Description,
                    ToolName = tool.Name,
                    UsedTools = true,
                    ResumeMessages = messages
                };
            }

            progress?.Report(AgentStage.RunningTool);
            var result = await InvokeSafelyAsync(tool, invocation, cancellationToken);

            return await CompleteAsync(
                tool, invocation, result, messages, progress, cancellationToken, onAnswerDelta);
        }

        /// <summary>
        /// Applies a write that the user has approved, then produces the answer.
        ///
        /// Takes the <see cref="AgentRun"/> that was returned from <see cref="RunAsync"/> rather
        /// than re-running the model: the pending action and the conversation state are already
        /// known, so re-deriving them would cost a prefill to arrive at the same answer.
        /// </summary>
        public async Task<AgentRun> ConfirmAsync(
            AgentRun pending,
            IProgress<AgentStage>? progress = null,
            CancellationToken cancellationToken = default,
            Action<string>? onAnswerDelta = null)
        {
            if (pending?.ProposedAction is null)
            {
                throw new ArgumentException("The run has no proposed action to confirm.", nameof(pending));
            }

            var tool = _registry.Find(pending.ProposedAction.Name)
                ?? throw new InvalidOperationException(
                    $"Tool '{pending.ProposedAction.Name}' is no longer registered.");

            progress?.Report(AgentStage.RunningTool);
            var result = await InvokeSafelyAsync(tool, pending.ProposedAction, cancellationToken);

            return await CompleteAsync(
                tool,
                pending.ProposedAction,
                result,
                pending.ResumeMessages ?? Array.Empty<LlmMessage>(),
                progress,
                cancellationToken,
                onAnswerDelta);
        }

        /// <summary>
        /// Turns a tool result into the final answer — directly when it is already an answer, via
        /// the model otherwise.
        /// </summary>
        private async Task<AgentRun> CompleteAsync(
            ILlmTool tool,
            LlmToolInvocation invocation,
            LlmToolResult result,
            IReadOnlyList<LlmMessage> messages,
            IProgress<AgentStage>? progress,
            CancellationToken cancellationToken,
            Action<string>? onAnswerDelta)
        {
            if (!result.Success)
            {
                progress?.Report(AgentStage.Done);

                // A tool failure is reported as-is rather than handed to the model to explain. The
                // tool's message is already written for the user and already accurate; paraphrasing
                // it would add a prefill and a chance to garble it.
                return new AgentRun
                {
                    Status = AgentStatus.ToolFailed,
                    Answer = result.Content,
                    ToolName = tool.Name,
                    ToolResult = result,
                    UsedTools = true
                };
            }

            if (result.IsSelfContained)
            {
                progress?.Report(AgentStage.Done);
                Debug.WriteLine($"[Agent] {tool.Name} returned a self-contained answer; skipping phrasing call.");

                return new AgentRun
                {
                    Status = AgentStatus.ToolCompleted,
                    Answer = result.DisplayText ?? result.Content,
                    ToolName = tool.Name,
                    ToolResult = result,
                    UsedTools = true
                };
            }

            progress?.Report(AgentStage.Phrasing);

            var phrasingMessages = new List<LlmMessage>(messages)
            {
                // Two shapes, because the two backends need different things. With a provider id, the
                // assistant turn has to be the call itself: a `tool` message is only valid when a
                // preceding assistant message carries that id in its `tool_calls`, so sending the
                // result alone is a 400. Without one — the text-parsed path — the call is described
                // in prose instead, which is the shape the local model is being re-prompted with.
                invocation.Id is null
                    ? LlmMessage.Assistant(invocation.Describe())
                    : LlmMessage.AssistantToolCall(new LlmToolCall
                    {
                        Id = invocation.Id,
                        Name = invocation.Name,
                        ArgumentsJson = invocation.ArgumentsJson
                    }),

                // The provider's id when there is one, null otherwise. Never the tool name: the
                // provider rejects an unrecognised id with a 400, so a name here would break every
                // phrasing round on the native path — the path least likely to be under test.
                LlmMessage.Tool(invocation.Id, result.Content),
                LlmMessage.System(AnswerSystemPrompt)
            };

            string answer;
            try
            {
                answer = await CollectAsync(
                    new LlmChatRequest
                    {
                        Messages = phrasingMessages,
                        Tools = Array.Empty<LlmToolDefinition>(),
                        ForceToolCall = false,

                        // Same lane as the selection round, deliberately. The tool call being
                        // answered was produced by the agent lane's model; splitting the exchange
                        // would mean the model writing the answer never saw the call it explains.
                        // It also keeps a provider id usable — that id is only meaningful to the
                        // provider that issued it.
                        Purpose = LlmPurpose.Agent,
                        MaxTokens = AnswerMaxTokens,
                        Temperature = AnswerTemperature
                    },
                    cancellationToken,
                    onAnswerDelta);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // The phrasing call is an enhancement, and by now the tool has produced text that was
                // already written for the user. Degrading to it keeps a successful action looking
                // successful — the action did happen, so reporting a transport failure would
                // misrepresent it as one that did not. An empty answer routes into the same fallback
                // as a model that returned nothing usable.
                //
                // This swallows LlmBackendUnavailableException as well, deliberately and unlike the
                // selection turn: there the plain call is the only thing that could produce an answer,
                // whereas here a complete one is already in hand.
                Debug.WriteLine($"[Agent] Phrasing call failed ({ex.Message}); using the tool's own text.");
                answer = string.Empty;
            }

            progress?.Report(AgentStage.Done);

            return new AgentRun
            {
                Status = AgentStatus.ToolCompleted,
                Answer = string.IsNullOrWhiteSpace(answer) ? result.Content : answer.Trim(),
                ToolName = tool.Name,
                ToolResult = result,
                UsedTools = true
            };
        }

        private async Task<AgentRun> AnswerPlainlyAsync(
            string userText,
            IReadOnlyList<LlmMessage>? history,
            string? systemPrompt,
            IProgress<AgentStage>? progress,
            CancellationToken cancellationToken,
            Action<string>? onAnswerDelta)
        {
            progress?.Report(AgentStage.Phrasing);

            var answer = await CollectAsync(
                new LlmChatRequest
                {
                    Messages = BuildMessages(userText, history, systemPrompt),
                    Tools = Array.Empty<LlmToolDefinition>(),
                    ForceToolCall = false,

                    // The chat lane, not the agent lane. This is conversation — a message that was
                    // not a command, or one the agent lane declined to turn into a call — so it
                    // belongs to whatever backend serves chat, which is usually the fast local
                    // model. That is the whole point of the split: an unrecognised question is
                    // answered on-device in a second rather than round-tripped to the cloud.
                    //
                    // Stated explicitly even though it is also the default, because it is a design
                    // decision rather than an omission: a request that forgets to tag itself gets
                    // the chat lane, which is the safe direction to fail in.
                    Purpose = LlmPurpose.Chat,
                    MaxTokens = AnswerMaxTokens,
                    Temperature = AnswerTemperature
                },
                cancellationToken,
                onAnswerDelta);

            progress?.Report(AgentStage.Done);
            return AgentRun.Simple(answer.Trim());
        }

        private static List<LlmMessage> BuildMessages(
            string userText,
            IReadOnlyList<LlmMessage>? history,
            string? systemPrompt)
        {
            var messages = new List<LlmMessage>();

            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                messages.Add(LlmMessage.System(systemPrompt!));
            }

            if (history is { Count: > 0 })
            {
                messages.AddRange(history);
            }

            messages.Add(LlmMessage.User(userText));
            return messages;
        }

        /// <summary>
        /// Asks a write tool what it would do, tolerating tools that cannot answer and previews that
        /// fail.
        ///
        /// Returns null to mean "no preview available", which the caller treats as "fall back to
        /// showing the raw invocation". That matters: a preview is a presentation improvement, so a
        /// preview that throws must not be allowed to turn into a functional failure. The action is
        /// still confirmation-gated either way — this only changes what the user is shown.
        /// </summary>
        private static async Task<LlmToolPreview?> PreviewSafelyAsync(
            ILlmTool tool,
            LlmToolInvocation invocation,
            CancellationToken cancellationToken)
        {
            if (tool is not IResolvableLlmTool resolvable)
            {
                return null;
            }

            try
            {
                return await resolvable.PreviewAsync(invocation, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Agent] Preview for {tool.Name} threw: {ex}");
                return null;
            }
        }

        /// <summary>
        /// Runs a tool, converting an unexpected exception into a failed result.
        ///
        /// Tools are ordinary code and can throw — a database can be locked, a file can vanish. An
        /// escaping exception would abort the turn and leave the UI with nothing to show, whereas a
        /// failed result becomes a sentence the user can act on.
        /// </summary>
        private static async Task<LlmToolResult> InvokeSafelyAsync(
            ILlmTool tool,
            LlmToolInvocation invocation,
            CancellationToken cancellationToken)
        {
            try
            {
                return await tool.InvokeAsync(invocation, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Agent] Tool {tool.Name} threw: {ex}");
                return LlmToolResult.Fail($"The {tool.Name} action failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Drains a streaming response, keeping both the text and any structured tool call.
        ///
        /// Both come back because the backends differ: the local grammar produces text, the cloud
        /// produces a native call. The caller decides which to trust — this method only needs to know
        /// the chunk shape, so that knowledge stays in one place.
        /// </summary>
        private async Task<(string Text, LlmToolCall? ToolCall)> CollectWithToolCallAsync(
            LlmChatRequest request,
            CancellationToken cancellationToken,
            Action<string>? onTextDelta = null)
        {
            var sb = new StringBuilder();
            LlmToolCall? toolCall = null;

            await foreach (var chunk in _chatService.StreamAsync(request, cancellationToken))
            {
                if (!string.IsNullOrEmpty(chunk.TextDelta))
                {
                    sb.Append(chunk.TextDelta);

                    // Forwarded as it arrives, not accumulated first: this is what lets the UI render
                    // the answer token by token instead of after the whole reply.
                    onTextDelta?.Invoke(chunk.TextDelta);
                }

                // Last one wins. A backend emits the completed call once, on its final chunk; a
                // second would mean two calls in one turn, which the agent does not support.
                if (chunk.ToolCall is not null)
                {
                    toolCall = chunk.ToolCall;
                }
            }

            return (sb.ToString(), toolCall);
        }

        private async Task<string> CollectAsync(
            LlmChatRequest request,
            CancellationToken cancellationToken,
            Action<string>? onTextDelta = null) =>
            (await CollectWithToolCallAsync(request, cancellationToken, onTextDelta)).Text;

        private static string Truncate(string value, int maxLength) =>
            value.Length <= maxLength ? value : value[..maxLength] + "…";
    }
}
