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
        /// <b>No backend sets this and the agent does not read it.</b> Tool calls are parsed from
        /// the accumulated <see cref="TextDelta"/> text instead, because that is the shape the local
        /// grammar emits and the shape <c>LlmToolCallParser</c> understands. Retained as the seam
        /// for native provider tool calling, which arrives as structured deltas rather than prose —
        /// implementing it means also teaching the agent to prefer this over parsing text.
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
        /// Whether this backend can actually execute a tool call.
        ///
        /// Distinct from <see cref="IsAvailable"/>, and it is not a capability anyone can assume:
        /// the cloud adapter has no tool-calling surface at all (see <c>CloudLlmService</c>), so
        /// forcing a tool call there produces prose that fails validation. The agent path is
        /// therefore gated on this rather than on the provider setting, which is what keeps the
        /// default cloud configuration on its original, working code path.
        /// </summary>
        bool SupportsToolCalling { get; }

        /// <summary>
        /// Null when this backend can serve a request; otherwise a short, actionable reason why it
        /// cannot.
        ///
        /// This is deliberately separate from <see cref="SupportsToolCalling"/>. That flag answers
        /// "can tools run here", and a caller that treats it as "should I use the cloud instead"
        /// gets the wrong answer for the one configuration that matters: local selected, no model
        /// installed, fallback off. There, <c>SupportsToolCalling</c> is false for the same reason
        /// it is false on the cloud adapter — but the *right* response is to report the missing
        /// model, not to quietly send the user's message to a third party. Measured on hardware:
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
