using ChemCalculationAndManagementApp.Services;

namespace ChemCalculationAndManagementApp.Services.Transcription
{
    /// <summary>
    /// Routes transcription requests to the configured provider.
    /// </summary>
    public class TranscriptionRouterService : ITranscriptionService
    {
        private readonly ISettingsService _settingsService;
        private readonly ChutesWhisperService _chutesWhisperService;
        private readonly OpenAiProxyMultimodalTranscriptionService _openAiProxyMultimodalTranscriptionService;
        private readonly LocalWhisperService _localWhisperService;
        private readonly LocalWhisperGpuService _localWhisperGpuService;
        private readonly AndroidWhisperCppService _androidWhisperCppService;

        public TranscriptionRouterService(
            ISettingsService settingsService,
            ChutesWhisperService chutesWhisperService,
            OpenAiProxyMultimodalTranscriptionService openAiProxyMultimodalTranscriptionService,
            LocalWhisperService localWhisperService,
            LocalWhisperGpuService localWhisperGpuService,
            AndroidWhisperCppService androidWhisperCppService)
        {
            _settingsService = settingsService;
            _chutesWhisperService = chutesWhisperService;
            _openAiProxyMultimodalTranscriptionService = openAiProxyMultimodalTranscriptionService;
            _localWhisperService = localWhisperService;
            _localWhisperGpuService = localWhisperGpuService;
            _androidWhisperCppService = androidWhisperCppService;
        }

        public async Task<string> TranscribeAsync(byte[] audioData, string language, CancellationToken cancellationToken = default)
        {
            var provider = _settingsService.TranscriptionProvider?.Trim();
            if (string.Equals(provider, "LocalWhisper", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    // EffectiveEngine, not the raw setting: a build without the whisper.cpp bridge
                    // must not dispatch into a backend whose natives are not in the package.
                    var engine = TranscriptionBuildOptions.EffectiveEngine(_settingsService.LocalWhisperEngine);
                    if (string.Equals(engine, "GpuWhisperNet", StringComparison.OrdinalIgnoreCase))
                    {
                        return await _localWhisperGpuService.TranscribeAsync(audioData, language, cancellationToken);
                    }
                    if (string.Equals(engine, "AndroidWhisperCpp", StringComparison.OrdinalIgnoreCase))
                    {
                        return await _androidWhisperCppService.TranscribeAsync(audioData, language, cancellationToken);
                    }

                    return await _localWhisperService.TranscribeAsync(audioData, language, cancellationToken);
                }
                catch (Exception ex) when (_settingsService.LocalWhisperFallbackToChutes)
                {
                    System.Diagnostics.Debug.WriteLine($"[TranscriptionRouter] Local Whisper failed, falling back to Chutes. Error: {ex.Message}");
                    return await _chutesWhisperService.TranscribeAsync(audioData, language, cancellationToken);
                }
            }

            if (string.Equals(provider, "OpenAIProxyMultimodal", StringComparison.OrdinalIgnoreCase))
            {
                return await _openAiProxyMultimodalTranscriptionService.TranscribeAsync(audioData, language, cancellationToken);
            }

            return await _chutesWhisperService.TranscribeAsync(audioData, language, cancellationToken);
        }
    }
}
