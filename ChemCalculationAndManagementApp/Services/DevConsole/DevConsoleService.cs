#if DEV_CONSOLE
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services.Asr;
using ChemCalculationAndManagementApp.Services.Llm.Agent;
using ChemCalculationAndManagementApp.Services.Retrieval;
using ChemCalculationAndManagementApp.Services.Transcription;
using ChemCalculationAndManagementApp.Services.Tts;
using ChemCalculationAndManagementApp.ViewModels;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

// Aliased rather than imported. A plain `using ChemCalculationAndManagementApp.Services.Llm;` also
// brings that namespace's nested `Models` into scope by simple name, which collides with
// `ChemCalculationAndManagementApp.Models` and would change what the existing
// `Models.PersonalOrganizerRecord` references below resolve to. Aliases add only the names written
// here, so nothing else in this file can shift underneath it.
using LlmGrammarMode = ChemCalculationAndManagementApp.Services.Llm.LlmGrammarOptimization;
using LlmTuning = ChemCalculationAndManagementApp.Services.Llm.LlmRuntimeTuning;
using LocalLlamaService = ChemCalculationAndManagementApp.Services.Llm.LocalLlamaService;
using LocalModelCatalog = ChemCalculationAndManagementApp.Services.Llm.Models.LocalModelCatalog;

namespace ChemCalculationAndManagementApp.Services.DevConsole
{
    /// <summary>
    /// A file-based command channel for on-device verification, compiled only when
    /// <c>-p:DevConsoleEnabled=true</c> defines <c>DEV_CONSOLE</c>.
    ///
    /// <b>Why this exists.</b> Driving this app over adb means screenshots, coordinate taps and
    /// <c>uiautomator</c> dumps. That is not just slow (a dump costs ~2.5 s, longer than the agent's
    /// status-line stages last) — it is *lossy*: it can only observe what happens to be painted, so
    /// "the status line never appeared" and "the status line appeared between two samples" are
    /// indistinguishable. Twice during the first device session that ambiguity cost a round of
    /// hypothesis-then-disprove.
    ///
    /// This channel replaces observation of the UI with invocation of the same code the UI invokes,
    /// and reports the result as structured text: stage transitions with timestamps, timings, tool
    /// names, exceptions. It answers "did the agent path run" directly instead of inferring it from
    /// pixels.
    ///
    /// <b>Deliberately gated on a flag, not on <c>DEBUG</c>.</b> Step 9 of the device plan measures
    /// RTF, which is only meaningful on a Release build — so the console has to be able to exist in
    /// Release. Gating on the flag keeps it out of every build that does not ask for it, including
    /// every shipping one.
    ///
    /// <b>Transport.</b> A directory, because it needs no UI, survives app restarts, works with the
    /// screen off, and is readable by <c>adb</c> without <c>run-as</c>:
    ///
    /// <code>
    ///   /sdcard/Documents/devconsole/where.txt    &lt;- resolved root, written at startup
    ///   /sdcard/Documents/devconsole/inbox/*.json &lt;- drop a command here
    ///   /sdcard/Documents/devconsole/outbox/*.json&lt;- result appears here
    ///   /sdcard/Documents/devconsole/done/*.json  &lt;- command moved after execution
    ///   /sdcard/Documents/devconsole/bad/*.json   &lt;- unparsable command, quarantined
    ///   /sdcard/Documents/devconsole/parked/*.json&lt;- ran past the deadline, abandoned
    ///   /sdcard/Documents/devconsole/devconsole.log&lt;- command log, with a 30 s heartbeat
    /// </code>
    ///
    /// A command is <c>{"id":"1","command":"agent","args":{"prompt":"..."}}</c>. Every command is
    /// echoed back with <c>ok</c>, <c>elapsedMs</c>, and either <c>result</c> or <c>error</c>.
    ///
    /// <b>Commands:</b> <c>ping</c>, <c>pages</c>, <c>nav</c>, <c>route</c>, <c>tools</c>,
    /// <c>settings</c>, <c>ui</c>, <c>models</c>, <c>chat</c>, <c>transcribe</c>, <c>asr</c>,
    /// <c>agent</c>, <c>org</c>, <c>books</c>, <c>tts</c>.
    ///
    /// <b>The invariant that matters:</b> a command file must always leave the inbox. One that stays
    /// is re-read on every poll — one parse, one log line, per interval, forever — which buries every
    /// command pushed after it. So nothing here may throw out of the per-file handler, and archiving
    /// falls back to deleting.
    ///
    /// <b>The second invariant, learned the hard way:</b> the loop must also leave the inbox even
    /// when a command never returns. Awaiting <c>ProcessAsync</c> directly made the console
    /// fail-*stop* — one blocked send path wedged it indefinitely while it still looked installed,
    /// still answered nothing, and consumed no CPU. Commands now run under
    /// <see cref="CommandTimeout"/> and are abandoned rather than awaited forever, and the loop
    /// emits a heartbeat so "dead" is distinguishable from "slow".
    /// </summary>
    public sealed class DevConsoleService
    {
        private static readonly JsonSerializerOptions WriteOptions = new()
        {
            WriteIndented = true
        };

        private const long MaxLogBytes = 512 * 1024;

        /// <summary>
        /// How long a single command may run before the console gives up on it and moves on.
        ///
        /// This exists because the loop is otherwise *fail-stop*: <c>ProcessAsync</c> is awaited
        /// directly, so a command whose app code path blocks wedges the console permanently — it
        /// still answers nothing, still holds no CPU, and still looks installed. Measured on
        /// hardware: a <c>chat</c> whose send path blocked in <c>read(2)</c> on a stalled socket
        /// stopped the loop dead for ten minutes; the app stayed responsive to everything else and
        /// the only visible symptom was a spinner. Two commands queued behind it were never read.
        ///
        /// The command is *abandoned, not stopped* — the app code underneath takes no token, so
        /// there is nothing to cancel. That is the point: the console has to survive work it cannot
        /// control.
        ///
        /// ⚠ **Raised from 4 to 12 minutes on 2026-09-30, because the old value was itself a lying
        /// diagnostic.** The 4-minute figure assumed a legitimate <c>chat</c> takes ~10 s, which was
        /// never true on this device: measured, a short answer takes 44–62 s and a 300-word one takes
        /// 5.5 minutes, because prefill alone costs ~600 ms per prompt token on the 1.1 GB model. So
        /// the deadline abandoned commands that were working perfectly — three in a single session —
        /// and its timeout reply is indistinguishable from a real hang. **A deadline must exceed the
        /// longest *successful* operation, or it manufactures failures.**
        ///
        /// Abandoned work is not lost: it keeps running and its result still lands in
        /// <c>outbox/&lt;id&gt;.json</c>. That is why a long run must be judged by that file and by the
        /// crash buffer, never by the command's own <c>ok</c> field.
        /// </summary>
        private static readonly TimeSpan CommandTimeout = TimeSpan.FromMinutes(12);

        /// <summary>
        /// How often the loop proves it is still running. A blocked loop writes nothing, so the
        /// absence of a heartbeat is the signal — the log's last line being a heartbeat means the
        /// console is alive, and a log that stops is a console that stopped. Without this, "the
        /// console ignored me" and "the console is dead" look identical from the PC side.
        /// </summary>
        private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(30);

        private readonly IServiceProvider _services;
        private readonly ISettingsService _settings;
        private CancellationTokenSource? _cts;
        private string _root = string.Empty;

        /// <summary>
        /// Serialises log writes. There is more than one writer — the poll loop and the heartbeat
        /// task — and <see cref="Log"/> can rewrite the whole file when it rotates, so an
        /// unsynchronised append can lose a rotation's worth of history.
        /// </summary>
        private readonly object _logGate = new();

        public DevConsoleService(IServiceProvider services, ISettingsService settings)
        {
            _services = services;
            _settings = settings;
        }

        public string Root => _root;

        /// <summary>
        /// Starts the poll loop. Safe to call once; a second call is a no-op.
        /// </summary>
        public void Start()
        {
            if (_cts is not null)
            {
                return;
            }

            _root = ResolveRoot();
            Directory.CreateDirectory(Inbox);
            Directory.CreateDirectory(Outbox);
            Directory.CreateDirectory(Done);
            Directory.CreateDirectory(Bad);
            Directory.CreateDirectory(Parked);

            // A file rather than a log line: the PC side has no other way to learn which of the
            // candidate roots was actually used, and guessing wrong looks like "the app ignored me".
            File.WriteAllText(
                Path.Combine(_root, "where.txt"),
                $"{_root}\nstarted={DateTimeOffset.Now:O}\n");

            _cts = new CancellationTokenSource();
            _ = Task.Run(() => PollLoopAsync(_cts.Token));

            // A separate task on purpose. The heartbeat used to be written by the poll loop itself,
            // so it stopped beating for exactly as long as a command was running — and a full
            // `chat` takes ~8 minutes against a 4-minute command deadline, so the loop was still
            // blocked when the PC side asked. `health` then called a perfectly healthy process
            // WEDGED, and the preflight it guards aborted a whole run. A liveness signal that shares
            // a thread with the work it reports on is not a liveness signal.
            _ = Task.Run(() => HeartbeatLoopAsync(_cts.Token));

            Log($"DevConsole started at {_root}");
        }

        public void Stop()
        {
            _cts?.Cancel();
            _cts = null;
        }

