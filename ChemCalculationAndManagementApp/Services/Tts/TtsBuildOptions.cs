namespace ChemCalculationAndManagementApp.Services.Tts
{
    /// <summary>
    /// Which TTS backends can exist in <i>this</i> build, as opposed to which ones the settings ask
    /// for. The same compile-time/runtime split as <c>TranscriptionBuildOptions</c>, and for the same
    /// reason: the settings UI has to reflect the build it is running in, or it offers a backend the
    /// app cannot load.
    ///
    /// Why sherpa-onnx is opt-in rather than always-on. It is not a size question — the natives are
    /// ~27 MB per ABI — but an architecture one: it drags in <c>libonnxruntime.so</c> (22 MB), a
    /// second inference runtime alongside the two ggml stacks already fighting for space in this APK.
    /// The project's precedent for heavy natives is an opt-in flag (<c>LocalLlmEnabled</c>,
    /// <c>AndroidWhisperNetEnabled</c>), and this follows it.
    ///
    /// The platform backend has no flag because it has no dependency: Android's
    /// <c>TextToSpeech</c> and Windows' <c>SpeechSynthesizer</c> are part of the OS.
    /// </summary>
    public static class TtsBuildOptions
    {
        /// <summary>Backend id for the device's own voice. Always present.</summary>
        public const string PlatformBackend = "Platform";

        /// <summary>Backend id for the bundled sherpa-onnx voice models.</summary>
        public const string SherpaBackend = "Sherpa";

        /// <summary>
        /// True when this build ships sherpa-onnx, i.e. was built with
        /// <c>-p:SherpaTtsEnabled=true</c>. False in the default build.
        /// </summary>
        public static bool SherpaAvailable =>
#if SHERPA_TTS
            true;
#else
            false;
#endif

        /// <summary>
        /// The backend that will actually run, given the stored setting.
        ///
        /// A build without sherpa cannot honour a stored <c>Sherpa</c>, so it maps to
        /// <c>Platform</c> — the one backend that exists everywhere. Mapping rather than leaving the
        /// value alone keeps the router and the settings UI from disagreeing about which option is
        /// selected, which is exactly the failure <c>TranscriptionBuildOptions.EffectiveEngine</c>
        /// exists to prevent.
        ///
        /// Note this is the <i>build</i> question only. Whether the chosen backend can speak right
        /// now — model downloaded, engine initialised — is a runtime question and belongs to
        /// <see cref="ITtsService.IsAvailable"/>.
        /// </summary>
        public static string EffectiveBackend(string? storedBackend)
        {
            var backend = storedBackend?.Trim() ?? string.Empty;

            if (string.Equals(backend, SherpaBackend, System.StringComparison.OrdinalIgnoreCase))
            {
                // A build without sherpa cannot honour this, so it becomes the backend that exists.
                return SherpaAvailable ? SherpaBackend : PlatformBackend;
            }

            // Anything else — empty, an unknown string from an older build, a value a future version
            // writes — is the platform voice. Normalising here rather than letting the router treat
            // "not Sherpa" as "Platform" keeps this one function the single answer to "which backend
            // is selected", so the settings UI cannot display a value the router would not honour.
            return PlatformBackend;
        }
    }
}
