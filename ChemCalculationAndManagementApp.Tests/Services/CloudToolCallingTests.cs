using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Llm;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// The cloud tool-calling path, end to end through the real transport.
    ///
    /// Two different kinds of claim are pinned here, and they fail in different ways. The wire claims
    /// — tools are offered, <c>tool_choice</c> is "required", and a request built without tools is
    /// unchanged on the wire — protect the <i>existing</i> chat path from this change. The reassembly
    /// claims protect the new one: a provider streams a tool call as fragments, and a single fragment
    /// is not valid JSON, so joining them at the wrong boundary produces a call that fails validation
    /// much later, in a place that gives no hint where the bug is.
    /// </summary>
    public class CloudToolCallingTests
    {
        [Fact]
        public async Task StreamAsync_ReassemblesAFragmentedToolCall()
        {
            var handler = new SseHandler(
                ToolCallFragmentLine(0, "call_abc", "search_organizer", string.Empty),
                ToolCallFragmentLine(0, null, null, "{\"query\":"),
                ToolCallFragmentLine(0, null, null, "\"Dune\"}"),
                FinishLine("tool_calls"),
                "data: [DONE]");

            var service = CreateService(handler, out _);

            var chunks = await DrainAsync(service, new LlmChatRequest
            {
                Messages = new[] { LlmMessage.User("what page am I on in Dune?") },
                Tools = new[] { SearchTool() },
                ForceToolCall = true
            });

            var call = chunks.Single(c => c.ToolCall is not null).ToolCall!;

            call.Id.Should().Be("call_abc");
            call.Name.Should().Be("search_organizer");

            // Individually these fragments are `{"query":` and `"Dune"}` — neither parses. This
            // passes only if they were joined in order with nothing dropped at the seam.
            call.ArgumentsJson.Should().Be("{\"query\":\"Dune\"}");
        }

        [Fact]
        public async Task StreamAsync_TextOnlyResponse_CarriesNoToolCall()
        {
            var handler = new SseHandler(
                ContentLine("A mole is an amount of substance."),
                FinishLine("stop"),
                "data: [DONE]");

            var service = CreateService(handler, out _);

            var chunks = await DrainAsync(service, new LlmChatRequest
            {
                Messages = new[] { LlmMessage.User("what is a mole?") }
            });

            var final = chunks.Single(c => c.IsFinal);
            final.ToolCall.Should().BeNull("no tool was offered and none was requested");
            final.FinishReason.Should().Be("stop");

            string.Concat(chunks.Select(c => c.TextDelta))
                .Should().Be("A mole is an amount of substance.");
        }

        [Fact]
        public async Task StreamAsync_OffersToolsAndRequiresACall()
        {
            var handler = new SseHandler(FinishLine("stop"), "data: [DONE]");
            var service = CreateService(handler, out _);

            await DrainAsync(service, new LlmChatRequest
            {
                Messages = new[] { LlmMessage.User("set Dune to page 120") },
                Tools = new[] { SearchTool() },
                ForceToolCall = true
            });

            using var payload = JsonDocument.Parse(handler.RequestBody);
            var tools = payload.RootElement.GetProperty("tools");

            tools.GetArrayLength().Should().Be(1);
            tools[0].GetProperty("type").GetString().Should().Be("function");

            var function = tools[0].GetProperty("function");
            function.GetProperty("name").GetString().Should().Be("search_organizer");

            // Must be an object, not a string. The schema is carried as text internally, so a naive
            // mapping emits "parameters":"{…}" — which the provider rejects, and which looks correct
            // in any log that does not inspect the type.
            function.GetProperty("parameters").ValueKind.Should().Be(JsonValueKind.Object);

            // "required" is the provider's counterpart to the local GBNF grammar.
            payload.RootElement.GetProperty("tool_choice").GetString().Should().Be("required");
        }

        [Fact]
        public async Task StreamAsync_WithoutTools_OmitsTheToolKeysEntirely()
        {
            var handler = new SseHandler(FinishLine("stop"), "data: [DONE]");
            var service = CreateService(handler, out _);

            await DrainAsync(service, new LlmChatRequest
            {
                Messages = new[] { LlmMessage.User("hello") }
            });

            using var payload = JsonDocument.Parse(handler.RequestBody);

            // The additive claim. A request built without tools has to be indistinguishable on the
            // wire from one built before tools existed, or the plain chat path was changed by
            // accident — and that path is the default configuration for every existing user.
            payload.RootElement.TryGetProperty("tools", out _).Should().BeFalse();
            payload.RootElement.TryGetProperty("tool_choice", out _).Should().BeFalse();
        }

        [Fact]
        public async Task StreamAsync_ForwardsTemperatureButNotTheAgentsTokenBudget()
        {
            var handler = new SseHandler(FinishLine("stop"), "data: [DONE]");
            var service = CreateService(handler, out _);

            await DrainAsync(service, new LlmChatRequest
            {
                Messages = new[] { LlmMessage.User("hello") },
                MaxTokens = 192,
                Temperature = 0.1f
            });

            using var payload = JsonDocument.Parse(handler.RequestBody);

            // Temperature is honoured: it changes what the model does, and 0.1 for tool selection is
            // the difference between a reliable call and a plausible-looking one.
            payload.RootElement.GetProperty("temperature").GetSingle()
                .Should().BeApproximately(0.1f, 0.0001f);

            // max_tokens deliberately is not. The agent's budgets are tuned for a 2B model on a
            // phone; forwarding 192 here would silently truncate cloud answers, including plain chat,
            // which is the one thing this change must not do.
            payload.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(2000);
        }

        [Fact]
        public async Task StreamAsync_KeepsToolRolesAndPairsTheCallId()
        {
            var handler = new SseHandler(FinishLine("stop"), "data: [DONE]");
            var service = CreateService(handler, out _);

            await DrainAsync(service, new LlmChatRequest
            {
                Messages = new[]
                {
                    LlmMessage.User("what page am I on in Dune?"),
                    LlmMessage.AssistantToolCall(new LlmToolCall
                    {
                        Id = "call_abc",
                        Name = "search_organizer",
                        ArgumentsJson = "{\"query\":\"Dune\"}"
                    }),
                    LlmMessage.Tool("call_abc", "Dune, page 120 of 412."),
                    LlmMessage.System("Answer briefly.")
                }
            });

            using var payload = JsonDocument.Parse(handler.RequestBody);
            var messages = payload.RootElement.GetProperty("messages");

            messages[1].GetProperty("role").GetString().Should().Be("assistant");
            messages[1].GetProperty("tool_calls")[0].GetProperty("id").GetString().Should().Be("call_abc");

            // The pairing that makes the request legal at all: a `tool` message is accepted only when
            // a preceding assistant message carries this id.
            messages[2].GetProperty("role").GetString().Should().Be("tool");
            messages[2].GetProperty("tool_call_id").GetString().Should().Be("call_abc");

            // Roles are preserved rather than folded. The previous adapter mapped Tool to "user",
            // which was invisible only because nothing produced tool messages.
            messages[3].GetProperty("role").GetString().Should().Be("system");
        }

        [Fact]
        public async Task StreamAsync_TakesTheModelFromSettingsWhenTheRequestHasNone()
        {
            var handler = new SseHandler(FinishLine("stop"), "data: [DONE]");
            var service = CreateService(handler, out _, model: "anthropic/claude-3.5-sonnet");

            // The agent never sets Model — it does not know about models, and the local backend
            // resolves one from settings. The cloud adapter has to do the same or throw.
            await DrainAsync(service, new LlmChatRequest
            {
                Messages = new[] { LlmMessage.User("hello") }
            });

            using var payload = JsonDocument.Parse(handler.RequestBody);
            payload.RootElement.GetProperty("model").GetString()
                .Should().Be("anthropic/claude-3.5-sonnet");
        }

        [Fact]
        public async Task StreamAsync_WithNoModelAnywhere_ReportsItInsteadOfSendingAnEmptyModel()
        {
            var handler = new SseHandler(FinishLine("stop"), "data: [DONE]");
            var service = CreateService(handler, out _, model: string.Empty);

            var act = async () => await DrainAsync(service, new LlmChatRequest
            {
                Messages = new[] { LlmMessage.User("hello") }
            });

            // Actionable, not a silent failure: the fix is to pick a model, and the message says so.
            await act.Should().ThrowAsync<LlmBackendUnavailableException>()
                .WithMessage("*model*");
        }

        [Fact]
        public void SupportsToolCalling_IsAdvertised()
        {
            var service = CreateService(new SseHandler(), out _);

            // The agent gates the entire tool path on this single property, so it is the switch that
            // decides whether cloud messages are answered by the agent or by plain streaming chat.
            service.SupportsToolCalling.Should().BeTrue();
        }

        private static CloudLlmService CreateService(
            SseHandler handler,
            out LlmTestSettings settings,
            string model = "openai/gpt-4o-mini")
        {
            settings = new LlmTestSettings
            {
                AiProvider = "OpenRouter",
                OpenRouterApiKey = "test-key",
                LastCloudModelId = model
            };

            return new CloudLlmService(
                new OpenRouterService(new HttpClient(handler), settings),
                settings);
        }

        private static LlmToolDefinition SearchTool() => new()
        {
            Name = "search_organizer",
            Description = "Search the personal organizer.",
            ParametersJsonSchema =
                "{\"type\":\"object\",\"properties\":{\"query\":{\"type\":\"string\"}},\"required\":[\"query\"]}"
        };

        private static async Task<List<LlmChatChunk>> DrainAsync(
            ILlmChatService service,
            LlmChatRequest request)
        {
            var chunks = new List<LlmChatChunk>();

            await foreach (var chunk in service.StreamAsync(request))
            {
                chunks.Add(chunk);
            }

            return chunks;
        }

        /// <summary>
        /// One SSE line carrying a tool-call fragment, in the shape a provider actually streams it:
        /// the first fragment carries the id and the name, later ones carry only more of the argument
        /// JSON.
        /// </summary>
        private static string ToolCallFragmentLine(
            int index,
            string? id,
            string? name,
            string argumentsJson)
        {
            var chunk = new
            {
                choices = new[]
                {
                    new
                    {
                        index = 0,
                        delta = new
                        {
                            tool_calls = new[]
                            {
                                new
                                {
                                    index,
                                    id,
                                    type = id is null ? null : "function",
                                    function = new { name, arguments = argumentsJson }
                                }
                            }
                        }
                    }
                }
            };

            return "data: " + JsonSerializer.Serialize(chunk);
        }

        private static string ContentLine(string content) =>
            "data: " + JsonSerializer.Serialize(new
            {
                choices = new[] { new { index = 0, delta = new { content } } }
            });

        private static string FinishLine(string reason) =>
            "data: " + JsonSerializer.Serialize(new
            {
                choices = new[] { new { index = 0, delta = new { }, finish_reason = reason } }
            });

        /// <summary>
        /// Serves a canned SSE body and records what was sent. One array entry per line, so a test
        /// body reads like the wire it is pretending to be.
        /// </summary>
        private sealed class SseHandler : HttpMessageHandler
        {
            private readonly string[] _lines;

            public SseHandler(params string[] lines) => _lines = lines;

            public string RequestBody { get; private set; } = string.Empty;

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                RequestBody = request.Content is null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        string.Join("\n", _lines) + "\n",
                        Encoding.UTF8,
                        "text/event-stream")
                };
            }
        }
    }
}