        private string Inbox => Path.Combine(_root, "inbox");

        private string Outbox => Path.Combine(_root, "outbox");

        private string Done => Path.Combine(_root, "done");

        /// <summary>
        /// Commands that could not even be parsed. They are quarantined rather than left in the
        /// inbox, because a file that stays in the inbox is retried every poll interval forever —
        /// which fills the log with one exception per 400 ms and hides every later command behind it.
        /// </summary>
        private string Bad => Path.Combine(_root, "bad");

        /// <summary>
        /// Commands that were read and dispatched but never finished inside
        /// <see cref="CommandTimeout"/>. They are moved here rather than deleted so the command that
        /// wedged the app is still available to look at afterwards — the inbox file is the only
        /// record of what was asked, and it is needed precisely in the case where the answer never
        /// arrived.
        /// </summary>
        private string Parked => Path.Combine(_root, "parked");

        private string LogPath => Path.Combine(_root, "devconsole.log");

        /// <summary>
        /// Public Documents when it is writable, app-private storage otherwise.
        ///
        /// Documents first because it is the whole point — <c>adb push</c> can reach it on a
        /// non-rooted device. The app holds MANAGE_EXTERNAL_STORAGE, so it normally works; the
        /// fallback exists so the console degrades to "reachable via run-as" rather than to nothing.
        /// </summary>
        private static string ResolveRoot()
        {
            try
            {
                var publicDocuments = Android.OS.Environment
                    .GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDocuments)
                    ?.AbsolutePath;

                if (!string.IsNullOrWhiteSpace(publicDocuments))
                {
                    var candidate = Path.Combine(publicDocuments, "devconsole");
                    Directory.CreateDirectory(candidate);

                    // Prove it is writable rather than trusting the path to be.
                    var probe = Path.Combine(candidate, ".probe");
                    File.WriteAllText(probe, "ok");
                    File.Delete(probe);
                    return candidate;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DevConsole] Public Documents unusable: {ex.Message}");
            }

            var fallback = Path.Combine(FileSystem.AppDataDirectory, "devconsole");
            Directory.CreateDirectory(fallback);
            return fallback;
        }

