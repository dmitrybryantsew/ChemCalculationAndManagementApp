using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// Who produced a message. Mirrors the OpenAI / OpenRouter wire roles so the cloud
    /// adapter is a straight translation and no information is lost in either direction.
    /// </summary>
    public enum LlmRole
    {
        System,
        User,
        Assistant,
        Tool
    }

    /// <summary>
    /// One message in a conversation.
    /// </summary>
    public sealed class LlmMessage
    {
        public LlmRole Role { get; init; }
        public string Content { get; init; } = string.Empty;

        /// <summary>
        /// Tool calls requested by the assistant. Empty for every other role.
        ///
        /// <b>Nothing produces or consumes this yet.</b> The agent works by parsing the model's
        /// output <i>text</i> with <c>LlmToolCallParser</c>, which is exactly what the local GBNF
        /// grammar is built to emit, so no backend fills this in. It is the seam for native
        /// provider tool calling — the thing cloud tool calling needs, since a cloud model returns
        /// tool calls as structured deltas rather than as text to be parsed.
        /// </summary>
        public IReadOnlyList<LlmToolCall> ToolCalls { get; init; } = Array.Empty<LlmToolCall>();

        /// <summary>
        /// For <see cref="LlmRole.Tool"/>: the <b>provider's</b> id for the call this is the result
        /// of, or null when the call was derived from text and so has no provider id.
        ///
        /// Must never be a tool name. Providers reject an unrecognised <c>tool_call_id</c> with a
        /// 400, so a name here would not fail until a backend started emitting native tool calls —
        /// at which point every phrasing round trip would break, in the code path least likely to
        /// be under test.
        /// </summary>
        public string? ToolCallId { get; init; }

        public static LlmMessage System(string content) =>
            new() { Role = LlmRole.System, Content = content };

        public static LlmMessage User(string content) =>
            new() { Role = LlmRole.User, Content = content };

        public static LlmMessage Assistant(string content) =>
            new() { Role = LlmRole.Assistant, Content = content };

        /// <summary>
        /// The assistant turn that requested a tool call, in the shape a provider expects to see it
        /// again: the call itself, not a description of it.
        ///
        /// Needed because a <c>tool</c> message is only valid when a preceding assistant message
        /// carries the matching <c>tool_call_id</c> inside its <c>tool_calls</c>. Sending the tool
        /// result without this pairing is a 400 — which is why the text-parsed path, having no
        /// provider id, deliberately uses <see cref="Assistant"/> with prose instead.
        /// </summary>
        public static LlmMessage AssistantToolCall(LlmToolCall call) =>
            new() { Role = LlmRole.Assistant, Content = string.Empty, ToolCalls = new[] { call } };

        /// <summary>
        /// A tool result. <paramref name="toolCallId"/> is the provider's id from the call this
        /// answers, or null on the text-parsed path, where no provider id exists — see
        /// <see cref="ToolCallId"/>. Never pass a tool name.
        /// </summary>
        public static LlmMessage Tool(string? toolCallId, string content) =>
            new() { Role = LlmRole.Tool, Content = content, ToolCallId = toolCallId };
    }

    /// <summary>
    /// A single requested tool invocation.
    /// </summary>
    public sealed class LlmToolCall
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;

        /// <summary>
        /// Arguments as a JSON object. Always validated against the tool's schema before
        /// execution — the model is never trusted to produce a well-formed call.
        /// </summary>
        public string ArgumentsJson { get; init; } = "{}";
    }

    /// <summary>
    /// A tool the model may call. Kept deliberately small: on this device the schema is
    /// re-sent on every turn and prefill is the dominant latency term, so token count here
    /// translates directly into seconds of waiting.
    /// </summary>
    public sealed class LlmToolDefinition
    {
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;

        /// <summary>
        /// JSON Schema for the arguments object. Kept flat on purpose — nested objects cost
        /// prefill tokens and give the model more places to go wrong.
        /// </summary>
        public string ParametersJsonSchema { get; init; } = """{"type":"object","properties":{}}""";
    }

    /// <summary>
    /// Which lane a request belongs to.
    ///
    /// The app has two, and they are configured separately (<c>LlmProvider</c> and
    /// <c>AgentLlmProvider</c>) because they want opposite things from a model. Conversation is
    /// latency-bound, and a small local model answers 4.75× faster than the 1.1 GB one. Tool calling
    /// is a capability that aggressive quantisation damages first, so it wants the largest model
    /// available — which on this device means the cloud. One setting for both forced a choice
    /// between a slow chat and a broken agent.
    ///
    /// Only <c>LlmRouterService</c> reads this. Every other backend ignores it, because it has one
    /// lane and nothing to choose.
    /// </summary>
    public enum LlmPurpose
    {
        /// <summary>Conversation. Served on the chat lane.</summary>
        Chat,

        /// <summary>
        /// The agent's tool-selection and phrasing rounds. Served on the agent lane.
        ///
        /// Both rounds of one exchange share the lane deliberately. The phrasing round re-prompts
        /// with the result of a call the selecting model produced, so splitting the two across
        /// providers would mean the model writing the answer never saw the call it is answering.
        /// </summary>
        Agent
    }

    /// <summary>
    /// A chat completion request.
    /// </summary>
    public sealed class LlmChatRequest
    {
        /// <summary>
        /// Model to use. For cloud backends this is a provider model id; for the local backend it
        /// is a <c>LocalModelDescriptor.Id</c>. Null means "whatever the backend is configured
        /// with", which is only valid for cloud.
        /// </summary>
        public string? Model { get; init; }

        /// <summary>
        /// Which lane this request belongs to.
        ///
        /// Defaults to <see cref="LlmPurpose.Chat"/> because that is the safe default: a caller that
        /// has not thought about lanes is doing conversational work, and the chat lane is the one
        /// whose failure mode is a slow answer rather than a wrong tool.
        /// </summary>
        public LlmPurpose Purpose { get; init; } = LlmPurpose.Chat;

        public IReadOnlyList<LlmMessage> Messages { get; init; } = Array.Empty<LlmMessage>();
        public IReadOnlyList<LlmToolDefinition> Tools { get; init; } = Array.Empty<LlmToolDefinition>();
        public int MaxTokens { get; init; } = 512;
        public float Temperature { get; init; } = 0.2f;

        /// <summary>
        /// When true the local backend constrains decoding to a grammar that can only emit a
        /// tool call. This is what makes a 1B-2B model reliable enough to be useful — it
        /// removes the malformed-JSON failure mode instead of hoping it does not happen.
        /// Cloud backends honour this with their native tool-choice parameter.
        /// </summary>
        public bool ForceToolCall { get; init; }
    }

    /// <summary>
    /// One increment of a streamed completion.
    /// </summary>
    public sealed class LlmChatChunk
    {
        /// <summary>Text delta, when the model is producing prose.</summary>
        public string? TextDelta { get; init; }

        /// <summary>
        /// A complete tool call, set on the final chunk once its arguments have been assembled.
        ///
        /// This is the <b>cloud backend's</b> channel. The provider streams <c>tool_calls</c>
        /// fragments and <c>CloudLlmService</c> reassembles them here. The local backend leaves it
        /// null and emits the call as <see cref="TextDelta"/> instead, because that is the shape its
        /// GBNF grammar produces and the shape <c>LlmToolCallParser.Parse</c> understands.
        ///
        /// The agent accepts either: <c>ParseNative</c> for this, <c>Parse</c> for the text. So a
        /// backend may use whichever shape its transport naturally gives it — neither is
        /// "the" tool-calling representation.
        /// </summary>
        public LlmToolCall? ToolCall { get; init; }

        public bool IsFinal { get; init; }
        public string? FinishReason { get; init; }
    }

    /// <summary>
    /// Chat completion contract.
    ///
    /// Deliberately the same shape as <c>ITranscriptionService</c>: one interface, a router that
    /// picks a backend from settings, and an optional escalation to cloud. The difference is
    /// streaming, because a chat UI needs partial output and a whole-utterance contract cannot
    /// express it.
    /// </summary>
    public interface ILlmChatService
    {
        /// <summary>Short name for diagnostics and the settings UI, e.g. "LocalLlama".</summary>
        string BackendName { get; }

        /// <summary>
        /// Whether this backend can currently serve a request (model present, key configured,
        /// platform supported). Checked by the router before dispatch.
        /// </summary>
        bool IsAvailable { get; }

        /// <summary>
        /// Whether the backend that would serve a <b>tool round</b> can actually execute a tool call.
        ///
        /// Distinct from <see cref="IsAvailable"/>, and not a capability anyone can assume. Both
        /// adapters answer it honestly: the cloud adapter has a native <c>tools</c>/<c>tool_choice</c>
        /// round trip, and the local adapter asks whether the selected model's tier is
        /// <c>ToolCalling</c>. A local model can genuinely be one that cannot — aggressive
        /// quantisation damages instruction-following first, and a grammar makes a tool call
        /// <i>well-formed</i>, never <i>correct</i>, so a model that cannot follow the schema
        /// produces a valid call for the wrong tool.
        ///
        /// The router answers this for the <b>agent lane</b> (<see cref="LlmPurpose.Agent"/>),
        /// because the caller is asking whether the agent can run. It is deliberately not derived
        /// from the provider setting: the setting records what was requested, and a local model that
        /// is selected but unusable still cannot call tools.
        /// </summary>
        bool SupportsToolCalling { get; }

        /// <summary>
        /// Null when this backend can serve a request; otherwise a short, actionable reason why it
        /// cannot.
        ///
        /// This is deliberately separate from <see cref="SupportsToolCalling"/>. That flag answers
        /// "can tools run here", and a caller that treats it as "should I use the cloud instead"
        /// gets the wrong answer for the one configuration that matters: local selected, no model
        /// installed, fallback off. There, <c>SupportsToolCalling</c> is false — and a chat-only
        /// local model is false too, so the flag alone cannot tell the two apart — but the *right*
        /// response is to report the missing model, not to quietly send the user's message to a
        /// third party. Measured on hardware:
        /// the old behaviour produced a cloud request on a device with broken DNS, which blocked in
        /// <c>read(2)</c> and hung the turn indefinitely with no error and no way to recover.
        ///
        /// So the distinction the caller needs is "unusable, and here is why" versus "usable". That
        /// is what this property carries, and the router — which is the only thing that knows what
        /// the settings actually select — is what fills it in.
        /// </summary>
        string? UnavailabilityReason { get; }

        IAsyncEnumerable<LlmChatChunk> StreamAsync(
            LlmChatRequest request,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Thrown when a local backend is selected but cannot run — missing model, unsupported
    /// platform, or a missing native library. The router uses this to decide whether to fall
    /// back to cloud, so the message should be actionable.
    /// </summary>
    public sealed class LlmBackendUnavailableException : Exception
    {
        public LlmBackendUnavailableException(string message) : base(message) { }
        public LlmBackendUnavailableException(string message, Exception inner) : base(message, inner) { }
    }
}
