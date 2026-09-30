using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services;

#if SHERPA_TTS
using Plugin.Maui.Audio;
using SherpaOnnx;
#endif

namespace ChemCalculationAndManagementApp.Services.Tts
{
    /// <summary>
    /// Offline neural TTS via sherpa-onnx (VITS / Piper voices).
    ///
    /// This is the backend that exists for quality and control: the voice is a model file, so it is
    /// the same on every device, it can be chosen, and it can be tuned (speed, speaker). The platform
    /// backend can offer none of that.
    ///
    /// It is a <i>pure synthesizer</i>: sherpa hands back <c>float[]</c> at the model's sample rate and
    /// has no concept of a speaker, so this class owns playback. That is the whole reason
    /// <see cref="ITtsService"/> says "speak and return when finished" rather than "synthesize" — see
    /// the note on the interface.
    ///
    /// Compiled for real only under <c>-p:SherpaTtsEnabled=true</c>. Without the flag this is a
    /// described stub, exactly like the platform-gated transcription backends, so the router and the
    /// settings UI can reference it unconditionally while the test project still compiles under plain
    /// net9.0.
    /// </summary>
    public sealed class SherpaTtsService : ITtsService
#if SHERPA_TTS
        , IDisposable
#endif
    {
        public string BackendName => "Sherpa";

        // ====================================================================================
        // Stub: no sherpa in this build.
        // ====================================================================================
#if !SHERPA_TTS
        public bool IsAvailable => false;

        public Task SpeakAsync(string text, CancellationToken cancellationToken = default) =>
            throw new PlatformNotSupportedException(
                "This build has no sherpa-onnx TTS. Rebuild with -p:SherpaTtsEnabled=true, " +
                "or select the Platform backend.");

        public Task StopAsync() => Task.CompletedTask;
#endif

        // ====================================================================================
        // Real implementation
        // ====================================================================================
#if SHERPA_TTS
        private readonly ISettingsService _settingsService;
        private readonly object _sync = new();

        private OfflineTts? _tts;
        private string _loadedModelDir = string.Empty;
        private string? _loadFailure;
        private IAudioPlayer? _player;

        // AudioManager.Current is used statically, matching AudioRecorderService. Registering it in
        // DI instead would mean two places that own the platform audio session.
        public SherpaTtsService(ISettingsService settingsService)
        {
            _settingsService = settingsService;
        }

        /// <summary>
        /// True when a usable voice model is present <i>and</i> the engine for it has been built
        /// successfully. The engine is not constructed here: loading a ~60 MB ONNX graph on a
        /// property read that happens on every routing decision would be a stall on the UI thread.
        /// Instead this answers the cheap question (is there a model dir?) and the expensive failure
        /// is remembered once it happens.
        /// </summary>
        public bool IsAvailable
        {
            get
            {
                lock (_sync)
                {
                    if (_loadFailure is not null)
                    {
                        return false;
                    }
                }

                var dir = _settingsService.TtsModelDirectory;
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                {
                    return false;
                }

                // A model directory is only usable if the three files sherpa needs are there. Checked
                // here rather than at synthesis time so the router can fall back before the user has
                // finished reading the answer.
                return ResolveModelFiles(dir) is not null;
            }
        }

        public async Task SpeakAsync(string text, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var tts = GetEngine();
            var samples = Synthesize(tts, text);

            var wav = WavEncoder.Encode(samples.Samples, samples.SampleRate);
            await PlayAsync(wav, cancellationToken).ConfigureAwait(false);
        }

        public async Task StopAsync()
        {
            IAudioPlayer? player;
            lock (_sync)
            {
                player = _player;
            }

            if (player is null)
            {
                return;
            }

            try
            {
                if (player.IsPlaying)
                {
                    player.Stop();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SherpaTts] stop failed: {ex.Message}");
            }

            await Task.CompletedTask;
        }

        /// <summary>
        /// Build (or rebuild) the engine for the configured model directory.
        ///
        /// The engine is cached against the directory path, not just "is it non-null", because the
        /// user can change the voice in Settings and the next utterance must use the new one. A
        /// cached engine keyed on nothing would keep speaking in the old voice with no error.
        /// </summary>
        private OfflineTts GetEngine()
        {
            var dir = _settingsService.TtsModelDirectory;
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                throw new InvalidOperationException(
                    "No TTS voice model is configured. Download one in Settings, or switch to the Platform backend.");
            }

            var files = ResolveModelFiles(dir)
                ?? throw new InvalidOperationException(
                    $"'{dir}' does not look like a sherpa-onnx voice model: expected one .onnx file and tokens.txt.");

            lock (_sync)
            {
                if (_tts is not null && string.Equals(_loadedModelDir, dir, StringComparison.OrdinalIgnoreCase))
                {
                    return _tts;
                }

                try
                {
                    var config = new OfflineTtsConfig();
                    config.Model.Vits.Model = files.Model;
                    config.Model.Vits.Tokens = files.Tokens;
                    config.Model.Vits.DataDir = files.DataDir ?? string.Empty;
                    config.Model.Vits.LengthScale = 1.0f;

                    // One thread. This runs while the answer is already on screen, and stealing cores
                    // from the UI on a 6 GB phone to shave latency off speech that is about to be
                    // played at real time anyway is the wrong trade.
                    config.Model.NumThreads = 1;
                    config.Model.Debug = 0;
                    config.Model.Provider = "cpu";

                    // Sherpa splits long text into sentences internally; a small window keeps the
                    // first sound coming quickly instead of synthesizing the whole answer first.
                    config.MaxNumSentences = 1;

                    var engine = new OfflineTts(config);

                    _tts?.Dispose();
                    _tts = engine;
                    _loadedModelDir = dir;
                    _loadFailure = null;
                    return engine;
                }
                catch (Exception ex)
                {
                    // Remembered, not just thrown: IsAvailable has to start reporting false so the
                    // router stops choosing this backend. A native load failure (missing .so,
                    // wrong ABI) surfaces here and nowhere else.
                    _loadFailure = ex.Message;
                    System.Diagnostics.Debug.WriteLine($"[SherpaTts] engine load failed: {ex}");
                    throw new InvalidOperationException(
                        $"The sherpa-onnx voice engine could not be loaded from '{dir}': {ex.Message}", ex);
                }
            }
        }

