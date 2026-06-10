using ChemCalculationAndManagementApp.Services;
using System.Text;

#if ANDROID
using Android.Runtime;
#endif

namespace ChemCalculationAndManagementApp.Services.Transcription
{
    /// <summary>
    /// Android local transcription service backed by whisper.cpp JNI bridge.
    /// Requires packaged libwhisper*.so and Java bridge class.
    /// </summary>
    public sealed class AndroidWhisperCppService : ITranscriptionService
    {
        private readonly ISettingsService _settingsService;

#if ANDROID
        private static readonly object JniLock = new();
        private static IntPtr _whisperLibClass = IntPtr.Zero;
        private static IntPtr _initContextMethod = IntPtr.Zero;
        private static IntPtr _freeContextMethod = IntPtr.Zero;
        private static IntPtr _fullTranscribeMethod = IntPtr.Zero;
        private static IntPtr _segmentCountMethod = IntPtr.Zero;
        private static IntPtr _segmentTextMethod = IntPtr.Zero;
#endif

        public AndroidWhisperCppService(ISettingsService settingsService)
        {
            _settingsService = settingsService;
        }

        public Task<string> TranscribeAsync(byte[] audioData, string language, CancellationToken cancellationToken = default)
        {
#if ANDROID
            return Task.Run(() => TranscribeInternal(audioData, language, cancellationToken), cancellationToken);
#else
            throw new PlatformNotSupportedException("Android whisper.cpp service is available on Android only.");
#endif
        }

#if ANDROID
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
                throw new FileNotFoundException("Android Whisper model file was not found.", modelPath);
            }

