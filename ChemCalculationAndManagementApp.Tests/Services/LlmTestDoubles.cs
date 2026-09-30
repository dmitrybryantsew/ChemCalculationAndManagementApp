using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Llm;
using ChemCalculationAndManagementApp.Services.Llm.Agent;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// In-memory organizer store.
    ///
    /// Exists so the agent layer can be exercised without a database, a device, or MAUI — which is
    /// the whole reason <see cref="IPersonalOrganizerStore"/> is an interface rather than the
    /// SQLite repository being used directly.
    /// </summary>
    internal sealed class StubOrganizerStore : IPersonalOrganizerStore
    {
        private readonly List<OrganizerItem> _items = new();

        /// <summary>Every write the tools attempted, in order. Used to assert that nothing ran.</summary>
        public List<(string StableId, int Page, int? Total)> ProgressWrites { get; } = new();

        public StubOrganizerStore(params OrganizerItem[] items) => _items.AddRange(items);

        /// <summary>
        /// A book as the app actually stores one.
        ///
        /// The kind defaults to <c>Media</c>, not <c>Book</c>: <c>PersonalOrganizerKinds</c> has no
        /// Book member and <c>PersonalOrganizerClassifier</c> never emits one, so a real book row is
        /// filed as Media or Learning. This double said <c>"Book"</c> for as long as the tool has
        /// existed, and that one word hid a real defect — `search_organizer`'s <c>kind</c> enum offers
        /// <c>book</c>, and a double whose record happened to carry exactly that kind made the filter
        /// work in tests while it could never match on a device (measured 2026-09-29). A double that
        /// cannot represent what production stores is not a test, it is a reassurance.
        /// </summary>
        public static StubOrganizerStore WithBook(
            string title,
            int? currentPage = null,
            int? totalPages = null,
            string stableId = "book-1",
            string kind = "Media") =>
            new(new OrganizerItem(stableId, title, kind, "Study", "Active", string.Empty)
            {
                CurrentPage = currentPage,
                TotalPages = totalPages
            });

        public Task<IReadOnlyList<OrganizerItem>> SearchAsync(
            string query,
            IReadOnlyList<string>? kinds,
            int limit,
            CancellationToken cancellationToken = default)
        {
            IEnumerable<OrganizerItem> matches = _items;

            if (kinds is { Count: > 0 })
            {
                matches = matches.Where(i =>
                    kinds.Any(k => i.Kind.Equals(k, StringComparison.OrdinalIgnoreCase)));
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                matches = matches.Where(i =>
                    i.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || i.Description.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            return Task.FromResult<IReadOnlyList<OrganizerItem>>(matches.Take(limit).ToList());
        }

        public Task<OrganizerItem?> FindByIdAsync(string stableId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.FirstOrDefault(i =>
                i.StableId.Equals(stableId, StringComparison.OrdinalIgnoreCase)));

        public Task<OrganizerItem> SetProgressAsync(
            string stableId,
            int currentPage,
            int? totalPages,
            CancellationToken cancellationToken = default)
        {
            ProgressWrites.Add((stableId, currentPage, totalPages));

            var index = _items.FindIndex(i =>
                i.StableId.Equals(stableId, StringComparison.OrdinalIgnoreCase));

            if (index < 0)
            {
                throw new InvalidOperationException($"No item '{stableId}'.");
            }

            var updated = _items[index] with
            {
                CurrentPage = currentPage,
                TotalPages = totalPages ?? _items[index].TotalPages
            };

            _items[index] = updated;
            return Task.FromResult(updated);
        }
    }

    /// <summary>
    /// A chat backend that replays canned responses and records what it was asked.
    ///
    /// The recorded requests are the point: the agent's whole design claim is that it touches the
    /// model as few times as possible and sends no tool schema when no tool is needed. That claim
    /// is only testable if the requests are observable.
    /// </summary>
    internal sealed class StubChatService : ILlmChatService
    {
        private readonly Queue<StubReply> _replies = new();

        public StubChatService(params string[] responses)
        {
            foreach (var response in responses)
            {
                _replies.Enqueue(StubReply.FromText(response));
            }
        }

        public List<LlmChatRequest> Requests { get; } = new();

        public string BackendName => "Stub";

        public bool IsAvailable => true;

        /// <summary>
        /// Defaults to true so the agent tests exercise the tool path. Set false to model a backend
        /// with no tool-calling surface.
        /// </summary>
        public bool SupportsToolCalling { get; set; } = true;

        /// <summary>
        /// Null by default — the stub is always available, which is what most tests want.
        ///
        /// Settable so a test can model the case the property exists for: a backend that was
        /// selected but cannot run. That is the state that must not silently fall through to a
        /// different provider, and it is indistinguishable from an ordinary cloud adapter if the
        /// only observable is <see cref="SupportsToolCalling"/>.
        /// </summary>
        public string? UnavailabilityReason { get; set; }

        /// <summary>
        /// Queues a prose reply. Needed because replies are consumed in order and a mixed sequence —
        /// a structured call for the selection turn, prose for the phrasing turn — cannot be built
        /// from the constructor alone.
        /// </summary>
        public StubChatService ThenText(string text)
        {
            _replies.Enqueue(StubReply.FromText(text));
            return this;
        }

        /// <summary>
        /// Queues a prose reply that arrives in several deltas, the way a real stream does.
        ///
        /// Distinct from <see cref="ThenText"/> on purpose: a streaming test that only ever sees one
        /// delta cannot tell "streamed" from "buffered and delivered once".
        /// </summary>
        public StubChatService ThenTextChunks(params string[] chunks)
        {
            _replies.Enqueue(StubReply.FromTextChunks(chunks));
            return this;
        }

        /// <summary>
        /// Queues a reply that arrives as a structured call rather than as text — what the cloud
        /// adapter produces, and the opposite of what the local grammar produces.
        ///
        /// The id defaults to something provider-shaped on purpose: it is the value that has to
        /// survive into the phrasing round, so a test that leaves it defaulted still proves the
        /// pairing rather than accidentally passing on a null.
        /// </summary>
        public StubChatService ThenToolCall(
            string name,
            string argumentsJson,
            string id = "call_stub_1")
        {
            _replies.Enqueue(StubReply.FromCall(new LlmToolCall
            {
                Id = id,
                Name = name,
                ArgumentsJson = argumentsJson
            }));

            return this;
        }

        /// <summary>
        /// Queues a reply that fails instead of answering.
        ///
        /// Models a provider rejecting the request itself — a 400 for an unsupported <c>tools</c> or
        /// <c>tool_choice</c> — which is the failure the agent has to degrade past rather than
        /// surface, and the one it must *not* degrade past when it is fatal.
        /// </summary>
        public StubChatService ThenThrow(Exception failure)
        {
            _replies.Enqueue(StubReply.FromFailure(failure));
            return this;
        }

        public async IAsyncEnumerable<LlmChatChunk> StreamAsync(
            LlmChatRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Requests.Add(request);

            var reply = _replies.Count > 0
                ? _replies.Dequeue()
                : StubReply.FromText("stub answer");

            await Task.Yield();

            if (reply.Failure is not null)
            {
                throw reply.Failure;
            }

            if (reply.ToolCall is not null)
            {
                yield return new LlmChatChunk { ToolCall = reply.ToolCall };
            }
            else
            {
                foreach (var delta in reply.TextDeltas ?? Array.Empty<string>())
                {
                    yield return new LlmChatChunk { TextDelta = delta };
                }
            }

            yield return new LlmChatChunk { IsFinal = true, FinishReason = "stop" };
        }

        /// <summary>
        /// One canned response: prose, a structured call, or a failure — never more than one. Prose is
        /// held as a list of deltas so a streaming test can observe more than one.
        /// </summary>
        private readonly record struct StubReply(
            IReadOnlyList<string>? TextDeltas,
            LlmToolCall? ToolCall,
            Exception? Failure)
        {
            public static StubReply FromText(string text) => new(new[] { text }, null, null);

            public static StubReply FromTextChunks(string[] chunks) => new(chunks, null, null);

            public static StubReply FromCall(LlmToolCall call) => new(null, call, null);

            public static StubReply FromFailure(Exception failure) => new(null, null, failure);
        }
    }

    /// <summary>
    /// An <see cref="IProgress{T}"/> that records on the calling thread.
    ///
    /// Deliberately not <see cref="Progress{T}"/>, which posts to whatever
    /// <see cref="SynchronizationContext"/> was captured — in a test that is the thread pool, so the
    /// recording races the assertions and the <i>order</i> of the reports is lost. Order is exactly
    /// what the status-line test asserts, so it has to be recorded synchronously.
    /// </summary>
    internal sealed class SynchronousProgress<T> : IProgress<T>
    {
        private readonly Action<T> _record;

        public SynchronousProgress(Action<T> record) => _record = record;

        public void Report(T value) => _record(value);
    }

    /// <summary>
    /// A tool with no behaviour, for tests about the <i>agent</i> rather than about a tool.
    ///
    /// These tests need a result that is not self-contained, because that is the only way to reach
    /// the phrasing round — the stage-order test, the tool-message-shape tests and the provider-id
    /// pairing tests all live there. They used to get one from <c>search_organizer</c>'s no-match
    /// branch, which coupled an agent-level assertion to a production tool's wording: when that
    /// branch became self-contained (it always should have been — its text is already the answer and
    /// rephrasing it cost 67 s for a worse result), seven tests failed for a reason that had nothing
    /// to do with the agent.
    ///
    /// An explicit stub states the dependency instead of inheriting it, and lets a test name the
    /// exact text it expects rather than depending on a sentence some tool happens to produce.
    /// </summary>
    internal sealed class StubTool : ILlmTool
    {
        public const string ToolName = "stub_tool";

        /// <summary>What the tool returns. Fixed at construction so an assertion can name it exactly.</summary>
        public const string DefaultContent = "stub tool result";

        private readonly string _content;
        private readonly bool _selfContained;

        public StubTool(string content = DefaultContent, bool selfContained = false)
        {
            _content = content;
            _selfContained = selfContained;
        }

        /// <summary>How many times the agent actually ran this tool.</summary>
        public int InvocationCount { get; private set; }

        public string Name => ToolName;

        public string Description => "A tool that exists only for tests.";

        public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "Anything" }
          },
          "required": ["query"]
        }
        """;

        public bool RequiresConfirmation => false;

        public Task<LlmToolResult> InvokeAsync(
            LlmToolInvocation invocation,
            CancellationToken cancellationToken = default)
        {
            InvocationCount++;
            return Task.FromResult(LlmToolResult.Ok(_content, selfContained: _selfContained));
        }
    }

    /// <summary>Settings double for the router tests. Only the LLM members are meaningful.</summary>
    internal sealed class LlmTestSettings : ISettingsService
    {
        public string LlmProvider { get; set; } = "Cloud";

        /// <summary>
        /// The agent lane's provider. Defaults to "SameAsChat" — the same default the real
        /// <c>SettingsService</c> uses, so a test that does not set it exercises the routing a
        /// configuration that never touched the setting would get.
        /// </summary>
        public string AgentLlmProvider { get; set; } = LlmRouterService.ProviderSameAsChat;

        public string LocalLlmModelId { get; set; } = string.Empty;
        public bool LocalLlmDownloadOverWifiOnly { get; set; } = true;
        public bool LocalLlmFallbackToCloud { get; set; } = true;

        /// <summary>
        /// The cloud model the chat UI last had selected. The agent does not supply a model, so the
        /// cloud adapter reads it from here — an empty value is the "no model chosen" case the
        /// adapter has to report rather than send.
        /// </summary>
        public string LastCloudModelId { get; set; } = string.Empty;

        public bool DebugEnabled { get; set; }
        public string AiProvider { get; set; } = "OpenRouter";
        public string OpenRouterApiKey { get; set; } = string.Empty;
        public string OpenAiProxyApiKey { get; set; } = string.Empty;
        public string OpenAiProxyBaseUrl { get; set; } = string.Empty;
        public string ZaiApiKey { get; set; } = string.Empty;
        public bool ZaiSubscriptionMode { get; set; }
        public string ChutesApiKey { get; set; } = string.Empty;
        public int PhotoQuality { get; set; }
        public int MaxResolution { get; set; }
        public bool CompactModelNames { get; set; }
        public bool HideModelsOlderThanMaxAge { get; set; }
        public int ModelMaxAgeDays { get; set; }
        public bool ShowG4fProxyModels { get; set; }
        public string HiddenModelIds { get; set; } = string.Empty;
        public string TranscriptionProvider { get; set; } = string.Empty;
        public string TranscriptionMultimodalModel { get; set; } = string.Empty;
        public string LocalWhisperEngine { get; set; } = string.Empty;
        public string TranscriptionLanguage { get; set; } = "en";
        public string LocalWhisperModelPath { get; set; } = string.Empty;
        public string LocalWhisperGpuAdapter { get; set; } = string.Empty;
        public bool LocalWhisperFallbackToChutes { get; set; }
        public ChemCalculationAndManagementApp.Models.TextMode TranscriptionTextMode { get; set; }
        public string TtsBackend { get; set; } = "Platform";
        public bool TtsAutoSpeak { get; set; }
        public string TtsModelDirectory { get; set; } = string.Empty;
        public double TtsSpeed { get; set; } = 1.0;
        public int TtsSpeakerId { get; set; }
        public string DefaultChatExportFormat { get; set; } = "json";
        public bool ShowConversationTokenTotal { get; set; }
        public string ChatColorScheme { get; set; } = "classic";
        public Task<string> GetGitHubTokenAsync() => Task.FromResult(string.Empty);
        public Task SetGitHubTokenAsync(string value) => Task.CompletedTask;
        public Task<string> GetHuggingFaceTokenAsync() => Task.FromResult(string.Empty);
        public Task SetHuggingFaceTokenAsync(string value) => Task.CompletedTask;
    }
}
