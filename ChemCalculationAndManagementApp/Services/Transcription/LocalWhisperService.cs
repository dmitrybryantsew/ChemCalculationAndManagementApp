using ChemCalculationAndManagementApp.Services;
using System.Text;

#if WINDOWS
using Whisper.net;
#endif

namespace ChemCalculationAndManagementApp.Services.Transcription
{
    /// <summary>
    /// Local Whisper transcription service.
    /// Uses Whisper.net on Windows and requires a local model file path.
    /// </summary>
    public class LocalWhisperService : ITranscriptionService, IDisposable
    {
        private readonly ISettingsService _settingsService;
#if WINDOWS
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
#if WINDOWS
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
            throw new PlatformNotSupportedException("Local Whisper is currently supported on Windows only in this app.");
#endif
        }

        public void Dispose()
        {
#if WINDOWS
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
