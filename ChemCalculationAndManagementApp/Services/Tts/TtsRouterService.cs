using System;
using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Tts
{
    /// <summary>
    /// Picks the TTS backend the settings ask for, and falls back when it cannot actually speak.
    ///
    /// The fallback is the point of this class. A user who chose the sherpa voice but has not
    /// downloaded a model yet should still hear the answer in the OS voice, not get silence and no
    /// explanation — and the same is true if the sherpa natives fail to load on a device. Because
    /// <see cref="ITtsService.IsAvailable"/> is answered by the backends rather than assumed here,
    /// the router can make that decision before dispatching instead of catching a throw.
    ///
    /// The two questions are kept separate on purpose:
    /// <list type="bullet">
    /// <item><b>Can this backend exist in this build?</b> — <see cref="TtsBuildOptions"/>, a
    /// compile-time fact. A build without sherpa must not offer it in Settings.</item>
    /// <item><b>Can it speak right now?</b> — <see cref="ITtsService.IsAvailable"/>, a runtime fact
    /// (model downloaded? natives loaded?).</item>
    /// </list>
    /// Collapsing them into one check is how you end up with a settings option that silently does
    /// nothing, which is the failure mode <c>TranscriptionBuildOptions</c> was written to prevent.
    /// </summary>
    public sealed class TtsRouterService : ITtsService
    {
        private readonly ISettingsService _settingsService;
        private readonly PlatformTtsService _platformTtsService;
        private readonly SherpaTtsService _sherpaTtsService;

        public TtsRouterService(
            ISettingsService settingsService,
            PlatformTtsService platformTtsService,
            SherpaTtsService sherpaTtsService)
        {
            _settingsService = settingsService;
            _platformTtsService = platformTtsService;
            _sherpaTtsService = sherpaTtsService;
        }

        /// <summary>
        /// The backend that would run for the current settings. Names the backend the user actually
        /// gets, not the one they asked for — so a UI reading this cannot claim sherpa while the OS
        /// voice is what speaks.
        /// </summary>
        public string BackendName
        {
            get
            {
                var (primary, _) = Resolve();
                return primary.BackendName;
            }
        }

        /// <summary>
        /// True when <i>something</i> can speak. Deliberately not "the chosen backend can speak":
        /// the speak button should be enabled whenever a fallback exists, or the feature would look
        /// broken on a device with no voice model.
        /// </summary>
        public bool IsAvailable
        {
            get
            {
                var (primary, fallback) = Resolve();
                return primary.IsAvailable || fallback is not null;
            }
        }

        /// <summary>
        /// Which backend spoke the most recent utterance. Exists for tests and diagnostics: backend
        /// selection is otherwise unobservable from outside, which is exactly how a router ends up
        /// dispatching somewhere it should not.
        /// </summary>
        public string? LastBackendUsed { get; private set; }

        /// <summary>
        /// The backend the settings select, after the build-time mapping in
        /// <see cref="TtsBuildOptions.EffectiveBackend"/>.
        ///
        /// Separate from <see cref="LastBackendUsed"/> on purpose, and separate from
        /// <see cref="BackendName"/> for a subtler reason: <see cref="BackendName"/> answers "what
        /// will speak", so it reports the fallback when the chosen backend is unusable. This answers
        /// "what did the settings ask for", which is what a Settings screen must show — otherwise
        /// picking Sherpa on a device with no model would silently rewrite the user's choice to
        /// Platform in the UI.
        /// </summary>
        public string SelectedBackend =>
            TtsBuildOptions.EffectiveBackend(_settingsService.TtsBackend);

        /// <summary>
        /// Set when the chosen backend was skipped, so the UI can say why instead of silently using a
        /// different voice. Null when the chosen backend ran.
        /// </summary>
        public string? LastFallbackReason { get; private set; }

        public async Task SpeakAsync(string text, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var (primary, fallback) = Resolve();

            if (primary.IsAvailable)
            {
                LastFallbackReason = null;
                LastBackendUsed = primary.BackendName;
                await primary.SpeakAsync(text, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (fallback is not null)
            {
                LastFallbackReason =
                    $"'{primary.BackendName}' cannot speak (no voice model, or the engine would not load); " +
                    $"used '{fallback.BackendName}' instead.";
                System.Diagnostics.Debug.WriteLine($"[TtsRouter] {LastFallbackReason}");
                LastBackendUsed = fallback.BackendName;
                await fallback.SpeakAsync(text, cancellationToken).ConfigureAwait(false);
                return;
            }

            LastFallbackReason = null;
            LastBackendUsed = null;

            // No backend at all. The message names the two things that can be done about it, because
            // "TTS is unavailable" is not actionable.
            throw new InvalidOperationException(
                $"No text-to-speech backend is available: '{primary.BackendName}' is not usable and " +
                "no fallback exists on this platform.");
        }

        public async Task StopAsync()
        {
            // Both, not just the selected one: the user can change the backend mid-utterance, and a
            // stop that only reached the current selection would leave the previous one talking.
            await _platformTtsService.StopAsync().ConfigureAwait(false);
            await _sherpaTtsService.StopAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Resolve the chosen backend and, when it is unusable, the one that would take over.
        ///
        /// The fallback is always the platform voice, never the other way round: platform TTS has no
        /// download, no native library and no model file, so it is the only backend whose failure is
        /// genuinely unlikely.
        /// </summary>
        private (ITtsService Primary, ITtsService? Fallback) Resolve()
        {
            var backend = TtsBuildOptions.EffectiveBackend(_settingsService.TtsBackend);

            if (string.Equals(backend, TtsBuildOptions.SherpaBackend, StringComparison.OrdinalIgnoreCase))
            {
                return (_sherpaTtsService, _platformTtsService);
            }

            return (_platformTtsService, null);
        }
    }
}