        private async Task PollLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    // Ordered so a batch of commands runs in the order it was pushed.
                    foreach (var file in Directory.GetFiles(Inbox, "*.json").OrderBy(f => f, StringComparer.Ordinal))
                    {
                        await ProcessWithTimeoutAsync(file, token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // The loop must outlive any single failure — a console that dies on the first
                    // bad command is worse than no console, because it looks like a crash.
                    //
                    // Logging itself must not be able to kill the loop, though: if this throws, the
                    // exception escapes the catch and the whole task faults silently, which is the
                    // one failure mode that leaves no trace anywhere.
                    TryLog($"poll error: {ex}");
                }

                try
                {
                    await Task.Delay(400, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Writes the liveness marker on its own schedule, independent of command processing.
        ///
        /// This is the signal <c>devc.py health</c> ages, and it is the only one that distinguishes
        /// "the console is dead" from "the console is busy": on a wedged loop, <c>pidof</c> is alive,
        /// the activity is resumed, and logcat is clean. That property only holds if the marker keeps
        /// being written while a command runs — which is exactly what it failed to do before.
        /// </summary>
        private async Task HeartbeatLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(HeartbeatInterval, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                TryLog($"heartbeat inbox={SafeCount(Inbox)}");
            }
        }

        /// <summary>
        /// Runs one command with a deadline. See <see cref="CommandTimeout"/> for why.
        ///
        /// On expiry the PC side is answered with a <c>Timeout</c> error so it stops waiting, and the
        /// command file is moved out of the inbox so it is not retried forever. The abandoned task
        /// is deliberately not awaited again — that would reintroduce exactly the block this exists
        /// to prevent — and not observed either, because <c>ProcessAsync</c> already converts its own
        /// failures into an outbox reply rather than letting them escape.
        /// </summary>
        private async Task ProcessWithTimeoutAsync(string path, CancellationToken token)
        {
            var work = ProcessAsync(path, token);

            var finished = await Task.WhenAny(work, Task.Delay(CommandTimeout, token)).ConfigureAwait(false);
            if (finished == work)
            {
                // Already fault-free by construction, but awaiting keeps the result observed.
                await work.ConfigureAwait(false);
                return;
            }

            var id = SanitizeId(Path.GetFileNameWithoutExtension(path));
            TryLog($"command {Path.GetFileName(path)} exceeded {CommandTimeout.TotalMinutes:0} min; abandoned");

            try
            {
                var timeoutResult = new JsonObject
                {
                    ["id"] = id,
                    ["command"] = string.Empty,
                    ["ok"] = false,
                    ["error"] = $"Timeout: the command did not finish within {CommandTimeout.TotalMinutes:0} minutes. "
                                + "The app code it invoked is still running or blocked on a background thread; "
                                + "the console has moved on. Check whether the app is stuck before trusting "
                                + "anything else it reports.",
                    ["finishedAt"] = DateTimeOffset.Now.ToString("O")
                };

                await File.WriteAllTextAsync(
                    Path.Combine(Outbox, $"{id}.json"),
                    timeoutResult.ToJsonString(WriteOptions),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                TryLog($"could not write timeout reply for {id}: {ex.Message}");
            }

            Archive(Parked, path);
        }

        /// <summary>Best-effort logging for the poll loop, which must never die of a log failure.</summary>
        private void TryLog(string message)
        {
            try
            {
                Log(message);
            }
            catch
            {
                // Nothing useful left to do: the log is the last-resort channel.
            }
        }

        private static int SafeCount(string directory)
        {
            try
            {
                return Directory.GetFiles(directory, "*.json").Length;
            }
            catch
            {
                return -1;
            }
        }

        private async Task ProcessAsync(string path, CancellationToken token)
        {
            var fileName = Path.GetFileName(path);

            // The filename is the correlation id the PC side is waiting on, so it is known even
            // when the body is garbage — a malformed file can still be answered instead of timing out.
            var fallbackId = SanitizeId(Path.GetFileNameWithoutExtension(path));

            string raw;
            try
            {
                raw = await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Unreadable is a transport problem, not a command problem. Quarantine so the loop
                // is not held hostage, but do not pretend a command ran.
                Log($"unreadable command {fileName}: {ex.Message}");
                Archive(Bad, path);
                return;
            }

            JsonObject? request = null;
            string? parseError = null;
            try
            {
                request = JsonNode.Parse(raw) as JsonObject;
                if (request is null && !string.IsNullOrWhiteSpace(raw))
                {
                    parseError = "Body is valid JSON but not a JSON object.";
                }
            }
            catch (Exception ex)
            {
                parseError = ex.GetType().Name + ": " + ex.Message;
            }

            if (parseError is not null)
            {
                Log($"malformed command {fileName}: {parseError}");
                var badResult = new JsonObject
                {
                    ["id"] = fallbackId,
                    ["command"] = string.Empty,
                    ["ok"] = false,
                    ["error"] = "MalformedCommand: " + parseError,
                    ["raw"] = raw.Length > 400 ? raw[..400] : raw,
                    ["finishedAt"] = DateTimeOffset.Now.ToString("O")
                };
                await File.WriteAllTextAsync(
                    Path.Combine(Outbox, $"{fallbackId}.json"),
                    badResult.ToJsonString(WriteOptions),
                    token).ConfigureAwait(false);
                Archive(Bad, path);
                return;
            }

            var id = SanitizeId(request!["id"]?.GetValue<string>() ?? fallbackId);
            var command = request!["command"]?.GetValue<string>() ?? string.Empty;
            var args = request!["args"] as JsonObject;

            var result = new JsonObject
            {
                ["id"] = id,
                ["command"] = command,
                ["startedAt"] = DateTimeOffset.Now.ToString("O")
            };

            var sw = Stopwatch.StartNew();
            try
            {
                result["result"] = await ExecuteAsync(command, args, token).ConfigureAwait(false);
                result["ok"] = true;
            }
            catch (Exception ex)
            {
                result["ok"] = false;
                result["error"] = ex.GetType().Name + ": " + ex.Message;
                result["stack"] = ex.ToString();
            }

            sw.Stop();
            result["elapsedMs"] = sw.ElapsedMilliseconds;
            result["finishedAt"] = DateTimeOffset.Now.ToString("O");

            var outPath = Path.Combine(Outbox, $"{id}.json");
            await File.WriteAllTextAsync(outPath, result.ToJsonString(WriteOptions), token).ConfigureAwait(false);

            Archive(Done, path);

            Log($"{command} -> {(result["ok"]!.GetValue<bool>() ? "ok" : "FAIL")} in {sw.ElapsedMilliseconds} ms");
        }

        /// <summary>
        /// Keeps an id usable as a filename. The PC side controls this string, and an id containing
        /// a separator or ".." would otherwise let a command choose where its own reply is written.
        /// </summary>
        private static string SanitizeId(string id)
        {
            var cleaned = new string(id.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray());
            cleaned = cleaned.Replace("..", "_").Trim();
            return string.IsNullOrEmpty(cleaned) ? "unnamed" : cleaned;
        }

        /// <summary>
        /// Moves a processed command out of the inbox.
        ///
        /// The contract is that the file <b>leaves the inbox</b>. Archiving is the normal way, but it
        /// is not the point — a file left behind is re-read on every poll, so it produces one log line
        /// and one wasted parse per interval forever, and it buries every command pushed after it.
        /// (Measured: a single unarchivable file produced 250 KB of log in minutes.) So if the move
        /// fails for any reason — a missing directory, a permission change — the file is deleted
        /// instead. Losing a quarantined bad command is strictly better than wedging the channel.
        /// </summary>
        private void Archive(string directory, string path)
        {
            try
            {
                Directory.CreateDirectory(directory);
                File.Move(path, Path.Combine(directory, Path.GetFileName(path)), overwrite: true);
                return;
            }
            catch (Exception ex)
            {
                Log($"could not archive {path} to {directory}: {ex.Message}");
            }

            try
            {
                File.Delete(path);
                Log($"deleted unarchivable command {Path.GetFileName(path)}");
            }
            catch (Exception ex)
            {
                // Nothing further can be done here, but this line is the only warning that the
                // channel is about to start spinning on this file.
                Log($"INBOX WEDGED: {path} could not be archived or deleted: {ex.Message}");
            }
        }

        private async Task<JsonNode?> ExecuteAsync(string command, JsonObject? args, CancellationToken token)
        {
            switch (command)
            {
                case "ping":
                    return Ping();

                case "pages":
                    return await MainThread.InvokeOnMainThreadAsync(Pages);

                case "nav":
                    return await NavigateAsync(args?["route"]?.GetValue<string>());

                case "route":
                    return Route(args?["text"]?.GetValue<string>());

                case "tools":
                    return Tools();

                case "settings":
                    return Settings(args);

                case "ui":
                    return await MainThread.InvokeOnMainThreadAsync(UiDump);

                case "models":
                    return await ModelsAsync();

                case "chat":
                    return await ChatAsync(args, token);

                case "transcribe":
                    return await TranscribeAsync(args, token);

                case "asr":
                    return AsrPaths();

                case "agent":
                    return await RunAgentAsync(args, token);

                case "llm":
                    return Llm(args);

                case "llmprobe":
                    return await LlmProbeAsync(token);

                case "bench":
                    return await BenchAsync(args, token);

                case "org":
                    return await OrganizerAsync(args, token);

                case "seed":
                    return await SeedAsync(args, token);

                case "books":
                    return Books(args);

                case "tts":
                    return await TtsAsync(args, token);

                default:
                    throw new InvalidOperationException(
                        $"Unknown command '{command}'. Known: ping, pages, nav, route, tools, agent, "
                        + "llm, llmprobe, org, seed, books, tts, models, chat, transcribe, asr.");
            }
        }

        /// <summary>Build, device and settings facts — the context every other result is read in.</summary>
        private JsonNode Ping()
        {
            var agent = _services.GetService(typeof(LocalAgentService)) as LocalAgentService;

            return new JsonObject
            {
                ["device"] = new JsonObject
                {
                    ["model"] = DeviceInfo.Model,
                    ["android"] = DeviceInfo.VersionString,
                    ["platform"] = DeviceInfo.Platform.ToString(),
                    ["abi"] = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString()
                },
                ["build"] = new JsonObject
                {
                    ["devConsole"] = true,
                    ["localLlm"] = LocalLlmCompiled,
                    ["whisperNet"] = WhisperNetCompiled,
                    ["sherpaTts"] = SherpaCompiled
                },
                ["settings"] = SettingsSnapshot(),
                ["agent"] = new JsonObject
                {
                    ["supportsToolCalling"] = agent?.SupportsToolCalling,
                    ["toolCount"] = agent?.Registry.Tools.Count,
                    ["schemaTokensEstimate"] = agent?.Registry.EstimateSchemaTokens()
                },
                ["consoleRoot"] = _root,
                // Exposed because the local Whisper/LLM models live under the app-private data directory,
                // and a setting like LocalWhisperModelPath needs an absolute path that cannot be guessed
                // from outside the app.
                ["appDataDirectory"] = FileSystem.AppDataDirectory
            };
        }

        /// <summary>
        /// The settings the device-verification plan actually changes between steps. One snapshot
        /// shared by <c>ping</c> and <c>settings</c>, so the two can never disagree.
        ///
        /// <c>LastCloudModelId</c> is here because it is the one that is easy to forget and whose
        /// absence is not obvious: with no model id the agent throws
        /// <c>LlmBackendUnavailableException</c> only at the moment it tries to generate, which reads
        /// like a broken agent rather than an unset setting.
        /// </summary>
        private JsonObject SettingsSnapshot() => new()
        {
            ["AiProvider"] = _settings.AiProvider,
            ["LlmProvider"] = _settings.LlmProvider,
            ["AgentLlmProvider"] = _settings.AgentLlmProvider,
            ["LastCloudModelId"] = _settings.LastCloudModelId,
            ["LocalLlmModelId"] = _settings.LocalLlmModelId,
            ["LocalLlmFallbackToCloud"] = _settings.LocalLlmFallbackToCloud,
            ["TranscriptionProvider"] = _settings.TranscriptionProvider,
            ["LocalWhisperEngine"] = _settings.LocalWhisperEngine,
            ["LocalWhisperModelPath"] = _settings.LocalWhisperModelPath,
            ["LocalWhisperFallbackToChutes"] = _settings.LocalWhisperFallbackToChutes,
            ["TranscriptionLanguage"] = _settings.TranscriptionLanguage,
            ["TranscriptionMultimodalModel"] = _settings.TranscriptionMultimodalModel,
            ["TtsBackend"] = _settings.TtsBackend,
            ["TtsAutoSpeak"] = _settings.TtsAutoSpeak,
            ["TtsModelDirectory"] = _settings.TtsModelDirectory,
            ["TtsSpeed"] = _settings.TtsSpeed,
            ["TtsSpeakerId"] = _settings.TtsSpeakerId,
            ["ChutesKeyPresent"] = !string.IsNullOrWhiteSpace(_settings.ChutesApiKey)
        };

        /// <summary>
        /// Reads settings, and writes the ones the plan needs.
        ///
        /// Writes go through <see cref="ISettingsService"/>, which is exactly what the Settings page
        /// uses — so the observable effect is identical to a tap, which is the whole point of the
        /// console. Keys are matched by name rather than by reflection so that a typo is reported
        /// instead of silently doing nothing.
        /// </summary>
        private JsonNode Settings(JsonObject? args)
        {
            var applied = new JsonObject();
            var set = args?["set"] as JsonObject;

            if (set is not null)
            {
                foreach (var pair in set)
                {
                    var value = pair.Value?.GetValue<string>() ?? string.Empty;
                    applied[pair.Key] = TryApplySetting(pair.Key, value)
                        ? "set"
                        : "NOT SET — unknown or read-only key";
                }
            }

            return new JsonObject
            {
                ["applied"] = applied,
                ["settings"] = SettingsSnapshot()
            };
        }

        private bool TryApplySetting(string key, string value)
        {
            switch (key)
            {
                case "AiProvider": _settings.AiProvider = value; return true;
                case "LlmProvider": _settings.LlmProvider = value; return true;
                case "AgentLlmProvider": _settings.AgentLlmProvider = value; return true;
                case "LastCloudModelId": _settings.LastCloudModelId = value; return true;
                case "LocalLlmModelId": _settings.LocalLlmModelId = value; return true;
                case "LocalLlmFallbackToCloud": _settings.LocalLlmFallbackToCloud = ParseBool(value); return true;
                case "TranscriptionProvider": _settings.TranscriptionProvider = value; return true;
                case "TranscriptionMultimodalModel": _settings.TranscriptionMultimodalModel = value; return true;
                case "TranscriptionLanguage": _settings.TranscriptionLanguage = value; return true;
                case "LocalWhisperEngine": _settings.LocalWhisperEngine = value; return true;
                case "LocalWhisperModelPath": _settings.LocalWhisperModelPath = value; return true;
                case "LocalWhisperFallbackToChutes": _settings.LocalWhisperFallbackToChutes = ParseBool(value); return true;
                case "TtsBackend": _settings.TtsBackend = value; return true;
                case "TtsAutoSpeak": _settings.TtsAutoSpeak = ParseBool(value); return true;
                case "TtsModelDirectory": _settings.TtsModelDirectory = value; return true;
                case "TtsSpeed": _settings.TtsSpeed = ParseDouble(value); return true;
                case "TtsSpeakerId": _settings.TtsSpeakerId = ParseInt(value); return true;
                default: return false;
            }
        }

        /// <summary>
        /// Dumps the text actually present in the current page's visual tree.
        ///
        /// This is the honest replacement for a screenshot. It reads the same values the renderer
        /// binds to, so "the status line never appeared" becomes a fact about <c>Text</c> and
        /// <c>IsVisible</c> rather than about pixels — and unlike a screenshot it still works when the
        /// screen is asleep, which photographs as pure black and reads as "the app rendered nothing".
        /// </summary>
        private JsonNode UiDump()
        {
            var page = Shell.Current?.CurrentPage;
            if (page is null)
            {
                return new JsonObject { ["page"] = null, ["note"] = "Shell.Current.CurrentPage is null" };
            }

            var elements = SnapshotLabels();

            return new JsonObject
            {
                ["pageType"] = page.GetType().Name,
                ["title"] = page.Title,
                ["elementCount"] = elements.Count,
                ["elements"] = elements
            };
        }

        /// <summary>
        /// Every visible text-bearing element on the current page. A bound <c>Label.Text</c> holds the
        /// binding's current value, so an empty one means the binding is not delivering — which is
        /// exactly the failure a screenshot cannot distinguish from "the label was never there".
        /// </summary>
        private JsonArray SnapshotLabels()
        {
            var into = new JsonArray();
            var page = Shell.Current?.CurrentPage;
            if (page is not null)
            {
                WalkVisualTree(page, into, 0);
            }

            return into;
        }

        private static void WalkVisualTree(IVisualTreeElement node, JsonArray into, int depth)
        {
            // Depth-capped so a pathological tree cannot hang the console.
            if (depth > 60)
            {
                return;
            }

            var described = Describe(node);
            if (described is not null)
            {
                into.Add(described);
            }

            foreach (var child in node.GetVisualChildren())
            {
                WalkVisualTree(child, into, depth + 1);
            }
        }

        private static JsonObject? Describe(IVisualTreeElement node)
        {
            switch (node)
            {
                case Label label when !string.IsNullOrEmpty(label.Text):
                    return new JsonObject
                    {
                        ["kind"] = "Label",
                        ["text"] = label.Text,
                        ["isVisible"] = label.IsVisible,
                        ["opacity"] = label.Opacity
                    };

                case Button button when !string.IsNullOrEmpty(button.Text):
                    return new JsonObject
                    {
                        ["kind"] = "Button",
                        ["text"] = button.Text,
                        ["isVisible"] = button.IsVisible,
                        ["isEnabled"] = button.IsEnabled
                    };

                case Entry entry:
                    return new JsonObject
                    {
                        ["kind"] = "Entry",
                        ["text"] = entry.Text,
                        ["placeholder"] = entry.Placeholder,
                        ["isVisible"] = entry.IsVisible
                    };

                default:
                    return null;
            }
        }

        /// <summary>
        /// The live model list for the configured provider.
        ///
        /// Needed because the ids hardcoded as fallbacks in <c>AiModelService</c> go stale — measured
        /// 2026-09-29, <c>meta-llama/Meta-Llama-3.1-70B-Instruct</c> returned
        /// <c>HTTP NotFound: model not found</c>. There is no way to guess a valid id, and the public
        /// catalogue endpoint needs a key, so the only trustworthy source is the app's own fetch.
        /// </summary>
        private async Task<JsonNode> ModelsAsync()
        {
            var service = _services.GetService(typeof(AiModelService)) as AiModelService;
            if (service is null)
            {
                return new JsonObject { ["error"] = "AiModelService is not resolvable from the container" };
            }

            var models = await service.GetModelsForProviderAsync(_settings.AiProvider, forceRefresh: true);

            var array = new JsonArray();
            foreach (var model in models)
            {
                array.Add(new JsonObject
                {
                    ["id"] = model.Id,
                    ["name"] = model.Name,
                    ["provider"] = model.Provider
                });
            }

            return new JsonObject
            {
                ["provider"] = _settings.AiProvider,
                ["count"] = array.Count,
                ["current"] = _settings.LastCloudModelId,
                ["models"] = array
            };
        }

        /// <summary>
        /// Sends a message through <c>ChatViewModel.SendMessage</c> — the real UI path — recording
        /// every <c>AgentStatusText</c> change with a timestamp.
        ///
        /// <b>This is the only instrument that can answer Step 1.</b> The <c>agent</c> command drives
        /// the pipeline directly and therefore cannot say whether the status line was ever set, let
        /// alone whether it reached a label. Recording the property changes answers the first half
        /// exactly, and it is precisely what a screenshot cannot do: a stage that lives 200 ms is
        /// invisible to a 2.5 s accessibility dump, which is how this ambiguity survived an earlier
        /// session in the first place.
        /// </summary>
        private async Task<JsonNode> ChatAsync(JsonObject? args, CancellationToken token)
        {
            var text = args?["text"]?.GetValue<string>() ?? args?["prompt"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return new JsonObject { ["error"] = "args.text is required" };
            }

            var page = Shell.Current?.CurrentPage;
            if (page?.BindingContext is not ChatViewModel vm)
            {
                return new JsonObject
                {
                    ["error"] = $"the current page is {page?.GetType().Name ?? "null"}, not ChatPage — run nav route=ChatPage first"
                };
            }

            var transitions = new List<(long Ms, string Status, bool Visible)>();
            var gate = new object();
            JsonArray? labelsWhileBusy = null;
            var captureRequested = false;
            var sw = Stopwatch.StartNew();

            void OnChanged(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName != nameof(ChatViewModel.AgentStatusText))
                {
                    return;
                }

                var status = vm.AgentStatusText ?? string.Empty;
                var visible = vm.HasAgentStatus;

                lock (gate)
                {
                    transitions.Add((sw.ElapsedMilliseconds, status, visible));
                }

                // Best-effort: grab the visual tree while the status is actually on screen, so the
                // label state is captured rather than inferred. Fire-and-forget on purpose — a
                // blocking marshal from inside a property setter risks deadlock, and a missed
                // capture costs nothing because the transition list is the primary evidence.
                if (visible && !captureRequested)
                {
                    captureRequested = true;
                    MainThread.BeginInvokeOnMainThread(() => labelsWhileBusy ??= SnapshotLabels());
                }
            }

            vm.PropertyChanged += OnChanged;
            try
            {
                await MainThread.InvokeOnMainThreadAsync(() => vm.UserMessage = text);
                await vm.SendMessage();
            }
            catch (Exception ex)
            {
                return new JsonObject
                {
                    ["prompt"] = text,
                    ["error"] = ex.GetType().Name + ": " + ex.Message,
                    ["stack"] = ex.ToString()
                };
            }
            finally
            {
                vm.PropertyChanged -= OnChanged;
                sw.Stop();
            }

            var stages = new JsonArray();
            lock (gate)
            {
                foreach (var (ms, status, visible) in transitions)
                {
                    stages.Add(new JsonObject
                    {
                        ["tMs"] = ms,
                        ["agentStatusText"] = status,
                        ["hasAgentStatus"] = visible
                    });
                }
            }

            var last = vm.Messages.LastOrDefault();

            // The view model clears the status line inside `MainThread.BeginInvokeOnMainThread`, i.e.
            // asynchronously, so reading HasAgentStatus the instant SendMessage returns races the clear
            // and reports a phantom "never cleared". Measured: the same prompt reported
            // clearedAtEnd=false on one run and true on the next, purely from that race. Wait for the
            // line to settle, and report how long it took, rather than publishing the race as a defect.
            var settleSw = Stopwatch.StartNew();
            while (vm.HasAgentStatus && settleSw.ElapsedMilliseconds < 3000)
            {
                await Task.Delay(50, token).ConfigureAwait(false);
            }

            return new JsonObject
            {
                ["prompt"] = text,
                ["statusTransitions"] = stages,
                ["transitionCount"] = stages.Count,
                ["everShowedStatus"] = transitions.Any(t => t.Visible),
                ["clearedAtEnd"] = !vm.HasAgentStatus,
                ["clearSettleMs"] = settleSw.ElapsedMilliseconds,
                ["labelsWhileBusy"] = labelsWhileBusy,
                ["lastMessageRole"] = last?.Role.ToString(),
                ["lastMessageChars"] = last?.Content?.Length ?? 0,
                ["lastMessagePreview"] = last?.Content is { Length: > 0 } content
                    ? (content.Length > 400 ? content[..400] : content)
                    : null,
                ["elapsedMs"] = sw.ElapsedMilliseconds
            };
        }

        /// <summary>
        /// Transcribes an audio file through the same <see cref="ITranscriptionService"/> the UI uses,
        /// so the answer describes the real routing decision (which engine the settings select) rather
        /// than a hand-picked backend.
        ///
        /// This is what makes step 2 answerable without a microphone. The plan says "record a short
        /// phrase", but nobody can speak on demand, and a file with a KNOWN transcript is strictly
        /// better: it turns "it produced some text" into "it produced the right text", and it is what
        /// word-error-rate needs later. Audio is generated on the host by
        /// <c>.workbuddy-ai/device-run/tts-probe</c> and pushed to the device.
        /// </summary>
        private async Task<JsonNode> TranscribeAsync(JsonObject? args, CancellationToken token)
        {
            var path = args?["file"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(path))
            {
                return new JsonObject { ["error"] = "args.file is required (a path on the device)" };
            }

            if (!File.Exists(path))
            {
                return new JsonObject { ["error"] = $"no such file on the device: {path}" };
            }

            var language = args?["language"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(language))
            {
                language = _settings.TranscriptionLanguage;
            }

            var service = _services.GetService(typeof(ITranscriptionService)) as ITranscriptionService;
            if (service is null)
            {
                return new JsonObject { ["error"] = "ITranscriptionService is not resolvable from the container" };
            }

            var bytes = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);

            var sw = Stopwatch.StartNew();
            try
            {
                var text = await service.TranscribeAsync(bytes, language, token).ConfigureAwait(false);
                sw.Stop();

                var seconds = TryReadWavSeconds(bytes);

                return new JsonObject
                {
                    ["file"] = Path.GetFileName(path),
                    ["bytes"] = bytes.Length,
                    ["language"] = language,
                    ["engine"] = _settings.LocalWhisperEngine,
                    ["provider"] = _settings.TranscriptionProvider,
                    ["text"] = text,
                    ["chars"] = text.Length,
                    ["elapsedMs"] = sw.ElapsedMilliseconds,
                    ["audioSeconds"] = seconds,
                    // Real-time factor, the number step 9 is about: < 1 means faster than playback.
                    ["rtf"] = seconds is > 0 ? Math.Round(sw.Elapsed.TotalSeconds / seconds.Value, 3) : null
                };
            }
            catch (Exception ex)
            {
                sw.Stop();

                // The whole point of step 2 is to distinguish "the natives failed to link" from every
                // other failure, so the exception type is reported verbatim rather than summarised.
                return new JsonObject
                {
                    ["file"] = Path.GetFileName(path),
                    ["bytes"] = bytes.Length,
                    ["language"] = language,
                    ["engine"] = _settings.LocalWhisperEngine,
                    ["elapsedMs"] = sw.ElapsedMilliseconds,
                    ["error"] = ex.GetType().Name + ": " + ex.Message,
                    ["stack"] = ex.ToString(),
                    ["isLinkFailure"] = ex is DllNotFoundException or EntryPointNotFoundException
                        || ex.InnerException is DllNotFoundException or EntryPointNotFoundException
                        || (ex.Message?.Contains("UnsatisfiedLinkError", StringComparison.OrdinalIgnoreCase) ?? false)
                };
            }
        }

        /// <summary>
        /// Duration of a RIFF/WAVE file, read from its own <c>fmt </c> chunk.
        ///
        /// Read rather than assumed: assuming 16 kHz mono would silently misreport RTF for any file that
        /// is not, and RTF is the one number in step 9 that must be trustworthy. Returns null when the
        /// file is not a WAV — reporting "not a wav" is better than reporting a made-up duration.
        /// </summary>
        private static double? TryReadWavSeconds(byte[] data)
        {
            if (data.Length < 44
                || data[0] != 'R' || data[1] != 'I' || data[2] != 'F' || data[3] != 'F'
                || data[8] != 'W' || data[9] != 'A' || data[10] != 'V' || data[11] != 'E')
            {
                return null;
            }

            var offset = 12;
            int channels = 0, sampleRate = 0, bitsPerSample = 0;
            long dataBytes = 0;

            while (offset + 8 <= data.Length)
            {
                var chunkId = System.Text.Encoding.ASCII.GetString(data, offset, 4);
                var chunkSize = BitConverter.ToInt32(data, offset + 4);
                var body = offset + 8;

                if (chunkId == "fmt " && body + 16 <= data.Length)
                {
                    channels = BitConverter.ToInt16(data, body + 2);
                    sampleRate = BitConverter.ToInt32(data, body + 4);
                    bitsPerSample = BitConverter.ToInt16(data, body + 14);
                }
                else if (chunkId == "data")
                {
                    // A streamed WAV may declare 0 or a placeholder; fall back to what is actually there.
                    dataBytes = chunkSize > 0 && body + chunkSize <= data.Length
                        ? chunkSize
                        : data.Length - body;
                    break;
                }

                if (chunkSize <= 0)
                {
                    break;
                }

                offset = body + chunkSize + (chunkSize % 2);
            }

            if (channels <= 0 || sampleRate <= 0 || bitsPerSample <= 0 || dataBytes <= 0)
            {
                return null;
            }

            return Math.Round((double)dataBytes / (sampleRate * channels * (bitsPerSample / 8)), 3);
        }

        /// <summary>
        /// The ASR path catalogue, so step 2's two-row check is readable without opening the lab:
        /// <c>whispernet-cpu</c> must be runnable, and <c>whispercpp-android</c> must report a
        /// missing-from-build REASON rather than a failure.
        /// </summary>
        private JsonNode AsrPaths()
        {
            var paths = new JsonArray();
            foreach (var path in AsrPathCatalog.Paths)
            {
                paths.Add(new JsonObject
                {
                    ["id"] = path.Id,
                    ["displayName"] = path.DisplayName,
                    ["engine"] = path.Engine.ToString(),
                    ["status"] = path.Status.ToString(),
                    ["statusText"] = path.StatusText,
                    ["worksOnAndroid"] = path.WorksOnAndroid,
                    ["runnableOnThisPlatform"] = path.IsRunnableOnThisPlatform,
                    ["modelFormat"] = path.ModelFormat,
                    ["supportsStreaming"] = path.SupportsStreaming,
                    ["missingFromBuildReason"] = path.MissingFromBuildReason,
                    ["outstandingWork"] = path.OutstandingWork
                });
            }

            return new JsonObject
            {
                ["count"] = paths.Count,
                ["platform"] = DeviceInfo.Platform.ToString(),
                ["paths"] = paths
            };
        }

        private static bool ParseBool(string value) =>
            value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("1", StringComparison.Ordinal)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase);

