namespace ChemCalculationAndManagementApp.Services.Transcription
{
    /// <summary>
    /// What the local transcription backends can do in <i>this</i> build, as opposed to what the
    /// current device or settings ask for.
    ///
    /// These are compile-time facts, which is why they are constants rather than settings: the
    /// Android whisper.cpp bridge and Whisper.net cannot coexist in one APK (both ship
    /// <c>lib/arm64-v8a/libwhisper.so</c>), so which one exists is decided by
    /// <c>-p:AndroidWhisperNetEnabled=true</c> at build time and cannot be changed at runtime. The
    /// settings UI has to reflect the build it is running in, or it would offer an engine the app
    /// cannot load.
    /// </summary>
    public static class TranscriptionBuildOptions
    {
        /// <summary>
        /// True when this build ships Whisper.net on Android instead of the prebuilt whisper.cpp
        /// JNI bridge. Selects <c>CpuWhisperNet</c> as the Android engine; the
        /// <c>AndroidWhisperCpp</c> option does not exist in such a build.
        /// </summary>
        public static bool AndroidUsesWhisperNet =>
#if ANDROID_WHISPERNET
            true;
#else
            false;
#endif

        /// <summary>
        /// True when the Android whisper.cpp JNI bridge is the Android engine. This is the default,
        /// and the opposite of <see cref="AndroidUsesWhisperNet"/>.
        /// </summary>
        public static bool AndroidUsesWhisperCpp => !AndroidUsesWhisperNet;

        /// <summary>
        /// The engine that will actually run, given the stored setting.
        ///
        /// A build with <see cref="AndroidUsesWhisperNet"/> has no whisper.cpp bridge, so a stored
        /// <c>AndroidWhisperCpp</c> — which is what every Android user has until they pick again —
        /// cannot be honoured. It is mapped to <c>CpuWhisperNet</c> rather than left to dispatch
        /// into a backend whose native libraries are not in the package, which would fail at the
        /// first utterance. Single-sourced here so the router and the settings UI cannot disagree
        /// about which option is selected.
        /// </summary>
        public static string EffectiveEngine(string? storedEngine)
        {
            var engine = storedEngine?.Trim() ?? string.Empty;

            return AndroidUsesWhisperNet
                   && string.Equals(engine, "AndroidWhisperCpp", System.StringComparison.OrdinalIgnoreCase)
                ? "CpuWhisperNet"
                : engine;
        }
    }
}
