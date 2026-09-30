using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Transcription;
using FluentAssertions;
using System.Net;
using System.Text;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services;

/// <summary>
/// Routing behaviour of <see cref="TranscriptionRouterService"/>: which backend a given
/// provider/engine setting selects, and what happens when the selected local backend fails.
///
/// The local backends are platform-gated (Windows-only / Android-only), so under this target
/// framework they throw <see cref="PlatformNotSupportedException"/>. That exception — and its
/// message — is used here as proof that the router selected a particular backend.
/// </summary>
public class TranscriptionRouterServiceTests
{
    private const string CloudText = "cloud-transcript";
    private const string ChutesKey = "chutes-key";

    private static readonly byte[] Audio = [1, 2, 3, 4];

    private static TranscriptionRouterService CreateRouter(TestSettingsService settings)
    {
        var client = new HttpClient(new StubHttpMessageHandler(CloudText));

        return new TranscriptionRouterService(
            settings,
            new ChutesWhisperService(client, settings),
            new OpenAiProxyMultimodalTranscriptionService(client, settings),
            new LocalWhisperService(settings),
            new LocalWhisperGpuService(settings),
            new AndroidWhisperCppService(settings));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Chutes")]
    [InlineData("SomethingUnknown")]
    [InlineData("   ")]
    public async Task ProviderThatIsNotLocalOrProxy_RoutesToChutes(string provider)
    {
        var settings = new TestSettingsService
        {
            TranscriptionProvider = provider,
            ChutesApiKey = ChutesKey
        };

        var result = await CreateRouter(settings).TranscribeAsync(Audio, "en");

        result.Should().Be(CloudText);
    }

    [Fact]
    public async Task LocalWhisperProvider_WithUnknownEngine_FallsBackToWhisperNet()
    {
        var settings = new TestSettingsService
        {
            TranscriptionProvider = "LocalWhisper",
            LocalWhisperEngine = "NotAnEngine"
        };

        var act = () => CreateRouter(settings).TranscribeAsync(Audio, "en");

        // The message is the router's proof of which backend it picked, so it has to stay
        // distinguishable from LocalWhisperGpuService's ("Local Whisper GPU is currently…").
        // It also has to name the build switch, because on Android that is now the fix.
        (await act.Should().ThrowAsync<PlatformNotSupportedException>())
            .Which.Message.Should()
                .Contain("Local Whisper is not available")
                .And.Contain("AndroidWhisperNetEnabled");
    }

    [Fact]
    public async Task LocalWhisperProvider_WithGpuEngine_RoutesToGpuService()
    {
        var settings = new TestSettingsService
        {
            TranscriptionProvider = "LocalWhisper",
            LocalWhisperEngine = "GpuWhisperNet"
        };

        var act = () => CreateRouter(settings).TranscribeAsync(Audio, "en");

        (await act.Should().ThrowAsync<PlatformNotSupportedException>())
            .Which.Message.Should().Contain("Local Whisper GPU is currently supported on Windows only");
    }

    [Fact]
    public async Task LocalWhisperProvider_WithAndroidEngine_RoutesToAndroidService()
    {
        var settings = new TestSettingsService
        {
            TranscriptionProvider = "LocalWhisper",
            LocalWhisperEngine = "AndroidWhisperCpp"
        };

        var act = () => CreateRouter(settings).TranscribeAsync(Audio, "en");

        (await act.Should().ThrowAsync<PlatformNotSupportedException>())
            .Which.Message.Should().Contain("Android whisper.cpp service is available on Android only");
    }

    [Fact]
    public async Task ProviderAndEngineMatch_IsCaseInsensitiveAndTrimmed()
    {
        var settings = new TestSettingsService
        {
            TranscriptionProvider = "  localwhisper  ",
            LocalWhisperEngine = "  androidwhispercpp  "
        };

        var act = () => CreateRouter(settings).TranscribeAsync(Audio, "en");

        (await act.Should().ThrowAsync<PlatformNotSupportedException>())
            .Which.Message.Should().Contain("Android whisper.cpp service is available on Android only");
    }

    [Fact]
    public async Task LocalFailure_Propagates_WhenFallbackDisabled()
    {
        var settings = new TestSettingsService
        {
            TranscriptionProvider = "LocalWhisper",
            LocalWhisperEngine = "AndroidWhisperCpp",
            LocalWhisperFallbackToChutes = false,
            ChutesApiKey = ChutesKey
        };

        var act = () => CreateRouter(settings).TranscribeAsync(Audio, "en");

        await act.Should().ThrowAsync<PlatformNotSupportedException>();
    }

    [Fact]
    public async Task LocalFailure_FallsBackToChutes_WhenEnabled()
    {
        var settings = new TestSettingsService
        {
            TranscriptionProvider = "LocalWhisper",
            LocalWhisperEngine = "AndroidWhisperCpp",
            LocalWhisperFallbackToChutes = true,
            ChutesApiKey = ChutesKey
        };

        var result = await CreateRouter(settings).TranscribeAsync(Audio, "en");

        result.Should().Be(CloudText);
    }

    [Fact]
    public async Task LocalFailure_WithFallbackEnabled_StillThrows_WhenChutesAlsoFails()
    {
        var settings = new TestSettingsService
        {
            TranscriptionProvider = "LocalWhisper",
            LocalWhisperEngine = "AndroidWhisperCpp",
            LocalWhisperFallbackToChutes = true,
            ChutesApiKey = string.Empty
        };

        var act = () => CreateRouter(settings).TranscribeAsync(Audio, "en");

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("Chutes API key is not configured");
    }

    [Fact]
    public async Task OpenAiProxyMultimodalProvider_RoutesToProxyService()
    {
        var settings = new TestSettingsService
        {
            TranscriptionProvider = "OpenAIProxyMultimodal",
            ChutesApiKey = ChutesKey,
            OpenAiProxyApiKey = string.Empty
        };

        var act = () => CreateRouter(settings).TranscribeAsync(Audio, "en");

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Contain("proxy API key is not configured");
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly string _text;

        public StubHttpMessageHandler(string text) => _text = text;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = $"{{\"text\":\"{_text}\"}}";

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class TestSettingsService : ISettingsService
    {
        public bool DebugEnabled { get; set; }
        public string AiProvider { get; set; } = string.Empty;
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
