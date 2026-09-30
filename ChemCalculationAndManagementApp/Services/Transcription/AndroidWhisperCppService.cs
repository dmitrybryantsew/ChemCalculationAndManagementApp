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
    public sealed class AndroidWhisperCppService : ITranscriptionService, IDisposable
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

        // The whisper context is cached across calls. Creating it reads and initialises the
        // model from disk, which costs far more than the transcription itself on a low-end
        // device, so it must not be rebuilt for every utterance.
        private static IntPtr _cachedContext = IntPtr.Zero;
        private static string _cachedModelPath = string.Empty;

        // whisper.cpp does not support concurrent whisper_full() calls on a single context.
        // Now that the context is cached and shared, transcription is serialised.
        private static readonly object TranscribeLock = new();
#endif

        public AndroidWhisperCppService(ISettingsService settingsService)
        {
            _settingsService = settingsService;
        }

        public Task<string> TranscribeAsync(byte[] audioData, string language, CancellationToken cancellationToken = default)
        {
#if ANDROID
            return Task.Run(
                () =>
                {
                    lock (TranscribeLock)
                    {
                        return TranscribeInternal(audioData, language, cancellationToken);
                    }
                },
                cancellationToken);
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
                // The native bridge exposes fullTranscribe(long, int, float[]) with no language
                // argument, so the language is fixed inside libwhisper.so when the model is loaded.
                // There is no way to select a different one from managed code, and no native source
                // in this repository to change it — so this is a hard limit, not a policy choice.
                throw new InvalidOperationException(
                    $"The Android whisper.cpp bridge can only transcribe English; '{normalizedLanguage}' was "
                    + "requested. The native bridge takes no language argument, so this cannot be changed "
                    + "without rebuilding libwhisper.so. Use a cloud or Whisper.net path for other languages.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            EnsureJniBindings();
            var pcm = DecodeWavToFloatMono16k(audioData);
            var threads = Math.Clamp(Environment.ProcessorCount, 1, 8);

            IntPtr pcmArrayJni = IntPtr.Zero;

            var contextPtr = GetOrCreateContext(modelPath);

            try
            {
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
                if (pcmArrayJni != IntPtr.Zero)
                {
                    JNIEnv.DeleteLocalRef(pcmArrayJni);
                }
            }
        }

        /// <summary>
        /// Returns a whisper context for <paramref name="modelPath"/>, creating it on first use
        /// and reusing it for subsequent calls. The context is released by <see cref="Dispose"/>,
        /// or replaced when a different model path is requested.
        /// </summary>
        private static IntPtr GetOrCreateContext(string modelPath)
        {
            lock (JniLock)
            {
                if (_cachedContext != IntPtr.Zero &&
                    string.Equals(_cachedModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
                {
                    return _cachedContext;
                }

                if (_cachedContext != IntPtr.Zero)
                {
                    JNIEnv.CallStaticVoidMethod(_whisperLibClass, _freeContextMethod, new JValue(_cachedContext.ToInt64()));
                    _cachedContext = IntPtr.Zero;
                    _cachedModelPath = string.Empty;
                }

                var modelPathJni = JNIEnv.NewString(modelPath);
                try
                {
                    _cachedContext = (IntPtr)JNIEnv.CallStaticLongMethod(
                        _whisperLibClass,
                        _initContextMethod,
                        new JValue(modelPathJni));
                }
                finally
                {
                    JNIEnv.DeleteLocalRef(modelPathJni);
                }

                if (_cachedContext == IntPtr.Zero)
                {
                    throw new InvalidOperationException("Failed to initialize whisper.cpp context on Android.");
                }

                _cachedModelPath = modelPath;
                return _cachedContext;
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

                // The nested "Companion" is load-bearing, not decoration. JNI resolves a native
                // method from the *mangled binary name* of its declaring class, and the prebuilt
                // libwhisper.so in Platforms/Android/jniLibs exports
                //   Java_com_whispercpp_whisper_WhisperLib_00024Companion_initContext
                // ("$" -> "_00024"), which is the shape whisper.cpp's Kotlin example produces.
                // Declaring the same methods on a plain class in package com.whispercpp.java.whisper
                // mangles to a symbol the .so does not define: the library still loads, the class
                // still resolves, and every call then fails with UnsatisfiedLinkError. There is no
                // JNI_OnLoad / RegisterNatives in the binary, so there is no fallback path.
                var localClass = JNIEnv.FindClass("com/whispercpp/whisper/WhisperLib$Companion");
                if (localClass == IntPtr.Zero)
                {
                    throw new InvalidOperationException(
                        "WhisperLib Java bridge class not found. Verify that "
                        + "Platforms/Android/src/com/whispercpp/whisper/WhisperLib.java is packaged, "
                        + "and that its package still matches the symbols exported by libwhisper.so.");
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

        /// <summary>
        /// Releases the cached whisper context. Registered as a singleton, so the DI container
        /// calls this when the application shuts down.
        /// </summary>
        public void Dispose()
        {
#if ANDROID
            lock (JniLock)
            {
                if (_cachedContext != IntPtr.Zero)
                {
                    JNIEnv.CallStaticVoidMethod(_whisperLibClass, _freeContextMethod, new JValue(_cachedContext.ToInt64()));
                    _cachedContext = IntPtr.Zero;
                    _cachedModelPath = string.Empty;
                }
            }
#endif
        }
    }
}