        private static int ParseInt(string value) => int.TryParse(value, out var parsed) ? parsed : 0;

        private static double ParseDouble(string value) =>
            double.TryParse(value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : 0d;

        private static bool LocalLlmCompiled =>
#if LLAMA_LOCAL
            true;
#else
            false;
#endif

        private static bool WhisperNetCompiled =>
#if ANDROID
            true;
#else
            true;
#endif

        private static bool SherpaCompiled =>
#if SHERPA_TTS
            true;
#else
            false;
#endif

        /// <summary>
        /// Every shell item Shell actually built, next to every one the XAML declares.
        ///
        /// This exists because two FlyoutItems were declared and did not appear on the device, and
        /// there was no way to tell "Shell dropped it" from "the flyout did not draw it". The two
        /// lists answer that directly.
        /// </summary>
        private JsonNode Pages()
        {
            // Mirrors AppShell.xaml by hand — it is the thing being checked, so it cannot be read
            // from there at runtime. Update this list whenever a FlyoutItem is added or removed,
            // otherwise `declaredButMissing` reports a stale expectation as a defect.
            var declared = new[]
            {
                "MainPage", "AnalysisSelectionPage", "ChatPage",
                "PersonalOrganizerPage", "VoiceToTextPage", "AsrLabPage", "SettingsPage"
            };

            var built = new JsonArray();
            var shell = Shell.Current;
            if (shell is not null)
            {
                foreach (var item in shell.Items)
                {
                    var sections = new JsonArray();
                    foreach (var section in item.Items)
                    {
                        var contents = new JsonArray();
                        foreach (var content in section.Items)
                        {
                            contents.Add(new JsonObject
                            {
                                ["title"] = content.Title,
                                ["route"] = content.Route
                            });
                        }

                        sections.Add(new JsonObject
                        {
                            ["title"] = section.Title,
                            ["route"] = section.Route,
                            ["contents"] = contents
                        });
                    }

                    built.Add(new JsonObject
                    {
                        ["title"] = item.Title,
                        ["route"] = item.Route,
                        ["type"] = item.GetType().Name,
                        ["isVisible"] = item.IsVisible,
                        ["flyoutItemIsVisible"] = item.FlyoutItemIsVisible,
                        ["sections"] = sections
                    });
                }
            }

            var missing = new JsonArray();
            foreach (var route in declared)
            {
                var found = shell?.Items.Any(i =>
                    string.Equals(i.Route, route, StringComparison.OrdinalIgnoreCase)
                    || i.Items.Any(s => s.Items.Any(c => string.Equals(c.Route, route, StringComparison.OrdinalIgnoreCase))));
                if (found != true)
                {
                    missing.Add(route);
                }
            }

            return new JsonObject
            {
                ["declaredInXaml"] = new JsonArray(declared.Select(r => (JsonNode)r!).ToArray()),
                ["builtByShell"] = built,
                ["builtCount"] = built.Count,
                ["declaredButMissing"] = missing
            };
        }

        private async Task<JsonNode?> NavigateAsync(string? route)
        {
            if (string.IsNullOrWhiteSpace(route))
            {
                throw new ArgumentException("args.route is required");
            }

            var outcome = new JsonObject { ["requested"] = route };

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                try
                {
                    await Shell.Current.GoToAsync(route);
                    outcome["ok"] = true;
                    outcome["currentLocation"] = Shell.Current.CurrentState?.Location?.ToString();
                }
                catch (Exception ex)
                {
                    // Construction failures surface here, which is the point: a page that throws on
                    // creation is indistinguishable from a page that is never listed, unless you ask.
                    outcome["ok"] = false;
                    outcome["error"] = ex.GetType().Name + ": " + ex.Message;
                }
            });

