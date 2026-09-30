using System;
using System.Threading;
using System.Threading.Tasks;

#if ANDROID
using Android.Speech.Tts;
using Android.Util;
using Application = Android.App.Application;

// MAUI Essentials ships its own `TextToSpeech` (Microsoft.Maui.Media) and the implicit usings put it
// in scope, so the bare name is ambiguous in this file. The alias is not cosmetic — without it the
// Android branch does not compile at all, and nothing but an Android build reveals that.
using AndroidTts = Android.Speech.Tts.TextToSpeech;
#elif WINDOWS
using System.Speech.Synthesis;
#endif

namespace ChemCalculationAndManagementApp.Services.Tts
{
    /// <summary>
    /// The device's own voice: Android <c>TextToSpeech</c>, Windows SAPI via
    /// <c>System.Speech.Synthesis</c>.
    ///
    /// This is the backend that always exists. It needs no download, no model file and no native
    /// library of our own, which makes it the right default and the right fallback — the only TTS
    /// that works on a phone that has never been online.
    ///
    /// The trade is quality and control: the voice is whatever the OS ships, it differs per device,
    /// and none of it is tunable. That is exactly what the sherpa backend is for.
    ///
    /// Both platforms own their own playback, so the "await playback" contract costs nothing here.
    /// </summary>
    public sealed class PlatformTtsService : ITtsService
#if ANDROID
        , IDisposable
#endif
    {
        public string BackendName => "Platform";

        // ------------------------------------------------------------------------------------
        // Unsupported targets: a described failure, never a silent no-op.
        //
        // The test project compiles this file under plain net9.0 (see the Tests csproj), and iOS
        // and Mac Catalyst are build targets for the app. On those, IsAvailable is false and the
        // router will not dispatch here — but SpeakAsync still has to say something useful if it
        // is called directly, because a silent no-op would look like a UI bug.
        // ------------------------------------------------------------------------------------
#if !ANDROID && !WINDOWS
        public bool IsAvailable => false;

        public Task SpeakAsync(string text, CancellationToken cancellationToken = default) =>
            throw new PlatformNotSupportedException(
                "Platform TTS is implemented for Android and Windows only. " +
                "Select the sherpa backend on this platform, or run a supported target.");

        public Task StopAsync() => Task.CompletedTask;
#endif

        // ====================================================================================
        // Android
        // ====================================================================================
#if ANDROID

        /// <summary>
        /// Kept below <c>AndroidTts.MaxSpeechInputLength</c> rather than at it. The limit is the
        /// engine's own accounting of what it will accept, and exceeding it is not an error — the
        /// utterance is truncated silently, which reads as the app losing the end of the answer.
        /// </summary>
        private const int SpeechSafetyMargin = 64;
        private readonly object _sync = new();
        private AndroidTts? _tts;
        private Task<bool>? _initTask;
        private TaskCompletionSource<bool>? _utteranceDone;

        /// <summary>
        /// Android's TTS engine initialises asynchronously, and <c>Speak</c> before it is ready is
        /// silently dropped rather than queued. So initialisation is awaited, and the result is
        /// cached: <c>_initTask</c> is a <see cref="Task{TResult}"/> rather than a bool precisely so
        /// that concurrent callers await the same initialisation instead of racing to create engines.
        /// </summary>
        public bool IsAvailable
        {
            get
            {
                lock (_sync)
                {
                    return _tts is not null && _initTask is { IsCompletedSuccessfully: true } t && t.Result;
                }
            }
        }

        public async Task SpeakAsync(string text, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var ready = await EnsureInitialisedAsync().ConfigureAwait(false);
            if (!ready)
            {
                throw new InvalidOperationException(
                    "The Android text-to-speech engine could not be initialised. " +
                    "No TTS engine may be installed on this device.");
            }

            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_sync)
            {
                _utteranceDone = done;
            }

            using var registration = cancellationToken.Register(() =>
            {
                Stop();
                done.TrySetCanceled(cancellationToken);
            });

            // The engine refuses more than MaxSpeechInputLength characters and says nothing when it
            // does — the answer just stops mid-sentence. So the text is cut into pieces it will
            // accept, at sentence boundaries. The margin is not paranoia: the documented limit is a
            // ceiling for the engine's own accounting, and one character over is a silent truncation.
            var budget = Math.Max(1, AndroidTts.MaxSpeechInputLength - SpeechSafetyMargin);
            var chunks = SpeechText.SplitForSpeech(text, budget);

            if (chunks.Count == 0)
            {
                return;
            }

            var listener = new UtteranceListener(done, chunks.Count);

            // Speak is called on the main thread: the engine's callbacks are marshalled there, and
            // calling from a background thread works but makes the ordering of Flush against an
            // in-flight utterance depend on the binder queue.
            MainThread.BeginInvokeOnMainThread(() =>
            {
                AndroidTts? tts;
                lock (_sync)
                {
                    tts = _tts;
                }

                if (tts is null)
                {
                    done.TrySetException(new InvalidOperationException("TTS engine was disposed."));
                    return;
                }

                tts.SetOnUtteranceProgressListener(listener);

                for (var i = 0; i < chunks.Count; i++)
                {
                    // Flush on the first chunk only. Flushing every chunk would have each one cut off
                    // the previous, which for a split answer means hearing only the last sentence —
                    // and queueing every chunk would read the whole conversation one answer behind the
                    // user. So: replace whatever was speaking, then let the rest follow it.
                    var mode = i == 0 ? QueueMode.Flush : QueueMode.Add;
                    var result = tts.Speak(chunks[i], mode, null, $"tts-utterance-{i}");

                    if (result == OperationResult.Error)
                    {
                        done.TrySetException(new InvalidOperationException(
                            $"The TTS engine rejected utterance {i + 1} of {chunks.Count}."));
                        return;
                    }
                }
            });

            await done.Task.ConfigureAwait(false);
        }

