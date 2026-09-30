using ChemCalculationAndManagementApp.Services;
using System.Text;

#if WINDOWS && WHISPERNET_LOCAL
using Whisper;
#endif

namespace ChemCalculationAndManagementApp.Services.Transcription
{
    /// <summary>
    /// Local Whisper transcription service backed by DirectCompute GPU (Windows only).
    /// Uses the WhisperNet API from the local Whisper project. That sibling project is
    /// an optional dependency: when its output is absent the build defines no
    /// WHISPERNET_LOCAL and this service reports itself as unavailable instead of
    /// breaking the build.
    /// </summary>
    public sealed class LocalWhisperGpuService : ITranscriptionService, IDisposable
    {
        private readonly ISettingsService _settingsService;

#if WINDOWS && WHISPERNET_LOCAL
        private readonly object _syncRoot = new();
        private iModel? _model;
        private iMediaFoundation? _mediaFoundation;
        private string _loadedModelPath = string.Empty;
        private string _loadedAdapter = string.Empty;
#endif

        public LocalWhisperGpuService(ISettingsService settingsService)
        {
            _settingsService = settingsService;
        }

        public Task<string> TranscribeAsync(byte[] audioData, string language, CancellationToken cancellationToken = default)
        {
#if WINDOWS && WHISPERNET_LOCAL
            return Task.Run(() => TranscribeInternal(audioData, language, cancellationToken), cancellationToken);
#elif WINDOWS
            throw new PlatformNotSupportedException(
                "Local Whisper GPU is unavailable: this build was produced without the WhisperNet reference. " +
                "Build the sibling Whisper project (..\\..\\Whisper) so WhisperNet.dll exists, then rebuild.");
#else
            throw new PlatformNotSupportedException("Local Whisper GPU is currently supported on Windows only in this app.");
#endif
        }

#if WINDOWS && WHISPERNET_LOCAL
        private string TranscribeInternal(byte[] audioData, string language, CancellationToken cancellationToken)
        {
            if (audioData == null || audioData.Length == 0)
            {
                throw new InvalidOperationException("No audio data available for transcription.");
            }

            var modelPath = _settingsService.LocalWhisperModelPath?.Trim();
            if (string.IsNullOrWhiteSpace(modelPath))
            {
                throw new InvalidOperationException("Local Whisper model path is not configured. Please set it in Settings.");
            }

            if (!File.Exists(modelPath))
            {
                throw new FileNotFoundException("Local Whisper model file was not found.", modelPath);
            }

            var adapter = _settingsService.LocalWhisperGpuAdapter?.Trim() ?? string.Empty;
            EnsureModelLoaded(modelPath, adapter, cancellationToken);

            var normalizedLanguage = string.IsNullOrWhiteSpace(language)
                ? "en"
                : language.Trim().ToLowerInvariant();

            var resolvedLanguage = Library.languageFromCode(normalizedLanguage)
                ?? throw new InvalidOperationException($"Unsupported language code for GPU WhisperNet: '{normalizedLanguage}'.");

            cancellationToken.ThrowIfCancellationRequested();

            iModel model;
            iMediaFoundation mediaFoundation;
            lock (_syncRoot)
            {
                model = _model ?? throw new InvalidOperationException("GPU Whisper model is not initialized.");
                mediaFoundation = _mediaFoundation ?? throw new InvalidOperationException("MediaFoundation is not initialized.");
            }

            using var context = model.createContext();
            context.parameters.language = resolvedLanguage;
            context.parameters.cpuThreads = Math.Max(1, Environment.ProcessorCount);
            context.parameters.setFlag(eFullParamsFlags.NoContext, true);
            context.parameters.setFlag(eFullParamsFlags.PrintRealtime, false);
            context.parameters.setFlag(eFullParamsFlags.PrintProgress, false);
            context.parameters.setFlag(eFullParamsFlags.PrintTimestamps, false);

            using var reader = mediaFoundation.loadAudioFileData(audioData, false);
            context.runFull(reader);

            var segments = context.results().segments;
            var resultBuilder = new StringBuilder();
            foreach (var segment in segments)
            {
                var text = segment.text?.Trim();
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                if (resultBuilder.Length > 0)
                {
                    resultBuilder.Append(' ');
                }
                resultBuilder.Append(text);
            }

            return resultBuilder.ToString().Trim();
        }

        private void EnsureModelLoaded(string modelPath, string adapter, CancellationToken cancellationToken)
        {
            lock (_syncRoot)
            {
                cancellationToken.ThrowIfCancellationRequested();

                _mediaFoundation ??= Library.initMediaFoundation();

                if (_model != null &&
                    string.Equals(_loadedModelPath, modelPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_loadedAdapter, adapter, StringComparison.Ordinal))
                {
                    return;
                }

                _model?.Dispose();
                _model = Library.loadModel(
                    modelPath,
                    flags: eGpuModelFlags.None,
                    adapter: string.IsNullOrWhiteSpace(adapter) ? null : adapter,
                    impl: eModelImplementation.GPU);

                _loadedModelPath = modelPath;
                _loadedAdapter = adapter;
            }
        }
#endif

        public void Dispose()
        {
#if WINDOWS && WHISPERNET_LOCAL
            lock (_syncRoot)
            {
                _model?.Dispose();
                _model = null;

                _mediaFoundation?.Dispose();
                _mediaFoundation = null;

                _loadedModelPath = string.Empty;
                _loadedAdapter = string.Empty;
            }
#endif
        }
    }
}