            return outcome;
        }

        private static JsonNode Route(string? text) => new JsonObject
        {
            ["text"] = text,
            ["score"] = CommandDetector.Score(text),
            ["looksLikeCommand"] = CommandDetector.LooksLikeCommand(text),
            ["looksLikeMutation"] = CommandDetector.LooksLikeMutation(text)
        };

        private JsonNode Tools()
        {
            var agent = _services.GetService(typeof(LocalAgentService)) as LocalAgentService;
            var tools = new JsonArray();
            if (agent is not null)
            {
                foreach (var tool in agent.Registry.Tools.OrderBy(t => t.Name, StringComparer.Ordinal))
                {
                    tools.Add(new JsonObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description,
                        ["requiresConfirmation"] = tool.RequiresConfirmation,
                        ["schema"] = tool.ParametersJsonSchema
                    });
                }
            }

            return new JsonObject
            {
                ["count"] = tools.Count,
                ["schemaTokensEstimate"] = agent?.Registry.EstimateSchemaTokens(),
                ["tools"] = tools
            };
        }

        /// <summary>
        /// Runs one real agent turn and reports the stages, so "the status line never appeared" can
        /// be answered as "the SelectingTool stage was never reported" or "it was reported and the
        /// UI did not show it" — two different bugs with two different fixes.
        /// </summary>
        private async Task<JsonNode> RunAgentAsync(JsonObject? args, CancellationToken token)
        {
            var prompt = args?["prompt"]?.GetValue<string>()
                ?? throw new ArgumentException("args.prompt is required");

            var agent = _services.GetService(typeof(LocalAgentService)) as LocalAgentService
                ?? throw new InvalidOperationException("LocalAgentService is not resolvable");

            var stages = new JsonArray();
            var sw = Stopwatch.StartNew();

            void OnStage(string text)
            {
                stages.Add(new JsonObject
                {
                    ["tMs"] = sw.ElapsedMilliseconds,
                    ["text"] = text
                });
            }

            var progress = new Progress<AgentStage>(stage =>
            {
                var text = AgentStageText.Describe(stage);
                OnStage(text is null ? $"({stage} — no text shown)" : text);
            });

            var deltas = 0;
            long? firstDeltaMs = null;
            var answer = new System.Text.StringBuilder();

            var run = await agent.RunAsync(
                prompt,
                conversationHistory: null,
                systemPrompt: null,
                progress: progress,
                cancellationToken: token,
                onAnswerDelta: delta =>
                {
                    deltas++;
                    firstDeltaMs ??= sw.ElapsedMilliseconds;
                    answer.Append(delta);
                });

            sw.Stop();

            return new JsonObject
            {
                ["prompt"] = prompt,
                ["status"] = run.Status.ToString(),
                ["usedTools"] = run.UsedTools,
                ["toolName"] = run.ToolName,
                ["diagnostic"] = run.Diagnostic,
                ["answer"] = run.Answer,
                ["streamedDeltaCount"] = deltas,
                ["firstDeltaMs"] = firstDeltaMs,
                ["elapsedMs"] = sw.ElapsedMilliseconds,
                ["stages"] = stages,
                ["proposedDescription"] = run.ProposedDescription
            };
        }

        /// <summary>
        /// Reads and writes the process-local LLM tuning overrides.
        ///
        /// This exists so one build can A/B the knobs that dominate on-device latency, instead of one
        /// ~20-minute build per candidate. They are deliberately not settings: <see cref="ISettingsService"/>
        /// exposes only the provider and the model choice, and these are process-local precisely so a
        /// stale override cannot outlive the session that set it.
        ///
        /// Changing <c>threads</c> or <c>contextSize</c> does not affect an already-created context —
        /// llama.cpp reads both when the context is built — so the next inference reloads the model.
        /// That is visible as a slow first call, and <c>reloadKey</c> is what the service keys its
        /// cache on.
        /// </summary>
        private JsonNode Llm(JsonObject? args)
        {
            var applied = new JsonArray();

            if (args?["reset"] is JsonValue resetNode && resetNode.TryGetValue(out bool reset) && reset)
            {
                LlmTuning.Reset();
                applied.Add("reset");
            }

            var grammarMode = args?["grammarMode"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(grammarMode))
            {
                if (!Enum.TryParse<LlmGrammarMode>(grammarMode, ignoreCase: true, out var parsed))
                {
                    throw new ArgumentException(
                        $"Unknown grammarMode '{grammarMode}'. Known: "
                        + string.Join(", ", Enum.GetNames<LlmGrammarMode>()) + ".");
                }

                LlmTuning.GrammarOptimization = parsed;
                applied.Add($"grammarMode={parsed}");
            }

            // 0 is the overrides' own "unset" sentinel, so it is rejected rather than stored: a caller
            // passing threads=0 means "clear this", and clearing is what `reset=true` is for.
            if (TryReadPositiveInt(args, "threads", out var threads))
            {
                LlmTuning.Threads = threads;
                applied.Add($"threads={threads}");
            }

            // Generation threads and prompt-processing threads are different fields in llama.cpp, and
            // until 2026-09-30 only the former was reachable — which is why a threads=1..8 sweep moved
            // decode 3.6x while time-to-first-token stayed flat. Settable separately here so the two
            // can be told apart without a rebuild.
            if (TryReadPositiveInt(args, "batchThreads", out var batchThreads))
            {
                LlmTuning.BatchThreads = batchThreads;
                applied.Add($"batchThreads={batchThreads}");
            }

            if (TryReadPositiveInt(args, "contextSize", out var contextSize))
            {
                LlmTuning.ContextSize = contextSize;
                applied.Add($"contextSize={contextSize}");
            }

            // The batch geometry. n_batch is what the executor chunks the prompt by; n_ubatch is the
            // physical batch a graph is built for and the one whose buffer can fail to allocate.
            if (TryReadPositiveInt(args, "batchSize", out var batchSize))
            {
                LlmTuning.BatchSize = batchSize;
                applied.Add($"batchSize={batchSize}");
            }

            if (TryReadPositiveInt(args, "uBatchSize", out var uBatchSize))
            {
                LlmTuning.UBatchSize = uBatchSize;
                applied.Add($"uBatchSize={uBatchSize}");
            }

            // Tri-state, so it needs its own reader rather than TryReadPositiveInt: unset (AUTO),
            // true and false are three different requests and only two of them are truthy.
            if (TryReadTriStateBool(args, "flashAttention", out var flashAttention))
            {
                LlmTuning.FlashAttention = flashAttention;
                applied.Add($"flashAttention={flashAttention}");
            }

            var model = LocalModelCatalog.FindById(_settings.LocalLlmModelId);

            return new JsonObject
            {
                ["applied"] = applied,
                ["overrides"] = new JsonObject
                {
                    ["grammarMode"] = LlmTuning.GrammarOptimization.ToString(),
                    ["threads"] = LlmTuning.Threads,
                    ["batchThreads"] = LlmTuning.BatchThreads,
                    ["contextSize"] = LlmTuning.ContextSize,
                    ["batchSize"] = LlmTuning.BatchSize,
                    ["uBatchSize"] = LlmTuning.UBatchSize,
                    ["flashAttention"] = LlmTuning.FlashAttention
                },
                // What the next inference will actually use. "Default" is not a mode the sampler
                // understands, so it is reported as the value it resolves to rather than as itself.
                ["effective"] = new JsonObject
                {
                    ["modelId"] = model?.Id,
                    ["grammarMode"] = LlmTuning.GrammarOptimization == LlmGrammarMode.Default
                        ? "Extended"
                        : LlmTuning.GrammarOptimization.ToString(),
                    ["threads"] = LlmTuning.Threads ?? model?.Threads,
                    // BatchThreads has no descriptor value of its own: BuildModelParams falls back to
                    // the model's Threads, so that is what an unset override resolves to.
                    ["batchThreads"] = LlmTuning.BatchThreads ?? model?.Threads,
                    ["contextSize"] = LlmTuning.ContextSize ?? model?.ContextSize,
                    // 512/512 are LLamaSharp 0.27's own defaults, which is what the app has always
                    // passed through. These are the *requested* values — use `llmprobe` to see what
                    // llama.cpp actually ended up with, which is not always the same thing.
                    ["batchSize"] = LlmTuning.BatchSize ?? 512,
                    ["uBatchSize"] = LlmTuning.UBatchSize ?? 512,
                    ["flashAttention"] = LlmTuning.FlashAttention is bool requested
                        ? requested ? "true" : "false"
                        : "auto"
                },
                ["pristine"] = LlmTuning.IsPristine,
                ["reloadKey"] = LlmTuning.ReloadKey,
                ["note"] = "Process-local and never persisted: a restart restores the built-in values."
            };
        }

        /// <summary>
        /// Times prompt processing and generation separately, on a fixed prompt, through the same
        /// context and the same loop that serve a real request.
        ///
        /// The instrument the prefill investigation was missing. <c>chat</c> reports one wall-clock
        /// figure for "send a message and wait", which conflates prefill with generation and
        /// additionally varies with the conversation history it appends to; <c>agent</c> is repeatable
        /// but carries the ~382-token tool schema and may run the model twice when it picks a tool.
        /// Since prefill scales with prompt length and decode with model size, neither can answer
        /// "which half moved" — which is the only question an A/B of <c>flashAttention</c> is asking.
        ///
        /// <c>decodeTokens</c> is clamped rather than trusted: it is a loop count handed to the model,
        /// and an unbounded one would run until the command deadline abandoned it.
        /// </summary>
        private async Task<JsonNode> BenchAsync(JsonObject? args, CancellationToken token)
        {
            var prompt = args?["prompt"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(prompt))
            {
                // Deliberately a long fixed prompt: a prefill measurement needs enough tokens for the
                // per-token figure to mean anything, and a fixed default makes two runs comparable
                // without the caller having to remember the exact string.
                prompt = "Explain why the periodic table is organised by atomic number rather than by "
                    + "atomic weight, and describe what the lanthanides and actinides have in common.";
            }

            var decodeTokens = Math.Clamp(args?["decodeTokens"]?.GetValue<int?>() ?? 32, 1, 512);

            var service = _services.GetService(typeof(LocalLlamaService)) as LocalLlamaService
                ?? throw new InvalidOperationException("LocalLlamaService is not resolvable");

            var result = await service.BenchmarkAsync(prompt, decodeTokens, token);

            return new JsonObject
            {
                ["modelId"] = result.ModelId,
                ["promptTokens"] = result.PromptTokens,
                ["prefillMs"] = result.PrefillMs,
                ["prefillMsPerToken"] = Math.Round(result.PrefillMsPerToken, 2),
                ["promptTokensPerSec"] = result.PrefillMs > 0
                    ? Math.Round(result.PromptTokens * 1000.0 / result.PrefillMs, 2)
                    : 0,

                ["decodeTokens"] = result.DecodeTokens,
                ["decodeMs"] = result.DecodeMs,
                ["decodeMsPerToken"] = Math.Round(result.DecodeMsPerToken, 2),
                ["decodeTokensPerSec"] = result.DecodeMs > 0
                    ? Math.Round(result.DecodeTokens * 1000.0 / result.DecodeMs, 2)
                    : 0,

                ["geometry"] = new JsonObject
                {
                    ["contextSize"] = result.ContextSize,
                    ["batchSize"] = result.BatchSize,
                    ["uBatchSize"] = result.UBatchSize,
                    ["threads"] = result.Threads,
                    ["threadsBatch"] = result.ThreadsBatch,
                    ["flashAttentionRequested"] = result.FlashAttentionRequested is bool requested
                        ? requested ? "true" : "false"
                        : "auto",
                    ["tuningKey"] = result.TuningKey
                },

                // Reported, not hidden: the first run after a tuning change pays for a reload, and an
                // A/B whose two arms differ here is not comparing the same thing.
                ["loadedThisCall"] = result.LoadedThisCall,
                ["loadMs"] = result.LoadMs,

                ["note"] = "Prefill is one batched prompt decode; decode is sampled single-token decodes. "
                    + "The context is cleared first, so the same arguments give the same work every run."
            };
        }

        /// <summary>
        /// Reads back what llama.cpp <b>actually built</b>, as opposed to what <c>llm</c> was asked for.
        ///
        /// This is the instrument for the prompt-processing question. `llm` reports the *requested*
        /// batch geometry; llama.cpp clamps those values against each other and against the model's
        /// training context at creation time, and it can fall back to a smaller micro-batch when the
        /// compute buffer will not allocate. None of that is visible from outside — which is how a
        /// prompt path can be batched in the source and behave as one pass per token on the device.
        ///
        /// ANSWERED 2026-09-30, on the 1.1 GB model. It reports `batchSize` 512, `uBatchSize` 512,
        /// `maxSeq` 1, `threads`/`threadsBatch` 6/6, with both "honoured" flags true — at `n_ctx` 2048
        /// *and* at 512. Nothing is clamped and nothing is reduced: the geometry the app asks for is the
        /// geometry llama.cpp built. So "the micro-batch was reduced at creation" and "prompt processing
        /// is single-threaded" are both dead, and because `StatelessExecutor` makes exactly one
        /// `DecodeAsync(tokens, …)` call that `SafeLLamaContextHandle.cs:715` cannot split below
        /// `n_batch`, the ~600 ms per prompt token is spent *inside* one batched `llama_decode`.
        ///
        /// That is why the geometry overrides are a dead end rather than a lever: a value that is honoured
        /// can only be swept to reproduce or worsen the result. `flashAttention` is the one knob here
        /// still worth pulling.
        /// </summary>
        private async Task<JsonNode> LlmProbeAsync(CancellationToken token)
        {
            var service = _services.GetService(typeof(LocalLlamaService)) as LocalLlamaService
                ?? throw new InvalidOperationException("LocalLlamaService is not resolvable");

            var probe = await service.ProbeContextAsync(token);

            var requestedBatchSize = LlmTuning.BatchSize ?? LlmTuning.DefaultBatchSize;
            var requestedUBatchSize = LlmTuning.UBatchSize ?? LlmTuning.DefaultUBatchSize;

            return new JsonObject
            {
                ["modelId"] = probe.ModelId,
                ["modelFileBytes"] = probe.ModelFileBytes,
                ["modelFileMB"] = Math.Round(probe.ModelFileBytes / 1024.0 / 1024.0, 1),

                // Read from the live context via llama_n_ctx / llama_n_batch / llama_n_ubatch /
                // llama_n_seq_max, never echoed from the request.
                ["contextSize"] = probe.ContextSize,
                ["batchSize"] = probe.BatchSize,
                ["uBatchSize"] = probe.UBatchSize,
                ["maxSeq"] = probe.MaxSeq,
                ["threads"] = probe.Threads,
                ["threadsBatch"] = probe.ThreadsBatch,

                ["requested"] = new JsonObject
                {
                    ["batchSize"] = requestedBatchSize,
                    ["uBatchSize"] = requestedUBatchSize,
                    ["contextSize"] = LlmTuning.ContextSize,
                    ["flashAttention"] = probe.FlashAttentionRequested is bool fa
                        ? fa ? "true" : "false"
                        : "auto"
                },

                // The headline. A micro-batch of 1 turns a 440-token prompt into 440 graph builds,
                // which is exactly the shape of the measurement.
                ["microBatchIsOne"] = probe.UBatchSize <= 1,
                ["batchSizeHonoured"] = probe.BatchSize == (uint)requestedBatchSize,
                ["uBatchSizeHonoured"] = probe.UBatchSize == (uint)requestedUBatchSize,
                ["reusedExistingContext"] = probe.ReusedExistingContext,
                ["loadMs"] = probe.LoadMs,
                ["tuningKey"] = probe.TuningKey,
                ["note"] = "Read from the live native context. If uBatchSize is well below batchSize, "
                    + "llama.cpp reduced it at creation and prompt processing cannot batch."
            };
        }

        private async Task<JsonNode> OrganizerAsync(JsonObject? args, CancellationToken token)
        {
            var store = _services.GetService(typeof(IPersonalOrganizerStore)) as IPersonalOrganizerStore
                ?? throw new InvalidOperationException("IPersonalOrganizerStore is not resolvable");

            var query = args?["query"]?.GetValue<string>() ?? string.Empty;
            var kind = args?["kind"]?.GetValue<string>();
            var limit = args?["limit"]?.GetValue<int>() ?? 25;

            var items = await store
                .SearchAsync(
                    query,
                    string.IsNullOrWhiteSpace(kind) ? null : new[] { kind },
                    limit,
                    token)
                .ConfigureAwait(false);

            var records = new JsonArray();
            foreach (var item in items)
            {
                records.Add(new JsonObject
                {
                    ["stableId"] = item.StableId,
                    ["title"] = item.Title,
                    ["kind"] = item.Kind,
                    ["area"] = item.Area,
                    ["status"] = item.Status,
                    ["currentPage"] = item.CurrentPage,
                    ["totalPages"] = item.TotalPages,
                    ["describe"] = item.Describe(),
                    // Reported because this command exists to show what the *agent* sees, and a
                    // withheld record is indistinguishable from an empty one in the fields above.
                    // Without this the debug output reads like a bug in the store.
                    ["isRedacted"] = item.IsRedacted
                });
            }

            return new JsonObject
            {
                ["query"] = query,
                ["count"] = records.Count,
                ["records"] = records
            };
        }

        /// <summary>
        /// The one command that writes organizer data, and the only way the device plan can get a
        /// populated organizer at all.
        ///
        /// Every other route is closed. <c>org</c> is read-only by design. The import UI needs a
        /// native file picker, so it cannot be driven without taps. The database lives in the app's
        /// private directory, and `adb shell run-as` — which can *read* it, and is how the rows were
        /// inspected — cannot write it: this device's SELinux policy grants `runas_app` read on
        /// `app_data_file` and denies write, so the failure is `Permission denied` rather than a
        /// missing file. Without this command, Steps 4-6 need a human tapping the UI, which is
        /// exactly what the console exists to avoid.
        ///
        /// Rows it creates are stamped <see cref="SeedSourceSheet"/> so <c>action=clear</c> can
        /// remove them precisely, and cannot touch a real record.
        /// </summary>
        private async Task<JsonNode> SeedAsync(JsonObject? args, CancellationToken token)
        {
            var repository = _services.GetService(typeof(Data.PersonalOrganizerRepository))
                as Data.PersonalOrganizerRepository
                ?? throw new InvalidOperationException("PersonalOrganizerRepository is not resolvable");

            // Reads go back through the agent's own store, not the repository, so the `describe`
            // string this reports is byte-for-byte the one the tools build. A hand-rolled copy of
            // that format here would be a second definition of the expected answer, and the two
            // would drift.
            var store = _services.GetService(typeof(IPersonalOrganizerStore))
                as IPersonalOrganizerStore
                ?? throw new InvalidOperationException("IPersonalOrganizerStore is not resolvable");

            var action = args?["action"]?.GetValue<string>() ?? "add";
            token.ThrowIfCancellationRequested();

            if (action.Equals("list", StringComparison.OrdinalIgnoreCase))
            {
                var all = await repository.GetAllAsync(includeHidden: true).ConfigureAwait(false);
                var seeded = new JsonArray();
                foreach (var existing in all.Where(r => r.SourceSheet == SeedSourceSheet))
                {
                    seeded.Add(await DescribeSeedAsync(store, existing, token).ConfigureAwait(false));
                }

                return new JsonObject
                {
                    ["action"] = "list",
                    ["seededCount"] = seeded.Count,
                    ["totalRecords"] = all.Count,
                    ["seeded"] = seeded
                };
            }

            if (action.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                var all = await repository.GetAllAsync(includeHidden: true).ConfigureAwait(false);
                var removed = 0;
                foreach (var existing in all.Where(r => r.SourceSheet == SeedSourceSheet))
                {
                    removed += await repository.DeleteAsync(existing).ConfigureAwait(false);
                }

                return new JsonObject
                {
                    ["action"] = "clear",
                    ["removed"] = removed,
                    ["note"] = $"Only records with SourceSheet='{SeedSourceSheet}' were removed."
                };
            }

            if (!action.Equals("add", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Unknown seed action '{action}'. Known: add, clear, list.");
            }

            var title = args?["title"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(title))
            {
                throw new ArgumentException("args.title is required for action=add");
            }

            var now = DateTime.UtcNow;
            var record = new Models.PersonalOrganizerRecord
            {
                // Deterministic, so re-seeding updates the same row instead of piling up copies --
                // SaveAsync matches on StableId and updates in place when one already exists.
                StableId = args?["stableId"]?.GetValue<string>()
                    ?? "seed-" + new string(title.ToLowerInvariant()
                        .Where(char.IsLetterOrDigit).ToArray()),
                Kind = args?["kind"]?.GetValue<string>() ?? Models.PersonalOrganizerKinds.Unknown,
                Area = args?["area"]?.GetValue<string>() ?? Models.PersonalOrganizerAreas.Other,
                Title = title,
                Status = args?["status"]?.GetValue<string>() ?? string.Empty,
                Description = args?["description"]?.GetValue<string>() ?? string.Empty,
                Notes = args?["notes"]?.GetValue<string>() ?? string.Empty,
                NextAction = args?["nextAction"]?.GetValue<string>() ?? string.Empty,
                TagsCsv = args?["tags"]?.GetValue<string>() ?? "devconsole-seed",
                CurrentPage = OptionalInt(args, "currentPage"),
                TotalPages = OptionalInt(args, "totalPages"),
                ClassificationConfidence = 1.0,
                SourceSheet = SeedSourceSheet,
                SourceColumnsJson = "{}",
                RawText = title,
                CreatedAt = now,
                UpdatedAt = now,
                // Non-null, or NeedsReview is permanently true and every seeded row turns up in the
                // review queue as though the user had something to triage.
                LastReviewedAt = now
            };

            await repository.SaveAsync(record).ConfigureAwait(false);

            return new JsonObject
            {
                ["action"] = "add",
                ["record"] = await DescribeSeedAsync(store, record, token).ConfigureAwait(false)
            };
        }

        /// <summary>Marks rows this console created, so `seed action=clear` can find exactly them.</summary>
        private const string SeedSourceSheet = "devconsole-seed";

        /// <summary>
        /// A nullable int argument. `JsonValue.GetValue&lt;int?&gt;()` is not a supported shape for
        /// the primitive nodes, so absence and presence have to be asked about separately.
        /// </summary>
        private static int? OptionalInt(JsonObject? args, string key) =>
            args?[key] is JsonValue value && value.TryGetValue(out int parsed) ? parsed : null;

        /// <summary>
        /// Reads an argument that must be a positive int.
        ///
        /// Separate from <see cref="OptionalInt"/> because the LLM tuning overrides use 0 as their own
        /// "unset" sentinel: accepting 0 here would store "unset" while reporting that a value had
        /// been applied, which is the kind of quiet mismatch that makes an A/B read as no-op.
        /// </summary>
        private static bool TryReadPositiveInt(JsonObject? args, string key, out int value)
        {
            value = 0;
            if (args?[key] is JsonValue node && node.TryGetValue(out int parsed) && parsed > 0)
            {
                value = parsed;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Reads a tri-state boolean: a JSON <c>true</c>/<c>false</c>, or the strings <c>"true"</c> /
        /// <c>"false"</c>. Absent means "unset", which is not the same as false — for
        /// <c>flashAttention</c> the three states are AUTO, on and off, and only two of them are truthy.
        ///
        /// A malformed value throws rather than being ignored: silently treating <c>"yes"</c> as unset
        /// would make an A/B measure the default twice and report no difference.
        /// </summary>
        private static bool TryReadTriStateBool(JsonObject? args, string key, out bool value)
        {
            value = false;
            if (args?[key] is not JsonValue node)
            {
                return false;
            }

            if (node.TryGetValue(out bool parsed))
            {
                value = parsed;
                return true;
            }

            if (node.TryGetValue(out string? text) && bool.TryParse(text, out var parsedText))
            {
                value = parsedText;
                return true;
            }

            throw new ArgumentException($"{key} must be true or false.");
        }

        private static async Task<JsonNode> DescribeSeedAsync(
            IPersonalOrganizerStore store,
            Models.PersonalOrganizerRecord record,
            CancellationToken token)
        {
            var item = await store.FindByIdAsync(record.StableId, token).ConfigureAwait(false);

            return new JsonObject
            {
                ["stableId"] = record.StableId,
                ["kind"] = record.Kind,
                ["area"] = record.Area,
                ["title"] = record.Title,
                ["status"] = record.Status,
                ["currentPage"] = record.CurrentPage,
                ["totalPages"] = record.TotalPages,
                ["describe"] = item?.Describe(),
                // The title above comes from the record; `describe` comes from the agent's view of
                // it. They differ for a sensitive record, and this flag is what says so rather than
                // leaving two fields that quietly disagree.
                ["isRedacted"] = item?.IsRedacted ?? false
            };
        }

        private JsonNode Books(JsonObject? args)
        {
            var library = _services.GetService(typeof(BookLibrary)) as BookLibrary
                ?? throw new InvalidOperationException("BookLibrary is not resolvable");

            var folders = new JsonArray();
            foreach (var directory in library.Directories)
            {
                var files = new JsonArray();
                try
                {
                    foreach (var file in Directory.GetFiles(directory, "*.json"))
                    {
                        files.Add(Path.GetFileName(file));
                    }
                }
                catch (Exception ex)
                {
                    files.Add($"<unreadable: {ex.Message}>");
                }

                folders.Add(new JsonObject
                {
                    ["path"] = directory,
                    ["exists"] = Directory.Exists(directory),
                    ["corpusFiles"] = files
                });
            }

            var result = new JsonObject
            {
                ["folders"] = folders,
                ["bookCount"] = library.BookCount,
                ["passageCount"] = library.PassageCount,
                ["loadErrors"] = new JsonArray(library.LoadErrors.Select(e => (JsonNode)e!).ToArray())
            };

            var query = args?["query"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(query))
            {
                var limit = args?["limit"]?.GetValue<int>() ?? 3;
                var search = library.Search(query, limit);

                var passages = new JsonArray();
                foreach (var passage in search.Passages)
                {
                    passages.Add(new JsonObject
                    {
                        ["bookId"] = passage.BookId,
                        ["title"] = passage.BookTitle,
                        ["page"] = passage.Page,
                        ["text"] = passage.Text.Length > 400 ? passage.Text[..400] + "..." : passage.Text
                    });
                }

                result["search"] = new JsonObject
                {
                    ["query"] = query,
                    ["coversQuery"] = search.CoversQuery,
                    ["passageCount"] = search.PassageCount,
                    ["bookCount"] = search.BookCount,
                    ["passages"] = passages
                };
            }

            return result;
        }

        private async Task<JsonNode> TtsAsync(JsonObject? args, CancellationToken token)
        {
            var tts = _services.GetService(typeof(ITtsService)) as ITtsService
                ?? throw new InvalidOperationException("ITtsService is not resolvable");

            var outcome = new JsonObject
            {
                ["backend"] = tts.BackendName,
                ["isAvailable"] = tts.IsAvailable,
                ["configuredBackend"] = _settings.TtsBackend
            };

            var action = args?["action"]?.GetValue<string>() ?? "status";

            if (action == "stop")
            {
                var stopSw = Stopwatch.StartNew();
                await tts.StopAsync().ConfigureAwait(false);
                outcome["stoppedInMs"] = stopSw.ElapsedMilliseconds;
                return outcome;
            }

            if (action == "speak")
            {
                var text = args?["text"]?.GetValue<string>() ?? "Testing speech output.";
                var sw = Stopwatch.StartNew();
                await tts.SpeakAsync(text, token).ConfigureAwait(false);
                sw.Stop();
                outcome["text"] = text;
                outcome["spokenInMs"] = sw.ElapsedMilliseconds;
                outcome["charCount"] = text.Length;
            }

            return outcome;
        }

        private void Log(string message)
        {
            try
            {
                lock (_logGate)
                {
                    // A console that is being polled by a script is exactly the place where a bug can
                    // produce an unbounded number of lines, so the log is capped rather than trusted.
                    var info = new FileInfo(LogPath);
                    if (info.Exists && info.Length > MaxLogBytes)
                    {
                        var tail = ReadTail(LogPath, MaxLogBytes / 4);
                        File.WriteAllText(
                            LogPath,
                            $"[log truncated at {DateTimeOffset.Now:O} — kept the last {MaxLogBytes / 4} bytes]{Environment.NewLine}{tail}");
                    }

                    File.AppendAllText(LogPath, $"{DateTimeOffset.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
                }
            }
            catch
            {
                // Logging must never be the reason a command fails.
            }
        }

        private static string ReadTail(string path, long bytes)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var start = Math.Max(0, stream.Length - bytes);
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
#endif