        public Task StopAsync()
        {
            Stop();
            return Task.CompletedTask;
        }

        private void Stop()
        {
            TaskCompletionSource<bool>? pending;
            lock (_sync)
            {
                pending = _utteranceDone;
                _utteranceDone = null;
            }

            try
            {
                _tts?.Stop();
            }
            catch (Exception ex)
            {
                // Stop is called from teardown; a throw here would mask the real reason for teardown.
                Log.Debug(nameof(PlatformTtsService), $"Stop failed: {ex.Message}");
            }

            // Cancelling an utterance must not surface as a failure to the caller that asked for it.
            pending?.TrySetCanceled();
        }

        private Task<bool> EnsureInitialisedAsync()
        {
            lock (_sync)
            {
                if (_initTask is not null)
                {
                    return _initTask;
                }

                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var listener = new InitListener(tcs);

                // The constructor must run on the main thread; the engine binds to the app's Looper.
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    try
                    {
                        var engine = new AndroidTts(Application.Context, listener);
                        lock (_sync)
                        {
                            _tts = engine;
                        }
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetResult(false);
                        Log.Debug(nameof(PlatformTtsService), $"TTS construction failed: {ex.Message}");
                    }
                });

                _initTask = tcs.Task;
                return _initTask;
            }
        }

        public void Dispose()
        {
            AndroidTts? engine;
            lock (_sync)
            {
                engine = _tts;
                _tts = null;
            }

            try
            {
                engine?.Stop();
                engine?.Shutdown();
                engine?.Dispose();
            }
            catch (Exception ex)
            {
                Log.Debug(nameof(PlatformTtsService), $"Dispose failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Bridges Android's init callback to a Task. Kept as its own Java peer so the service class
        /// itself is not a Java object — the service is built by DI, possibly off the main thread,
        /// and a Java peer created there would bind to the wrong Looper.
        /// </summary>
        private sealed class InitListener : Java.Lang.Object, AndroidTts.IOnInitListener
        {
            private readonly TaskCompletionSource<bool> _tcs;

            public InitListener(TaskCompletionSource<bool> tcs) => _tcs = tcs;

            /// <summary>
            /// One parameter, not two: Android's <c>OnInitListener.onInit</c> receives only the status.
            /// The engine is not passed back — the caller keeps the reference it constructed, which is
            /// also why this callback can be a bare Java peer with no state beyond the Task.
            /// </summary>
            public void OnInit(OperationResult status) =>
                _tcs.TrySetResult(status == OperationResult.Success);
        }

        /// <summary>
        /// Bridges utterance completion to a Task, for however many utterances the text was split
        /// into. Every abstract member is overridden: the base class throws for the ones left alone,
        /// and an exception on a binder thread would be swallowed into a log nobody reads.
        ///
        /// The count matters because a split answer completes several times, and returning on the
        /// first <c>OnDone</c> would report "finished speaking" while most of the answer is still
        /// being read.
        /// </summary>
        private sealed class UtteranceListener : UtteranceProgressListener
        {
            private readonly TaskCompletionSource<bool> _tcs;
            private int _remaining;

            public UtteranceListener(TaskCompletionSource<bool> tcs, int expectedUtterances)
            {
                _tcs = tcs;
                _remaining = expectedUtterances;
            }

            public override void OnStart(string? utteranceId) { }

            public override void OnDone(string? utteranceId)
            {
                if (Interlocked.Decrement(ref _remaining) <= 0)
                {
                    _tcs.TrySetResult(true);
                }
            }

            public override void OnError(string? utteranceId) =>
                _tcs.TrySetException(
                    new InvalidOperationException($"The TTS engine failed on utterance '{utteranceId}'."));
        }
#endif

        // ====================================================================================
        // Windows
        // ====================================================================================
#if WINDOWS
        private readonly object _sync = new();
        private SpeechSynthesizer? _synth;

        /// <summary>
        /// SAPI is synchronous and always present on Windows, so "available" is simply "the
        /// synthesizer was constructed and has at least one installed voice".
        ///
        /// The voice check matters: Windows Server images and stripped installs ship SAPI with no
        /// voices, where <c>Speak</c> does nothing and reports no error. Reporting unavailable is the
        /// only way the router can fall back to something that works.
        /// </summary>
        public bool IsAvailable
        {
            get
            {
                try
                {
                    return GetSynthesizer().GetInstalledVoices().Count > 0;
                }
                catch
                {
                    return false;
                }
            }
        }

        public async Task SpeakAsync(string text, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var synth = GetSynthesizer();
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            void OnCompleted(object? sender, SpeakCompletedEventArgs e) =>
                done.TrySetResult(true);

            synth.SpeakCompleted += OnCompleted;
            try
            {
                using var registration = cancellationToken.Register(() =>
                {
                    try
                    {
                        synth.SpeakAsyncCancelAll();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[PlatformTts] cancel failed: {ex.Message}");
                    }

                    done.TrySetCanceled(cancellationToken);
                });

                // SpeakAsync returns immediately; SpeakCompleted fires on a SAPI thread when the
                // audio has actually finished, which is what the contract promises.
                synth.SpeakAsync(text);
                await done.Task.ConfigureAwait(false);
            }
            finally
            {
                synth.SpeakCompleted -= OnCompleted;
            }
        }

        public Task StopAsync()
        {
            try
            {
                _synth?.SpeakAsyncCancelAll();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[PlatformTts] stop failed: {ex.Message}");
            }

            return Task.CompletedTask;
        }

        private SpeechSynthesizer GetSynthesizer()
        {
            lock (_sync)
            {
                return _synth ??= new SpeechSynthesizer();
            }
        }
#endif
    }
}
