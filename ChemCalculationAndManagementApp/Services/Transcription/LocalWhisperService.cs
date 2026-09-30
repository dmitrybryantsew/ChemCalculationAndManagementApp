using ChemCalculationAndManagementApp.Services;
using System.Text;

// Whisper.net is referenced for Windows always, and for Android only under
// -p:AndroidWhisperNetEnabled=true (see the csproj). Nothing in the body below is
// platform-specific — the gate exists purely because the package reference is conditional.
#if WINDOWS || ANDROID_WHISPERNET
using Whisper.net;
#endif

namespace ChemCalculationAndManagementApp.Services.Transcription
{
    /// <summary>
    /// Local Whisper transcription service, backed by Whisper.net.
    ///
    /// Serves Windows and — when the Android Whisper.net switch is on — Android as well. The same
    /// code path for both is the point: the Android JNI bridge this replaces was a hand-written
    /// binding to a prebuilt binary, and it was found to be binding to symbols the binary does not
    /// export. Whisper.net has no such seam.
    /// </summary>
    public class LocalWhisperService : ITranscriptionService, IDisposable
    {
        private readonly ISettingsService _settingsService;
#if WINDOWS || ANDROID_WHISPERNET
        private readonly object _syncRoot = new();
        private WhisperFactory? _factory;
        private string _loadedModelPath = string.Empty;
#endif

        public LocalWhisperService(ISettingsService settingsService)
        {
            _settingsService = settingsService;
        }

        public async Task<string> TranscribeAsync(byte[] audioData, string language, CancellationToken cancellationToken = default)
        {
#if WINDOWS || ANDROID_WHISPERNET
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

            var normalizedLanguage = string.IsNullOrWhiteSpace(language)
                ? "en"
                : language.Trim().ToLowerInvariant();

            WhisperFactory factory;
            lock (_syncRoot)
            {
                if (_factory == null || !string.Equals(_loadedModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
                {
                    _factory?.Dispose();
                    _factory = WhisperFactory.FromPath(modelPath);
                    _loadedModelPath = modelPath;
                }

                factory = _factory;
            }

            await using var audioStream = new MemoryStream(audioData);
            using var processor = factory
                .CreateBuilder()
                .WithLanguage(normalizedLanguage)
                .Build();

            var resultBuilder = new StringBuilder();
            await foreach (var segment in processor.ProcessAsync(audioStream, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!string.IsNullOrWhiteSpace(segment.Text))
                {
                    if (resultBuilder.Length > 0)
                    {
                        resultBuilder.Append(' ');
                    }

                    resultBuilder.Append(segment.Text.Trim());
                }
            }

            return resultBuilder.ToString().Trim();
#else
            throw new PlatformNotSupportedException(
                "Local Whisper is not available on this platform in this build. "
                + "On Android, build with -p:AndroidWhisperNetEnabled=true.");
#endif
        }

        public void Dispose()
        {
#if WINDOWS || ANDROID_WHISPERNET
            lock (_syncRoot)
            {
                _factory?.Dispose();
                _factory = null;
                _loadedModelPath = string.Empty;
            }
#endif
        }
    }
}
