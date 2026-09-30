namespace ChemCalculationAndManagementApp.Services.Tts
{
    /// <summary>
    /// Text-to-speech, shaped like <c>ITranscriptionService</c> on purpose: one verb, the backend
    /// owns its own machinery, and the router above decides which backend runs.
    ///
    /// The verb is "speak", not "synthesize", and the method returns when <i>playback</i> has
    /// finished. That is a deliberate narrowing. The three backends we care about differ in a way
    /// that would otherwise leak into every caller:
    ///
    /// <list type="bullet">
    /// <item>Platform TTS (Android <c>TextToSpeech</c>, Windows <c>SpeechSynthesizer</c>) is a
    /// synthesizer <i>and</i> a speaker in one object — it plays, and never hands you samples.</item>
    /// <item>sherpa-onnx is a pure synthesizer — it hands you float samples and has no idea what a
    /// speaker is.</item>
    /// </list>
    ///
    /// A contract that returned samples would be unimplementable by the platform backends; one that
    /// played fire-and-forget would leave the chat surface unable to tell when to stop showing
    /// "speaking". Returning on completion costs the sherpa backend an audio player it has to own
    /// anyway, and buys every caller the same simple await.
    /// </summary>
    public interface ITtsService
    {
        /// <summary>
        /// Which backend this is, for diagnostics and for the settings UI to name the thing that
        /// actually ran. Never user-facing prose.
        /// </summary>
        string BackendName { get; }

        /// <summary>
        /// False when this backend cannot speak right now — no engine on this platform, no voice
        /// model downloaded, or a native library that will not load.
        ///
        /// This is load-bearing for the same reason it is on the LLM backends: the router must not
        /// dispatch into a backend that can only throw, because the failure would surface as a
        /// broken feature rather than as a fallback. A backend that reports true and then throws is
        /// worse than one that reports false.
        /// </summary>
        bool IsAvailable { get; }

        /// <summary>
        /// Speak <paramref name="text"/> and return once playback has finished.
        ///
        /// Implementations must be safe to call when <see cref="IsAvailable"/> is false — they throw
        /// a described exception rather than failing obscurely, because the router's fallback depends
        /// on being able to tell "unavailable" from "failed mid-utterance".
        /// </summary>
        Task SpeakAsync(string text, CancellationToken cancellationToken = default);

        /// <summary>
        /// Stop any in-flight speech. Must be a no-op when nothing is speaking, and must not throw —
        /// it is called from teardown paths (page disappearing, a new utterance arriving) where an
        /// exception would mask the real reason.
        /// </summary>
        Task StopAsync();
    }
}