        private OfflineTtsGeneratedAudio Synthesize(OfflineTts tts, string text)
        {
            var genConfig = new OfflineTtsGenerationConfig
            {
                Sid = _settingsService.TtsSpeakerId,
                Speed = (float)Math.Clamp(_settingsService.TtsSpeed, 0.25, 4.0),
                SilenceScale = 0.2f
            };

            // The callback argument is for streaming partial audio; null means "synthesize fully,
            // then return", which is what this contract promises.
            var audio = tts.GenerateWithConfig(text, genConfig, null)
                ?? throw new InvalidOperationException("The TTS engine returned no audio for that text.");

            return audio;
        }

        private async Task PlayAsync(byte[] wav, CancellationToken cancellationToken)
        {
            await StopAsync().ConfigureAwait(false);

            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            // A fresh stream per utterance: the player does not rewind, and reusing one would play
            // silence the second time.
            var stream = new MemoryStream(wav, writable: false);
            var player = AudioManager.Current.CreatePlayer(stream);

            void OnEnded(object? sender, EventArgs e) => done.TrySetResult(true);
            player.PlaybackEnded += OnEnded;

            lock (_sync)
            {
                _player = player;
            }

            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    if (player.IsPlaying)
                    {
                        player.Stop();
                    }
                }
                catch
                {
                    // Cancellation must not surface as a playback failure.
                }

                done.TrySetCanceled(cancellationToken);
            });

            try
            {
                player.Play();
                await done.Task.ConfigureAwait(false);
            }
            finally
            {
                player.PlaybackEnded -= OnEnded;

                lock (_sync)
                {
                    if (ReferenceEquals(_player, player))
                    {
                        _player = null;
                    }
                }

                try
                {
                    player.Dispose();
                    stream.Dispose();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[SherpaTts] player teardown failed: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Locate the three things a VITS model needs, by convention rather than by a stored list of
        /// paths. A sherpa voice directory is self-describing — one .onnx, a tokens.txt, and an
        /// optional espeak-ng-data — and asking the user to name each file would be three chances to
        /// get it wrong for no gain.
        /// </summary>
        private static (string Model, string Tokens, string? DataDir)? ResolveModelFiles(string dir)
        {
            var onnx = Directory.GetFiles(dir, "*.onnx", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f.Length)   // a VITS voice dir has one; if a vocoder is present, take the smaller acoustic model
                .FirstOrDefault();

            var tokens = Path.Combine(dir, "tokens.txt");
            if (onnx is null || !File.Exists(tokens))
            {
                return null;
            }

            var dataDir = Path.Combine(dir, "espeak-ng-data");
            return (onnx, tokens, Directory.Exists(dataDir) ? dataDir : null);
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _tts?.Dispose();
                _tts = null;
            }
        }
#endif
    }
}
