using System.Net;
using System.Text;
using System.Text.Json;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Transcription;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    public class OpenAiProxyProviderTests
    {
        [Theory]
        [InlineData("http://obsidianvault.duckdns.org:3000", "http://obsidianvault.duckdns.org:3000/v1/models")]
        [InlineData("http://obsidianvault.duckdns.org:3000/", "http://obsidianvault.duckdns.org:3000/v1/models")]
        [InlineData("http://obsidianvault.duckdns.org:3000/v1", "http://obsidianvault.duckdns.org:3000/v1/models")]
        [InlineData("http://obsidianvault.duckdns.org:3000/v1/chat/completions", "http://obsidianvault.duckdns.org:3000/v1/models")]
        [InlineData("", "http://obsidianvault.duckdns.org:3000/v1/models")]
        public void BuildUrl_NormalizesProxyBaseUrl(string baseUrl, string expected)
        {
            var actual = OpenAiProxyEndpoint.BuildUrl(baseUrl, "models");

            Assert.Equal(expected, actual);
        }

        [Fact]
        public async Task GenerateTextAsync_OpenAiProxy_UsesHostedProxyChatEndpointAndModelId()
        {
            var handler = new CapturingHandler();
            var httpClient = new HttpClient(handler);
            var settings = new TestSettingsService
            {
                OpenAiProxyBaseUrl = "http://obsidianvault.duckdns.org:3000",
                OpenAiProxyApiKey = "proxy-key"
            };
            var service = new OpenRouterService(httpClient, settings);

            var result = await service.GenerateTextAsync("OpenAIProxy", "proxy-key", "nim:nvidia/test-model", "hello");

            Assert.Equal("ok", result);
            Assert.Equal("http://obsidianvault.duckdns.org:3000/v1/chat/completions", handler.RequestUri?.ToString());
            Assert.Equal("Bearer proxy-key", handler.AuthorizationHeader);

            using var payload = JsonDocument.Parse(handler.RequestBody);
            Assert.Equal("nim:nvidia/test-model", payload.RootElement.GetProperty("model").GetString());
            Assert.Equal("hello", payload.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
        }

        [Fact]
        public void AiModelFilter_HidesModelsOlderThanConfiguredAge()
        {
            var settings = new TestSettingsService
            {
                HideModelsOlderThanMaxAge = true,
                ModelMaxAgeDays = 365,
                ShowG4fProxyModels = true
            };
            var now = new DateTime(2026, 6, 18, 0, 0, 0, DateTimeKind.Utc);
            var models = new[]
            {
                new AiModel { Id = "new-model", Created = new DateTimeOffset(now.AddDays(-100)).ToUnixTimeSeconds() },
                new AiModel { Id = "old-model", Created = new DateTimeOffset(now.AddDays(-500)).ToUnixTimeSeconds() },
                new AiModel { Id = "unknown-date-model", Created = 0 }
            };

            var filtered = AiModelFilter.Apply(models, settings, now);

            Assert.Contains(filtered, model => model.Id == "new-model");
            Assert.Contains(filtered, model => model.Id == "unknown-date-model");
            Assert.DoesNotContain(filtered, model => model.Id == "old-model");
        }

        [Fact]
        public void AiModelFilter_TreatsNonsensicalCreatedDatesAsUnknown()
        {
            var settings = new TestSettingsService
            {
                HideModelsOlderThanMaxAge = true,
                ModelMaxAgeDays = 365,
                ShowG4fProxyModels = true
            };
            var now = new DateTime(2026, 6, 18, 0, 0, 0, DateTimeKind.Utc);
            var models = new[]
            {
                new AiModel { Id = "nim:nvidia/test-model", Created = 735790403 },
                new AiModel { Id = "future-bad-date", Created = new DateTimeOffset(now.AddYears(2)).ToUnixTimeSeconds() },
                new AiModel { Id = "actually-old-model", Created = new DateTimeOffset(now.AddDays(-500)).ToUnixTimeSeconds() }
            };

            var filtered = AiModelFilter.Apply(models, settings, now);

            Assert.Contains(filtered, model => model.Id == "nim:nvidia/test-model");
            Assert.Contains(filtered, model => model.Id == "future-bad-date");
            Assert.DoesNotContain(filtered, model => model.Id == "actually-old-model");
        }

        [Fact]
        public void AiModelFilter_HidesG4fModelsUnlessEnabled()
        {
            var settings = new TestSettingsService
            {
                HideModelsOlderThanMaxAge = false,
                ShowG4fProxyModels = false
            };
            var models = new[]
            {
                new AiModel { Id = "g4f:gpt-4o-mini" },
                new AiModel { Id = "nim:nvidia/test-model" }
            };

            var filtered = AiModelFilter.Apply(models, settings, DateTime.UtcNow);

            Assert.DoesNotContain(filtered, model => model.Id == "g4f:gpt-4o-mini");
            Assert.Contains(filtered, model => model.Id == "nim:nvidia/test-model");
        }

        [Fact]
        public void AiModelFilter_HiddenModelIdsSupportExactAndWildcardMatches()
        {
            var settings = new TestSettingsService
            {
                HideModelsOlderThanMaxAge = false,
                ShowG4fProxyModels = true,
                HiddenModelIds = "exact-model\n*deprecated*\nold-prefix*"
            };
            var models = new[]
            {
                new AiModel { Id = "exact-model" },
                new AiModel { Id = "nim:nvidia/deprecated-model" },
                new AiModel { Id = "old-prefix-model" },
                new AiModel { Id = "visible-model" }
            };

            var filtered = AiModelFilter.Apply(models, settings, DateTime.UtcNow);

            Assert.Single(filtered);
            Assert.Equal("visible-model", filtered[0].Id);
        }

        [Fact]
        public async Task ProxyMultimodalTranscription_SendsWavAudioToConfiguredModel()
        {
            var handler = new CapturingHandler();
            var httpClient = new HttpClient(handler);
            var settings = new TestSettingsService
            {
                OpenAiProxyBaseUrl = "http://obsidianvault.duckdns.org:3000",
                OpenAiProxyApiKey = "proxy-key",
                TranscriptionMultimodalModel = "nim:nvidia/nemotron-3-nano-omni-30b-a3b-reasoning"
            };
            var service = new OpenAiProxyMultimodalTranscriptionService(httpClient, settings);

            var result = await service.TranscribeAsync([1, 2, 3, 4], "en");

            Assert.Equal("hello audio", result);
            Assert.Equal("http://obsidianvault.duckdns.org:3000/v1/chat/completions", handler.RequestUri?.ToString());
            Assert.Equal("Bearer proxy-key", handler.AuthorizationHeader);

            using var payload = JsonDocument.Parse(handler.RequestBody);
            Assert.Equal("nim:nvidia/nemotron-3-nano-omni-30b-a3b-reasoning", payload.RootElement.GetProperty("model").GetString());
            var content = payload.RootElement.GetProperty("messages")[0].GetProperty("content");
            Assert.Equal("text", content[0].GetProperty("type").GetString());
            Assert.Equal("input_audio", content[1].GetProperty("type").GetString());
            Assert.Equal("wav", content[1].GetProperty("input_audio").GetProperty("format").GetString());
            Assert.Equal(Convert.ToBase64String([1, 2, 3, 4]), content[1].GetProperty("input_audio").GetProperty("data").GetString());
        }

        [Fact]
        public void AiModelCapabilities_DetectsMultimodalCandidatesFromMetadataAndNames()
        {
            var audioByMetadata = new AiModel
            {
                Id = "nim:audio-model",
                Modalities = new AiModelModalities
                {
                    Input = ["text", "audio"],
                    Output = ["text"]
                }
            };
            var audioByNameFallback = new AiModel
            {
                Id = "nim:nvidia/nemotron-3-nano-omni-30b-a3b-reasoning"
            };
            var visionByMetadata = new AiModel
            {
                Id = "chutes:qwen-vision",
                Modalities = new AiModelModalities
                {
                    Input = ["text", "image"],
                    Output = ["text"]
                }
            };
            var visionByNameFallback = new AiModel
            {
                Id = "chutes:Qwen/Qwen2-VL-72B-Instruct"
            };
            var textOnly = new AiModel
            {
                Id = "openrouter:google/gemma-3-27b-it:free",
                Modalities = new AiModelModalities
                {
                    Input = ["text"],
                    Output = ["text"]
                }
            };

            Assert.True(AiModelCapabilities.IsMultimodalInputCandidate(audioByMetadata));
            Assert.True(AiModelCapabilities.IsMultimodalInputCandidate(audioByNameFallback));
            Assert.True(AiModelCapabilities.IsMultimodalInputCandidate(visionByMetadata));
            Assert.True(AiModelCapabilities.IsMultimodalInputCandidate(visionByNameFallback));
            Assert.False(AiModelCapabilities.IsMultimodalInputCandidate(textOnly));
        }

        private sealed class CapturingHandler : HttpMessageHandler
        {
            public Uri? RequestUri { get; private set; }
            public string AuthorizationHeader { get; private set; } = string.Empty;
            public string RequestBody { get; private set; } = string.Empty;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                RequestUri = request.RequestUri;
                AuthorizationHeader = request.Headers.Authorization?.ToString() ?? string.Empty;
                RequestBody = request.Content == null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync(cancellationToken);

                var responseText = RequestBody.Contains("input_audio", StringComparison.Ordinal)
                    ? "hello audio"
                    : "ok";

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        $"{{\"id\":\"chatcmpl-test\",\"choices\":[{{\"message\":{{\"role\":\"assistant\",\"content\":\"{responseText}\"}}}}]}}",
                        Encoding.UTF8,
                        "application/json")
                };
            }
        }

        private sealed class TestSettingsService : ISettingsService
        {
            public bool DebugEnabled { get; set; }
            public string AiProvider { get; set; } = "OpenAIProxy";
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
            public int ModelMaxAgeDays { get; set; } = 365;
            public bool ShowG4fProxyModels { get; set; }
            public string HiddenModelIds { get; set; } = string.Empty;
            public string TranscriptionProvider { get; set; } = string.Empty;
            public string TranscriptionMultimodalModel { get; set; } = string.Empty;
            public string LocalWhisperEngine { get; set; } = string.Empty;
            public string TranscriptionLanguage { get; set; } = "en";
            public string LocalWhisperModelPath { get; set; } = string.Empty;
            public string LocalWhisperGpuAdapter { get; set; } = string.Empty;
            public bool LocalWhisperFallbackToChutes { get; set; }
            public TextMode TranscriptionTextMode { get; set; }
            public string TtsBackend { get; set; } = "Platform";
            public bool TtsAutoSpeak { get; set; }
            public string TtsModelDirectory { get; set; } = string.Empty;
            public double TtsSpeed { get; set; } = 1.0;
            public int TtsSpeakerId { get; set; }
            public string DefaultChatExportFormat { get; set; } = "json";
            public bool ShowConversationTokenTotal { get; set; }
            public string ChatColorScheme { get; set; } = "classic";
            public string LlmProvider { get; set; } = "Cloud";
            public string AgentLlmProvider { get; set; } = "SameAsChat";
            public string LocalLlmModelId { get; set; } = string.Empty;
            public bool LocalLlmDownloadOverWifiOnly { get; set; } = true;
            public bool LocalLlmFallbackToCloud { get; set; } = true;
            public string LastCloudModelId { get; set; } = string.Empty;
            public Task<string> GetGitHubTokenAsync() => Task.FromResult(string.Empty);
            public Task SetGitHubTokenAsync(string value) => Task.CompletedTask;
            public Task<string> GetHuggingFaceTokenAsync() => Task.FromResult(string.Empty);
            public Task SetHuggingFaceTokenAsync(string value) => Task.CompletedTask;
        }
    }
}
