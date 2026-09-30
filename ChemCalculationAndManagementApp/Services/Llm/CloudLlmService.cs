using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services;

namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// Adapts the existing cloud chat path (<see cref="OpenRouterService"/>) to
    /// <see cref="ILlmChatService"/>.
    ///
    /// This is a thin translation layer on purpose: <see cref="OpenRouterService"/> already works
    /// and is used by the chat UI today, so its behaviour is not changed. The adapter exists so the
    /// router can treat cloud and local identically.
    ///
    /// <b>Tool calling here is native.</b> The provider is asked for a call with a
    /// <c>tools</c>/<c>tool_choice</c> pair and answers with a structured <c>tool_calls</c> delta,
    /// which this class reassembles into a <see cref="LlmChatChunk.ToolCall"/>. That is the mirror
    /// image of the local backend, which constrains decoding with a grammar and returns text the
    /// agent has to parse. Both converge on the same validated <c>LlmToolInvocation</c>.
    /// </summary>
    public sealed class CloudLlmService : ILlmChatService
    {
        /// <summary>
        /// Schema used for a tool whose own schema will not parse.
        ///
        /// Cloned out of a document that is never disposed, so it is safe to hand to a serializer
        /// long after construction.
        /// </summary>
        private static readonly JsonElement EmptyObjectSchema =
            JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement.Clone();

        private readonly OpenRouterService _openRouterService;
        private readonly ISettingsService _settingsService;

        public CloudLlmService(OpenRouterService openRouterService, ISettingsService settingsService)
        {
            _openRouterService = openRouterService;
            _settingsService = settingsService;
        }

        public string BackendName => "Cloud";

        public bool IsAvailable => true;

        /// <summary>
        /// True: <see cref="OpenRouterService.GenerateChatStreamAsync"/> sends a <c>tools</c> array
        /// and a <c>tool_choice</c>, and this adapter reassembles the streamed <c>tool_calls</c>
        /// fragments into a structured call.
        ///
        /// Two things make this honest rather than optimistic. <c>tool_choice: "required"</c> is the
        /// provider's counterpart to the local GBNF grammar — it insists a call be made, though
        /// unlike a grammar it does not constrain the argument <i>shape</i>, so the result is still
        /// validated by <c>LlmToolCallParser</c>. And the round trip is only wired up because
        /// <c>LlmMessage.ToolCallId</c> and <c>LlmMessage.ToolCalls</c> now carry real provider ids:
        /// a <c>tool</c> message whose id does not match an entry in the preceding assistant
        /// <c>tool_calls</c> is rejected with a 400, so a fabricated id would break every phrasing
        /// round.
        ///
        /// Note the reach of this flag — <c>ChatViewModel.SendMessage</c> gates the agent on it and
        /// nothing else, so returning true routes command-like messages through the agent instead
        /// of plain streaming chat. The router answers it for the <b>agent lane</b>
        /// (<c>AgentLlmProvider</c>), which is what makes this adapter the recommended agent
        /// backend: tool calling is the capability the smallest local quantisations lose first, and
        /// a cloud model costs no device memory.
        /// </summary>
        public bool SupportsToolCalling => true;

        /// <summary>
        /// Always null: this adapter can serve a request whenever the selected provider has a key,
        /// and "no key configured" is already reported by the caller's own key check with a message
        /// that names the provider. Returning a reason here would duplicate that and, worse, would
        /// make a cloud request look like an unusable-local-model situation.
        /// </summary>
        public string? UnavailabilityReason => null;

        public async IAsyncEnumerable<LlmChatChunk> StreamAsync(
            LlmChatRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var provider = _settingsService.AiProvider?.Trim() ?? "OpenRouter";
            var apiKey = ResolveApiKey(provider);

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new LlmBackendUnavailableException(
                    $"No API key configured for provider '{provider}'. Add one in Settings, "
                    + "or switch the LLM provider to a local model.");
            }

            // The agent builds requests without a Model: it does not know about models, and the local
            // backend resolves one from settings. A cloud request has to name one, so fall back to
            // whatever the chat UI last had selected.
            var model = request.Model;
            if (string.IsNullOrWhiteSpace(model))
            {
                model = _settingsService.LastCloudModelId;
            }

            if (string.IsNullOrWhiteSpace(model))
            {
                throw new LlmBackendUnavailableException(
                    "No cloud model id supplied. Pick a model in the chat header, or switch the LLM "
                    + "provider to a local model.");
            }

            if (request.Messages.Count == 0)
            {
                throw new ArgumentException("Request contains no messages.", nameof(request));
            }

            // The whole list is sent as-is, roles intact. The old code here split the conversation at
            // the last user message and re-appended it as a fresh user turn, which cannot express a
            // tool-calling exchange: the assistant turn carrying `tool_calls` and the `tool` turn
            // answering it must keep their roles, and the agent's phrasing round has no user turn at
            // all — it ends with a system instruction.
            var messages = request.Messages.Select(ToApiMessage).ToList();
            var tools = request.Tools.Count > 0
                ? request.Tools.Select(ToWireTool).ToList()
                : null;

            var pending = new Dictionary<int, PendingToolCall>();

            await foreach (var result in _openRouterService.GenerateChatStreamAsync(
                provider: provider,
                apiKey: apiKey,
                model: model,
                messages: messages,
                tools: tools,
                // "required" is the provider's version of the local grammar: it insists a call be
                // made. Null otherwise, which leaves the provider's own default ("auto") alone.
                toolChoice: request.ForceToolCall ? "required" : null,
                // Deliberately *not* request.MaxTokens. The agent's budgets (192 for a call, 512 for
                // an answer) are tuned for a 2B model on a phone; forwarding them would silently
                // shrink every cloud answer, including plain chat — the one thing this change must
                // not do. max_tokens is an upper bound, so leaving the transport default costs
                // nothing: the model stops when it is done.
                maxTokens: null,
                // Temperature *is* forwarded. It changes what the model does rather than how long it
                // may talk, and 0.1 for tool selection is the difference between a reliable call and
                // a merely plausible-looking one.
                temperature: request.Temperature,
                cancellationToken: cancellationToken))
            {
                if (!string.IsNullOrEmpty(result.Error))
                {
                    throw new InvalidOperationException($"Cloud provider error: {result.Error}");
                }

                if (result.ToolCallDelta is { } fragment)
                {
                    Accumulate(pending, fragment);
                    continue;
                }

                if (result.IsComplete)
                {
                    yield return new LlmChatChunk
                    {
                        IsFinal = true,
                        FinishReason = result.FinishReason,
                        ToolCall = Assemble(pending)
                    };

                    yield break;
                }

                if (!string.IsNullOrEmpty(result.Content))
                {
                    yield return new LlmChatChunk { TextDelta = result.Content };
                }
            }

            // Only reachable if the transport ends without ever emitting a completion marker.
            yield return new LlmChatChunk
            {
                IsFinal = true,
                FinishReason = "stop",
                ToolCall = Assemble(pending)
            };
        }

        private string ResolveApiKey(string provider) => provider switch
        {
            "ZAI" => _settingsService.ZaiApiKey,
            "Chutes" => _settingsService.ChutesApiKey,
            "OpenAIProxy" => _settingsService.OpenAiProxyApiKey,
            _ => _settingsService.OpenRouterApiKey
        };

        /// <summary>
        /// Maps an <see cref="LlmMessage"/> to the wire shape.
        ///
        /// Roles are preserved rather than folded. The previous version mapped <c>Tool</c> to
        /// <c>user</c> because nothing produced tool messages; now that the agent runs a real
        /// tool-calling round trip, a folded role yields a request the provider rejects.
        /// </summary>
        private static ChatApiMessage ToApiMessage(LlmMessage message)
        {
            var api = new ChatApiMessage
            {
                Role = message.Role switch
                {
                    LlmRole.System => "system",
                    LlmRole.Assistant => "assistant",
                    LlmRole.Tool => "tool",
                    _ => "user"
                },
                Content = message.Content
            };

            if (message.Role == LlmRole.Tool)
            {
                // Null on the text-parsed path, where no provider id exists. An empty string would
                // be worse than null here: the provider would look for a call with id "" and 400.
                api.ToolCallId = string.IsNullOrWhiteSpace(message.ToolCallId) ? null : message.ToolCallId;
            }

            if (message.Role == LlmRole.Assistant && message.ToolCalls.Count > 0)
            {
                api.ToolCalls = message.ToolCalls.Select(call => new ChatApiToolCall
                {
                    Id = string.IsNullOrWhiteSpace(call.Id) ? null : call.Id,
                    Type = "function",
                    Function = new ChatApiToolCallFunction
                    {
                        Name = call.Name,
                        Arguments = call.ArgumentsJson
                    }
                }).ToList();
            }

            return api;
        }

        /// <summary>
        /// Maps a tool definition to the OpenAI wire shape.
        ///
        /// The schema is parsed from text into a <see cref="JsonElement"/> because the wire format
        /// wants a JSON <i>object</i> in this position; sending the string would emit
        /// <c>"parameters":"{…}"</c> and the provider rejects that. A schema that will not parse
        /// degrades to an empty object schema rather than throwing: the model then sees a tool with
        /// no declared arguments, which is wrong but recoverable, whereas failing the whole request
        /// would not be.
        /// </summary>
        private static ChatTool ToWireTool(LlmToolDefinition definition)
        {
            var schema = EmptyObjectSchema;

            if (!string.IsNullOrWhiteSpace(definition.ParametersJsonSchema))
            {
                try
                {
                    using var document = JsonDocument.Parse(definition.ParametersJsonSchema);
                    schema = document.RootElement.Clone();
                }
                catch (JsonException ex)
                {
                    Debug.WriteLine(
                        $"[CloudLlm] Tool '{definition.Name}' has an unparsable schema: {ex.Message}");
                }
            }

            return new ChatTool
            {
                Type = "function",
                Function = new ChatToolFunction
                {
                    Name = definition.Name,
                    Description = definition.Description,
                    Parameters = schema
                }
            };
        }

        /// <summary>One tool call being reassembled from its fragments.</summary>
        private sealed class PendingToolCall
        {
            public string? Id { get; set; }

            public string? Name { get; set; }

            public StringBuilder Arguments { get; } = new();
        }

        /// <summary>
        /// Folds one streamed fragment into the call it belongs to.
        ///
        /// A provider does not send a tool call as one object. It sends a run of fragments keyed by
        /// <see cref="ChatApiToolCall.Index"/>: the first carries the id and the function name, and
        /// every later one carries only more of the argument JSON. Individually they are not valid
        /// JSON and must never be parsed — only concatenated.
        /// </summary>
        private static void Accumulate(Dictionary<int, PendingToolCall> pending, ChatApiToolCall fragment)
        {
            // The index is the provider's key for "which call is this a piece of". It is absent only
            // in the degenerate single-call case, where zero is the right key.
            var index = fragment.Index ?? 0;

            if (!pending.TryGetValue(index, out var call))
            {
                call = new PendingToolCall();
                pending[index] = call;
            }

            // Only the first fragment of a call carries these; the rest repeat null.
            if (!string.IsNullOrEmpty(fragment.Id))
            {
                call.Id = fragment.Id;
            }

            if (!string.IsNullOrEmpty(fragment.Function?.Name))
            {
                call.Name = fragment.Function!.Name;
            }

            var delta = fragment.Function?.Arguments;
            if (!string.IsNullOrEmpty(delta))
            {
                call.Arguments.Append(delta);
            }
        }

        /// <summary>
        /// Joins the accumulated fragments into a single call, or null when the stream carried none.
        ///
        /// Only the lowest-index call is returned: <see cref="LlmChatChunk.ToolCall"/> is singular
        /// and the agent runs one tool per turn. With <c>tool_choice: "required"</c> a model
        /// essentially always returns exactly one, so a second is dropped rather than guessed at.
        /// </summary>
        private static LlmToolCall? Assemble(Dictionary<int, PendingToolCall> pending)
        {
            if (pending.Count == 0)
            {
                return null;
            }

            var call = pending.OrderBy(entry => entry.Key).First().Value;

            if (string.IsNullOrWhiteSpace(call.Name))
            {
                // Fragments arrived but never named a tool, so there is nothing a caller could act
                // on. Returning null lets the agent fall back to parsing text instead of reporting a
                // call it cannot describe.
                return null;
            }

            return new LlmToolCall
            {
                Id = call.Id ?? string.Empty,
                Name = call.Name!,
                ArgumentsJson = call.Arguments.Length == 0 ? "{}" : call.Arguments.ToString()
            };
        }
    }
}