            var normalizedLanguage = string.IsNullOrWhiteSpace(language) ? "en" : language.Trim().ToLowerInvariant();
            if (!string.Equals(normalizedLanguage, "en", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Current whisper.cpp Android JNI bridge is configured for English transcription only.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            EnsureJniBindings();
            var pcm = DecodeWavToFloatMono16k(audioData);
            var threads = Math.Clamp(Environment.ProcessorCount, 1, 8);

            IntPtr contextPtr = IntPtr.Zero;
            IntPtr modelPathJni = IntPtr.Zero;
            IntPtr pcmArrayJni = IntPtr.Zero;

            try
            {
                modelPathJni = JNIEnv.NewString(modelPath);
                contextPtr = (IntPtr)JNIEnv.CallStaticLongMethod(_whisperLibClass, _initContextMethod, new JValue(modelPathJni));
                if (contextPtr == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Failed to initialize whisper.cpp context on Android.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                pcmArrayJni = JNIEnv.NewArray(pcm);

                JNIEnv.CallStaticVoidMethod(
                    _whisperLibClass,
                    _fullTranscribeMethod,
                    new JValue(contextPtr.ToInt64()),
                    new JValue(threads),
                    new JValue(pcmArrayJni));

                var count = JNIEnv.CallStaticIntMethod(
                    _whisperLibClass,
                    _segmentCountMethod,
                    new JValue(contextPtr.ToInt64()));

                var resultBuilder = new StringBuilder();
                for (var i = 0; i < count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var segmentHandle = JNIEnv.CallStaticObjectMethod(
                        _whisperLibClass,
                        _segmentTextMethod,
                        new JValue(contextPtr.ToInt64()),
                        new JValue(i));

                    // Some JNI bridge builds may return non-local refs here; avoid TransferLocalRef
                    // to prevent invalid DeleteLocalRef aborts under CheckJNI.
                    var segment = JNIEnv.GetString(segmentHandle, JniHandleOwnership.DoNotTransfer)?.Trim();
                    if (string.IsNullOrWhiteSpace(segment))
                    {
                        continue;
                    }

                    if (resultBuilder.Length > 0)
                    {
                        resultBuilder.Append(' ');
                    }
                    resultBuilder.Append(segment);
                }

                return resultBuilder.ToString().Trim();
            }
            finally
            {
                if (contextPtr != IntPtr.Zero)
                {
                    JNIEnv.CallStaticVoidMethod(_whisperLibClass, _freeContextMethod, new JValue(contextPtr.ToInt64()));
                }
                if (modelPathJni != IntPtr.Zero)
                {
                    JNIEnv.DeleteLocalRef(modelPathJni);
                }
                if (pcmArrayJni != IntPtr.Zero)
                {
                    JNIEnv.DeleteLocalRef(pcmArrayJni);
                }
            }
        }

        private static void EnsureJniBindings()
        {
            if (_whisperLibClass != IntPtr.Zero)
            {
                return;
            }

            lock (JniLock)
            {
                if (_whisperLibClass != IntPtr.Zero)
                {
                    return;
                }

                var localClass = JNIEnv.FindClass("com/whispercpp/java/whisper/WhisperLib");
                if (localClass == IntPtr.Zero)
                {
                    throw new InvalidOperationException("WhisperLib Java bridge class not found. Verify Android Java source packaging.");
                }

                _whisperLibClass = JNIEnv.NewGlobalRef(localClass);
                // Avoid explicit DeleteLocalRef here; some runtimes return a non-local handle from FindClass.
                // This runs once per process, so the tiny leak is acceptable versus CheckJNI aborts.

                _initContextMethod = JNIEnv.GetStaticMethodID(_whisperLibClass, "initContext", "(Ljava/lang/String;)J");
                _freeContextMethod = JNIEnv.GetStaticMethodID(_whisperLibClass, "freeContext", "(J)V");
                _fullTranscribeMethod = JNIEnv.GetStaticMethodID(_whisperLibClass, "fullTranscribe", "(JI[F)V");
                _segmentCountMethod = JNIEnv.GetStaticMethodID(_whisperLibClass, "getTextSegmentCount", "(J)I");
                _segmentTextMethod = JNIEnv.GetStaticMethodID(_whisperLibClass, "getTextSegment", "(JI)Ljava/lang/String;");
            }
        }

        private static float[] DecodeWavToFloatMono16k(byte[] wavData)
        {
            using var stream = new MemoryStream(wavData);
            using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);

            if (new string(reader.ReadChars(4)) != "RIFF")
            {
                throw new InvalidOperationException("Invalid WAV data: RIFF header not found.");
            }

            _ = reader.ReadInt32();

            if (new string(reader.ReadChars(4)) != "WAVE")
            {
                throw new InvalidOperationException("Invalid WAV data: WAVE header not found.");
            }

            short channels = 0;
            int sampleRate = 0;
            short bitsPerSample = 0;
            byte[]? pcmData = null;

            while (stream.Position + 8 <= stream.Length)
            {
                var chunkId = new string(reader.ReadChars(4));
                var chunkSize = reader.ReadInt32();
                if (chunkSize < 0)
                {
                    throw new InvalidOperationException("Invalid WAV data: corrupt chunk size.");
                }

                var chunkDataStart = stream.Position;
                var chunkDataEnd = chunkDataStart + chunkSize;
                if (chunkDataEnd > stream.Length)
                {
                    throw new InvalidOperationException("Invalid WAV data: corrupt chunk size.");
                }

                if (chunkId == "fmt ")
                {
                    if (chunkSize < 16)
                    {
                        throw new InvalidOperationException("Invalid WAV data: fmt chunk is too small.");
                    }

                    var fmtBytes = reader.ReadBytes(chunkSize);
                    if (fmtBytes.Length != chunkSize)
                    {
                        throw new InvalidOperationException("Invalid WAV data: truncated fmt chunk.");
                    }

                    using var fmtStream = new MemoryStream(fmtBytes);
                    using var fmtReader = new BinaryReader(fmtStream, Encoding.ASCII, leaveOpen: false);
                    var audioFormat = fmtReader.ReadInt16();
                    channels = fmtReader.ReadInt16();
                    sampleRate = fmtReader.ReadInt32();
                    _ = fmtReader.ReadInt32();
                    _ = fmtReader.ReadInt16();
                    bitsPerSample = fmtReader.ReadInt16();

                    if (audioFormat != 1)
                    {
                        throw new InvalidOperationException("Only PCM WAV is supported for Android whisper.cpp POC.");
                    }
                }
                else if (chunkId == "data")
                {
                    pcmData = reader.ReadBytes(chunkSize);
                    if (pcmData.Length != chunkSize)
                    {
                        throw new InvalidOperationException("Invalid WAV data: truncated PCM chunk.");
                    }
                }
                else
                {
                    _ = reader.ReadBytes(chunkSize);
                }

                // RIFF chunks are word-aligned. If chunk size is odd, one pad byte follows.
                if ((chunkSize & 1) != 0 && stream.Position < stream.Length)
                {
                    _ = reader.ReadByte();
                }
            }

            if (pcmData == null || pcmData.Length == 0)
            {
                throw new InvalidOperationException("Invalid WAV data: no PCM data chunk found.");
            }

            if (sampleRate != 16000)
            {
                throw new InvalidOperationException($"Android whisper.cpp POC expects 16000Hz WAV input, got {sampleRate}Hz.");
            }

            if (bitsPerSample != 16)
            {
                throw new InvalidOperationException($"Android whisper.cpp POC expects 16-bit PCM WAV input, got {bitsPerSample}-bit.");
            }

            if (channels != 1 && channels != 2)
            {
                throw new InvalidOperationException($"Unsupported WAV channel count: {channels}.");
            }

            var totalSamples = pcmData.Length / 2;
            var shortSamples = new short[totalSamples];
            Buffer.BlockCopy(pcmData, 0, shortSamples, 0, pcmData.Length);

            if (channels == 1)
            {
                var mono = new float[shortSamples.Length];
                for (var i = 0; i < shortSamples.Length; i++)
                {
                    mono[i] = shortSamples[i] / 32768f;
                }

                return mono;
            }

            var frameCount = shortSamples.Length / 2;
            var downmixed = new float[frameCount];
            for (var i = 0; i < frameCount; i++)
            {
                var left = shortSamples[i * 2];
                var right = shortSamples[i * 2 + 1];
                downmixed[i] = ((left + right) * 0.5f) / 32768f;
            }

            return downmixed;
        }
#endif
    }
}
