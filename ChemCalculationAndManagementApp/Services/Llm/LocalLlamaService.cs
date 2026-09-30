using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Llm.Models;
#if LLAMA_LOCAL
using System.Runtime.InteropServices;
using LLama;
using LLama.Common;
using LLama.Exceptions;
using LLama.Native;
using LLama.Sampling;
#endif

namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// On-device inference through llama.cpp, via LLamaSharp.
    ///
    /// Compiled in only when <c>LLAMA_LOCAL</c> is defined (see the csproj), which the build sets
    /// when the LLamaSharp backend packages are opted in. Without it this class is a throwing stub
    /// — the same pattern the transcription backends use, and it keeps every TFM compiling.
    ///
    /// Two design points are carried over deliberately from the ASR work in this repo:
    ///
    /// 1. <b>The model context is cached, not reloaded per call.</b> The original
    ///    AndroidWhisperCppService re-initialised its context on every single transcription, which
    ///    meant re-reading the model from flash each time. Loading 450 MB–1.6 GB of weights per
    ///    request would be catastrophic here.
    ///
    /// 2. <b>Inference is serialised.</b> Caching the context makes it shared, and llama.cpp does
    ///    not support concurrent decode on one context. The semaphore is a correctness requirement
    ///    introduced *by* the caching, not a performance tweak.
    /// </summary>
    public sealed class LocalLlamaService : ILlmChatService, IDisposable
    {
        private readonly ISettingsService _settingsService;
        private readonly IModelDownloadService _modelDownloadService;

        private readonly SemaphoreSlim _inferenceLock = new(1, 1);
        private bool _disposed;

#if LLAMA_LOCAL
        private LLamaWeights? _weights;
        private LLamaContext? _context;
        private string? _loadedModelPath;
        private string? _loadedTuningKey;
        private bool? _nativeEngineLoaded;
#endif

        public LocalLlamaService(ISettingsService settingsService, IModelDownloadService modelDownloadService)
        {
            _settingsService = settingsService;
            _modelDownloadService = modelDownloadService;
        }

        public string BackendName => "LocalLlama";

        /// <summary>
        /// True when the configured model is present on disk *and* a local backend was compiled
        /// into this target. Deliberately cheap (one stat) so the router can call it on every
        /// request without ceremony.
        ///
        /// The "compiled in" half is load-bearing. Without it, a target that has no local backend
        /// (iOS, Mac Catalyst, or a Windows build without the opt-in) would report available
        /// whenever a model file happened to exist — and the router would dispatch into a backend
        /// that can only throw, instead of falling back to cloud.
        /// </summary>
        public bool IsAvailable => UnavailabilityReason is null;

        /// <summary>
        /// True only when this backend can call tools <i>with the model it is configured to load</i>.
        ///
        /// Two halves, and both are needed.
        ///
        /// The backend half is compile-time: the llama.cpp path constrains decoding with a GBNF
        /// grammar, which is what makes a tool call well-formed enough to build an agent on.
        ///
        /// The model half is not, and treating it as if it were was a real defect. A grammar forces
        /// a well-formed call, never a *correct* one, and tool calling is the capability aggressive
        /// quantization damages first — this catalogue ships two models it explicitly says not to
        /// use as an agent ("weak at tool calling — chat only" / "do not use it as an agent"). With
        /// the flag derived from <c>#if LLAMA_LOCAL</c> alone, selecting such a model left the agent
        /// enabled and routing commands into a model that mis-selects confidently.
        ///
        /// See <see cref="LocalModelCatalog.IsAgentCapable"/> for the rule and for how it went
        /// unenforced.
        /// </summary>
        public bool SupportsToolCalling
        {
            get
            {
#if LLAMA_LOCAL
                return LocalModelCatalog.IsAgentCapable(_settingsService.LocalLlmModelId);
#else
                return false;
#endif
            }
        }

        /// <summary>
        /// Null when this backend can serve a request; otherwise a short, actionable reason.
        ///
        /// This lives here rather than in the router because only the backend knows the
        /// difference between "you have not downloaded a model" and "this build has no inference
        /// engine at all" — two situations that need different advice and are indistinguishable
        /// from the outside.
        ///
        /// Four distinct situations, and they are checked in order of how cheaply they can be
        /// determined: engine not compiled in, no model chosen, model not downloaded, natives not
        /// loadable. The last one is the subtle one — see <see cref="NativeEngineProbe"/>.
        /// </summary>
        public string? UnavailabilityReason
        {
            get
            {
#if !LLAMA_LOCAL
                return "on-device inference is not compiled into this build (" + CurrentTargetName() + ").";
#else
                var model = ResolveConfiguredModel();
                if (model is null)
                {
                    return "no local model is selected.";
                }

                if (!File.Exists(_modelDownloadService.GetInstalledPath(model)))
                {
                    return $"'{model.DisplayName}' has not been downloaded yet.";
                }

                // Everything above this line is bookkeeping. A model file can be present, the
                // engine compiled in, and the call still impossible — because the native
                // libraries never made it into the package, or because another library in the app
                // exports the same SONAME and won the slot. Both are invisible to every check
                // above, and the second one is not hypothetical: the on-device Whisper in this app
                // ships libggml.so / libggml-base.so / libggml-cpu.so under exactly the names
                // LLamaSharp needs (doc/local-llm-architecture.md §11.3). Reporting "ready" and
                // then throwing on the user's first message is the worst possible outcome, so it
                // is probed here instead.
                return NativeEngineProbe()
                    ? null
                    : "the llama.cpp native library could not be loaded. It is missing from this "
                      + "build, or another native library in the app occupies the same name.";
#endif
            }
        }

#if LLAMA_LOCAL
        /// <summary>
        /// True when llama.cpp's native library can actually be loaded into this process.
        ///
        /// Packaging and loading are separate concerns, and only this distinguishes them. The
        /// probe result is cached: <see cref="IsAvailable"/> is documented as cheap because the
        /// router consults it on every request, and a native library cannot appear at runtime, so
        /// there is nothing to re-check.
        /// </summary>
        private bool NativeEngineProbe()
        {
            if (_nativeEngineLoaded is { } cached)
            {
                return cached;
            }

            bool loaded;
            try
            {
                // "llama" resolves to libllama.so / llama.dll by platform convention. libllama's
                // own DT_NEEDED entries (libggml.so and friends) are resolved by the loader as part
                // of this, so one probe covers the whole family rather than five.
                loaded = NativeLibrary.TryLoad("llama", out _);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[LocalLlama] Native probe threw: {ex.Message}");
                loaded = false;
            }

            if (!loaded)
            {
                Debug.WriteLine(
                    "[LocalLlama] libllama could not be loaded — the natives are missing from this "
                    + "package, or another library exports the same SONAME.");
            }

            _nativeEngineLoaded = loaded;
            return loaded;
        }
#endif

        /// <summary>
        /// Starts a completion.
        ///
        /// The method is not itself an async iterator: the stub and real implementations have
        /// different shapes (one throws, one yields), and an async iterator is required by the
        /// compiler to contain a <c>yield</c> on every path. Splitting the two keeps both
        /// configurations clean instead of papering over it with unreachable code.
        /// </summary>
        public IAsyncEnumerable<LlmChatChunk> StreamAsync(
            LlmChatRequest request,
            CancellationToken cancellationToken = default)
        {
#if !LLAMA_LOCAL
            // Thrown at call time, not on first enumeration. The router only reaches this if it
            // dispatched to a backend it should have known was unusable, so failing loudly and
            // immediately is the right behaviour.
            throw new LlmBackendUnavailableException(
                "This build has no local LLM backend (" + CurrentTargetName() + "). Rebuild with "
                + "the LLamaSharp packages enabled (LocalLlmEnabled=true), or use the cloud provider.");
#else
            return StreamLocalAsync(request, cancellationToken);
#endif
        }

#if !LLAMA_LOCAL
        private static string CurrentTargetName()
        {
#if ANDROID
            return "android";
#elif IOS
            return "ios";
#elif MACCATALYST
            return "maccatalyst";
#elif WINDOWS
            return "windows";
#else
            return "this target";
#endif
        }
#endif

        /// <summary>
        /// Loads (or reuses) the model context and reports what llama.cpp <b>actually</b> ended up
        /// with, read back from the live native context rather than echoed from what was requested.
        ///
        /// Read-back is the whole point. llama.cpp clamps <c>n_batch</c>, <c>n_ubatch</c> and
        /// <c>n_ctx</c> against each other and against the model's training context at creation time,
        /// and it can fall back to a smaller micro-batch when the compute buffer will not allocate.
        /// None of that is visible from the parameters that went in — which is exactly how a prompt
        /// path can look batched in the source and behave as one pass per token on the device.
        ///
        /// Not an async iterator, so it does not need the split <see cref="StreamAsync"/> uses; the
        /// unavailable case returns a faulted task instead of an async body with no <c>await</c>.
        /// </summary>
        public Task<LlmContextProbe> ProbeContextAsync(CancellationToken cancellationToken = default)
        {
#if !LLAMA_LOCAL
            return Task.FromException<LlmContextProbe>(
                new LlmBackendUnavailableException(
                    "This build has no local LLM backend (" + CurrentTargetName() + "). Rebuild with "
                    + "the LLamaSharp packages enabled (LocalLlmEnabled=true), or use the cloud provider."));
#else
            return ProbeContextLocalAsync(cancellationToken);
#endif
        }

        /// <summary>
        /// Times prompt processing and generation <b>separately</b>, on a caller-supplied prompt,
        /// through the same context and the same loop that serve a real request.
        ///
        /// This is the instrument the prefill investigation was missing. Every timing the app could
        /// produce before was a sum: <c>chat</c> reports one wall-clock figure for "send a message and
        /// wait", which conflates the two halves and additionally varies with the conversation history
        /// it appends to, and <c>agent</c> is repeatable but carries the tool schema and may run the
        /// model twice. Since prefill scales with prompt length and decode with model size, a single
        /// number cannot say which knob matters — which is why <c>flashAttention</c> could not be
        /// evaluated despite being the last untested lever.
        ///
        /// The context is cleared before the prompt decode, so two calls with the same arguments
        /// differ only in the knob under test.
        /// </summary>
        public Task<LlmBenchResult> BenchmarkAsync(
            string prompt,
            int decodeTokens,
            CancellationToken cancellationToken = default)
        {
#if !LLAMA_LOCAL
            return Task.FromException<LlmBenchResult>(
                new LlmBackendUnavailableException(
                    "This build has no local LLM backend (" + CurrentTargetName() + "). Rebuild with "
                    + "the LLamaSharp packages enabled (LocalLlmEnabled=true), or use the cloud provider."));
#else
            return BenchmarkLocalAsync(prompt, decodeTokens, cancellationToken);
#endif
        }

#if LLAMA_LOCAL
        private async IAsyncEnumerable<LlmChatChunk> StreamLocalAsync(
            LlmChatRequest request,
            CancellationToken cancellationToken)
        {
            // Teardown frees native state without being able to interrupt a running decode, so the
            // only safe answer to a new request after Dispose is to refuse it.
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(LocalLlamaService));
            }

            var model = ResolveConfiguredModel()
                ?? throw new LlmBackendUnavailableException(
                    "No local model selected. Download one in Settings first.");

            var modelPath = _modelDownloadService.GetInstalledPath(model);
            if (!File.Exists(modelPath))
            {
                throw new LlmBackendUnavailableException(
                    $"Local model '{model.DisplayName}' is selected but not downloaded. "
                    + "Download it in Settings, or switch the LLM provider to cloud.");
            }

            var gbnf = request.ForceToolCall ? ToolCallGrammar.BuildForToolCall(request.Tools) : null;

            // Serialise: one context, one decode at a time.
            await _inferenceLock.WaitAsync(cancellationToken);
            try
            {
                // Loads or replaces the cached weights/context as a side effect, and the context it
                // returns is the one inference runs on.
                var context = EnsureContextLoaded(model, modelPath);

                var prompt = BuildPrompt(request);

                // Grammar and GrammarOptimization are init-only on DefaultSamplingPipeline in
                // LLamaSharp 0.27, so they have to be set here rather than after construction.
                var pipeline = new DefaultSamplingPipeline
                {
                    Temperature = request.Temperature,

                    // MiniCPM5-2B loops on repetition with llama.cpp's default min_p of 0.05.
                    // 0.0 disables the filter, which is what that model's card asks for.
                    MinP = 0f,

                    // Constrained decoding hangs off the *sampling pipeline*, not off the executor —
                    // in LLamaSharp the executor's third constructor argument is a logger, not a
                    // grammar. Getting this wrong silently produces unconstrained output, which is
                    // precisely the failure mode the grammar exists to prevent.
                    Grammar = gbnf is null ? null : new Grammar(gbnf, "root"),

                    // Extended is the production choice. The override exists because the three modes
                    // differ in *per-token* cost, not merely in setup -- None applies the grammar to
                    // the whole vocabulary on every token, Basic checks only the selected token,
                    // Extended checks the top-K -- so which one wins here is a measurement rather
                    // than a deduction.
                    GrammarOptimization = ResolveGrammarOptimization()
                };

                var inferenceParams = new InferenceParams
                {
                    MaxTokens = request.MaxTokens,
                    AntiPrompts = new List<string> { "<|im_end|>", "<|eot_id|>", "</s>" },
                    SamplingPipeline = pipeline
                };

                // The context is the service's own cached one and the loop borrows it. That is a
                // correctness requirement, not a style preference: LLamaSharp's StatelessExecutor
                // creates a *private* context per inference (LLamaStatelessExecutor.cs:79) and
                // re-reads Context.ContextSize on every generated token (:147). That combination
                // turned a context-lifetime mistake into a SIGSEGV inside llama_n_ctx -- three
                // tombstones on 2026-09-30, once per long chat, x0 = 0. See LocalStatelessInference.
                //
                // It also removes a wasted KV-cache allocation per request: the executor's
                // constructor created a full context and immediately disposed it (:66-67).
                await foreach (var token in LocalStatelessInference.InferAsync(
                    context, prompt, inferenceParams, cancellationToken))
                {
                    if (!string.IsNullOrEmpty(token))
                    {
                        yield return new LlmChatChunk { TextDelta = token };
                    }
                }

                yield return new LlmChatChunk { IsFinal = true, FinishReason = "stop" };
            }
            finally
            {
                _inferenceLock.Release();
            }
        }
#endif

#if LLAMA_LOCAL
        /// <summary>
        /// Maps the runtime override onto LLamaSharp's enum.
        ///
        /// <c>LlmGrammarOptimization.Default</c> means "unset", not "off" — it resolves to Extended,
        /// which is the value the code shipped with, so an unmodified process behaves exactly as
        /// before. <c>None</c> is reachable only by asking for it by name, which is deliberate: it is
        /// the slowest possible setting.
        /// </summary>
        private static DefaultSamplingPipeline.GrammarOptimizationMode ResolveGrammarOptimization() =>
            LlmRuntimeTuning.GrammarOptimization switch
            {
                LlmGrammarOptimization.None => DefaultSamplingPipeline.GrammarOptimizationMode.None,
                LlmGrammarOptimization.Basic => DefaultSamplingPipeline.GrammarOptimizationMode.Basic,
                _ => DefaultSamplingPipeline.GrammarOptimizationMode.Extended
            };

        /// <summary>
        /// Returns the cached context, loading or replacing it only when the model path or one of the
        /// tuning values that the context is built from changes.
        /// </summary>
        private LLamaContext EnsureContextLoaded(LocalModelDescriptor model, string modelPath)
        {
            var tuningKey = LlmRuntimeTuning.ReloadKey;

            if (_context is not null
                && string.Equals(_loadedModelPath, modelPath, StringComparison.Ordinal)
                && string.Equals(_loadedTuningKey, tuningKey, StringComparison.Ordinal))
            {
                return _context;
            }

            // Path or tuning changed — tear down the previous model before loading the new one, or two
            // copies stay resident and the process is killed on a 6 GB device.
            //
            // Threads and context size are fixed at context-creation time, so a changed value only
            // takes effect through this reload. Without the tuning key the next inference would keep
            // the old values and the measurement would be of nothing at all.
            DisposeModel();

            var stopwatch = Stopwatch.StartNew();
            var parameters = BuildModelParams(model, modelPath);

            _weights = LLamaWeights.LoadFromFile(parameters);
            _context = _weights.CreateContext(parameters);

            // llama.cpp returns NULL when a context cannot be built with the given parameters, and
            // LLamaSharp's own guard does **not** catch it. `SafeLLamaContextHandle.Create` checks
            // `if (ctx == null) throw new RuntimeError(...)`, but the DllImport marshaller still wraps
            // the NULL pointer in a SafeHandle, so that comparison is false and the very first
            // accessor call — `ContextSize` → `llama_n_ctx(0)` — takes the process down instead of
            // throwing. `SafeLLamaHandleBase.IsInvalid` is `handle == IntPtr.Zero`, so it is the check
            // that actually works, and it is cheap.
            //
            // Measured 2026-09-30: `flashAttention = false` combined with this app's quantised (Q8_0)
            // KV cache makes `llama_init_from_model` return NULL. The process then died with SIGSEGV
            // inside `llama_n_ctx` with `x0 = 0` — a tombstone **identical** to the three that were
            // being investigated as a use-after-dispose. `llmprobe` alone reproduced it, so no
            // inference, executor or chat was involved: the crash is in context creation.
            if (_context.NativeHandle.IsInvalid)
            {
                // Nothing was allocated, and `ReleaseHandle` would call `llama_free(0)` — `delete
                // nullptr` in C++, i.e. a no-op — so there is nothing to free here either way.
                _context = null;
                _weights.Dispose();
                _weights = null;

                throw new InvalidOperationException(
                    "llama.cpp could not create a context with these parameters: "
                    + $"ctx={parameters.ContextSize}, batch={parameters.BatchSize}, "
                    + $"ubatch={parameters.UBatchSize}, threads={parameters.Threads}, "
                    + $"batchThreads={parameters.BatchThreads}, "
                    + $"flashAttention={(parameters.FlashAttention is bool fa ? (fa ? "true" : "false") : "auto")}. "
                    + "Known cause on this build: flashAttention=false cannot be combined with the "
                    + "quantised (Q8_0) KV cache this app pins — use 'auto' or true. The parameters are "
                    + "process-local overrides; a restart restores the build's own values.");
            }

            _loadedModelPath = modelPath;
            _loadedTuningKey = tuningKey;

            Debug.WriteLine(
                $"[LocalLlama] Loaded {model.Id} in {stopwatch.ElapsedMilliseconds} ms "
                + $"(ctx={parameters.ContextSize}, threads={parameters.Threads}, "
                + $"batchThreads={parameters.BatchThreads}, tuning='{tuningKey}')");

            return _context;
        }

        /// <summary>
        /// llama.cpp's context-parameter accessors take a bare <c>llama_context*</c> and return an
        /// <c>int32_t</c>. One delegate covers all of them.
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LlamaContextInt32Fn(IntPtr context);

        /// <summary>
        /// Reads one of llama.cpp's <c>llama_n_*</c> accessors that LLamaSharp 0.27 does not surface as
        /// a property — <c>n_threads</c> and <c>n_threads_batch</c>.
        ///
        /// Both are exported by the shipped <c>libllama.so</c>: verified in its dynamic symbol table
        /// (`llvm-nm -D`) rather than assumed, alongside <c>llama_n_batch</c>, <c>llama_n_ubatch</c>,
        /// <c>llama_n_ctx</c> and <c>llama_n_seq_max</c>. They are simply not declared in LLamaSharp's
        /// <c>NativeApi</c>, so the export is resolved directly.
        ///
        /// Returns null rather than throwing when a symbol is missing. These two are corroborating
        /// detail — <c>n_ubatch</c> is the load-bearing number and it comes from a normal property —
        /// and a probe that dies because a symbol moved would cost more than the number is worth.
        /// </summary>
        private static int? ReadNativeContextInt32(LLama.Native.SafeLLamaContextHandle handle, string exportName)
        {
            try
            {
                if (!NativeLibrary.TryLoad("libllama.so", out var library))
                {
                    return null;
                }

                if (!NativeLibrary.TryGetExport(library, exportName, out var address))
                {
                    return null;
                }

                return Marshal.GetDelegateForFunctionPointer<LlamaContextInt32Fn>(address)(
                    handle.DangerousGetHandle());
            }
            catch (Exception ex) when (ex is DllNotFoundException
                                          or EntryPointNotFoundException
                                          or BadImageFormatException
                                          or InvalidOperationException
                                          or NotSupportedException)
            {
                return null;
            }
        }

        /// <summary>
        /// The live context's geometry, read from the native context. Shared with the probe so the two
        /// instruments cannot drift apart in what they report about the same context.
        /// </summary>
        private static (uint ContextSize, uint BatchSize, uint UBatchSize, int? Threads, int? ThreadsBatch)
            ReadGeometry(SafeLLamaContextHandle handle) =>
            (handle.ContextSize,
             handle.BatchSize,
             handle.UBatchSize,
             ReadNativeContextInt32(handle, "llama_n_threads"),
             ReadNativeContextInt32(handle, "llama_n_threads_batch"));

        private async Task<LlmBenchResult> BenchmarkLocalAsync(
            string prompt,
            int decodeTokens,
            CancellationToken cancellationToken)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(LocalLlamaService));
            }

            var model = ResolveConfiguredModel()
                ?? throw new LlmBackendUnavailableException(
                    "No local model selected. Download one in Settings first.");

            var modelPath = _modelDownloadService.GetInstalledPath(model);
            if (!File.Exists(modelPath))
            {
                throw new LlmBackendUnavailableException(
                    $"Local model '{model.DisplayName}' is selected but not downloaded. "
                    + "Download it in Settings, or switch the LLM provider to cloud.");
            }

            // Read before the lock, and reported: an A/B whose first arm silently paid for a reload
            // and whose second did not is comparing two different things.
            var tuningKey = LlmRuntimeTuning.ReloadKey;
            var reused = _context is not null
                && string.Equals(_loadedModelPath, modelPath, StringComparison.Ordinal)
                && string.Equals(_loadedTuningKey, tuningKey, StringComparison.Ordinal);

            await _inferenceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var load = Stopwatch.StartNew();
                var context = EnsureContextLoaded(model, modelPath);
                load.Stop();

                var handle = context.NativeHandle;
                var geometry = ReadGeometry(handle);

                // Same starting state as a real request. A cached context keeps the previous request's
                // KV cache, so without this the run would be measuring whatever ran before it.
                handle.MemoryClear();

                var batch = new LLamaBatch();

                // No grammar: this measures the model, not the constrained-decoding path. A grammar
                // would add a per-token cost that varies with the schema rather than with the knob.
                var pipeline = new DefaultSamplingPipeline();

                var tokens = context.Tokenize(prompt, addBos: true, special: true).ToList();

                var prefill = Stopwatch.StartNew();
                var (result, _, past) = await context
                    .DecodeAsync(tokens, LLamaSeqId.Zero, batch, 0, cancellationToken)
                    .ConfigureAwait(false);
                prefill.Stop();

                if (result != DecodeResult.Ok)
                {
                    throw new LLamaDecodeError(result);
                }

                // Sampled exactly as a real request samples, so the figure includes the sampler rather
                // than being a pure kernel number nobody ever experiences.
                var nPast = past;
                var decode = Stopwatch.StartNew();
                for (var i = 0; i < decodeTokens; i++)
                {
                    var id = pipeline.Sample(handle, batch.TokenCount - 1);

                    batch.Clear();
                    batch.Add(id, nPast++, LLamaSeqId.Zero, logits: true);

                    var returnCode = await context.DecodeAsync(batch, cancellationToken).ConfigureAwait(false);
                    if (returnCode != DecodeResult.Ok)
                    {
                        throw new LLamaDecodeError(returnCode);
                    }
                }

                decode.Stop();

                return new LlmBenchResult
                {
                    ModelId = model.Id,
                    PromptTokens = tokens.Count,
                    PrefillMs = prefill.ElapsedMilliseconds,
                    DecodeTokens = decodeTokens,
                    DecodeMs = decode.ElapsedMilliseconds,
                    ContextSize = geometry.ContextSize,
                    BatchSize = geometry.BatchSize,
                    UBatchSize = geometry.UBatchSize,
                    Threads = geometry.Threads,
                    ThreadsBatch = geometry.ThreadsBatch,
                    FlashAttentionRequested = LlmRuntimeTuning.FlashAttention,
                    TuningKey = tuningKey,
                    LoadedThisCall = !reused,
                    LoadMs = reused ? 0 : load.ElapsedMilliseconds
                };
            }
            finally
            {
                _inferenceLock.Release();
            }
        }

        private async Task<LlmContextProbe> ProbeContextLocalAsync(CancellationToken cancellationToken)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(LocalLlamaService));
            }

            var model = ResolveConfiguredModel()
                ?? throw new LlmBackendUnavailableException(
                    "No local model selected. Download one in Settings first.");

            var modelPath = _modelDownloadService.GetInstalledPath(model);
            if (!File.Exists(modelPath))
            {
                throw new LlmBackendUnavailableException(
                    $"Local model '{model.DisplayName}' is selected but not downloaded. "
                    + "Download it in Settings, or switch the LLM provider to cloud.");
            }

            await _inferenceLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // Whether this call pays for the load is itself worth reporting: it separates "the
                // context is already warm" from "you are measuring a reload".
                var tuningKey = LlmRuntimeTuning.ReloadKey;
                var reused = _context is not null
                    && string.Equals(_loadedModelPath, modelPath, StringComparison.Ordinal)
                    && string.Equals(_loadedTuningKey, tuningKey, StringComparison.Ordinal);

                var stopwatch = Stopwatch.StartNew();
                var context = EnsureContextLoaded(model, modelPath);
                stopwatch.Stop();

                var handle = context.NativeHandle;
                var geometry = ReadGeometry(handle);

                return new LlmContextProbe
                {
                    ModelId = model.Id,
                    ModelFileBytes = new FileInfo(modelPath).Length,
                    ContextSize = geometry.ContextSize,
                    BatchSize = geometry.BatchSize,
                    UBatchSize = geometry.UBatchSize,
                    // MaxSeq is probe-only: the batch geometry is what the bench needs, and a
                    // sequence count is not a timing input.
                    MaxSeq = handle.MaxSeq,
                    Threads = geometry.Threads,
                    ThreadsBatch = geometry.ThreadsBatch,
                    FlashAttentionRequested = LlmRuntimeTuning.FlashAttention,
                    TuningKey = tuningKey,
                    LoadMs = reused ? 0 : stopwatch.ElapsedMilliseconds,
                    ReusedExistingContext = reused
                };
            }
            finally
            {
                _inferenceLock.Release();
            }
        }

        private static ModelParams BuildModelParams(LocalModelDescriptor model, string modelPath) => new(modelPath)
        {
            // ContextSize and Threads are asymmetric on ModelParams in LLamaSharp 0.27: ContextSize
            // is uint? and Threads is int?. Both were uint in older releases, so the casts here
            // look arbitrary and are not — they were confirmed against the shipped assembly.
            //
            // The runtime override wins when set, which is how one build can A/B the thread counts and
            // context size without being rebuilt. Unset means the descriptor's value, i.e. the shipped
            // one. BatchThreads has no descriptor value of its own and falls back to Threads.
            ContextSize = (uint)(LlmRuntimeTuning.ContextSize ?? model.ContextSize),
            Threads = LlmRuntimeTuning.Threads ?? model.Threads,

            // Separate from Threads on purpose, and the distinction is the whole point of this line.
            // llama.cpp uses n_threads for *generation* and n_threads_batch for *prompt processing*,
            // and ModelParams.BatchThreads is an `int?` that defaults to null — so passing only
            // Threads left prompt processing on llama.cpp's own default, outside the app's control.
            // Measured 2026-09-30: a threads=1..8 sweep moved decode 3.6x while time-to-first-token
            // stayed flat at 9.2-9.5 s, which is the signature of the batch path never being told.
            // Defaulting to the same value as Threads is what "the thread count" means to a caller.
            BatchThreads = LlmRuntimeTuning.BatchThreads ?? model.Threads,

            // The batch geometry. Until 2026-09-30 these were left entirely to LLamaSharp, so the
            // values below are its own defaults and writing them out changes nothing — but they are
            // written out explicitly, and as named constants, so that (a) the override has somewhere
            // to fall back to that is not a magic number inline, and (b) a future LLamaSharp changing
            // its default cannot silently move this app's behaviour.
            //
            // n_batch is what the executor chunks the prompt by; n_ubatch is the physical batch a
            // compute graph is built for, and the one whose buffer can fail to allocate on a 6 GB
            // phone. Measured 2026-09-30: prefill costs ~600 ms per prompt token, which is ~0.66 of a
            // decode step — far too close to it for the weights to be read once per batch.
            BatchSize = LlmRuntimeTuning.BatchSize is int batchSize
                ? (uint)batchSize
                : (uint)LlmRuntimeTuning.DefaultBatchSize,
            UBatchSize = LlmRuntimeTuning.UBatchSize is int uBatchSize
                ? (uint)uBatchSize
                : (uint)LlmRuntimeTuning.DefaultUBatchSize,

            // null is llama.cpp's AUTO, which is what this app has always used.
            FlashAttention = LlmRuntimeTuning.FlashAttention,

            // mmap is the important one on Android: it lets the kernel evict weight pages under
            // memory pressure instead of the low-memory killer taking the whole process.
            UseMemorymap = true,

            // Keep the KV cache quantized. At 2048 context this is the difference between ~110 MB
            // and ~220 MB for a 1.7B model.
            TypeK = LLama.Native.GGMLType.GGML_TYPE_Q8_0,
            TypeV = LLama.Native.GGMLType.GGML_TYPE_Q8_0
        };

        /// <summary>
        /// The header every supported template ends the prompt with once the turn is handed to the
        /// assistant. Kept as one constant because two places depend on it agreeing with itself:
        /// <see cref="BuildFallbackPrompt"/> writes it, and
        /// <see cref="ApplyThinkingSuppression"/> only appends when it is already there.
        /// </summary>
        private const string AssistantHeader = "<|im_start|>assistant\n";

        /// <summary>
        /// Applies the model's own chat template. Templates matter: the GGUF carries the exact
        /// format the model was trained on, and hand-rolled prompt formats measurably degrade
        /// small models.
        /// </summary>
        private string BuildPrompt(LlmChatRequest request)
        {
            var messages = BuildEffectiveMessages(request);
            return ApplyThinkingSuppression(BuildTemplatedPrompt(messages));
        }

        private string BuildTemplatedPrompt(IReadOnlyList<LlmMessage> messages)
        {
            if (_weights is null)
            {
                return BuildFallbackPrompt(messages);
            }

            try
            {
                var template = new LLamaTemplate(_weights) { AddAssistant = true };
                foreach (var message in messages)
                {
                    template.Add(RoleName(message.Role), message.Content);
                }
                return Encoding.UTF8.GetString(template.Apply());
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[LocalLlama] Chat template failed, using fallback: {ex.Message}");
                return BuildFallbackPrompt(messages);
            }
        }

        /// <summary>
        /// Pre-closes the reasoning block for models that would otherwise spend the whole output
        /// budget thinking instead of answering. See
        /// <see cref="LocalModelDescriptor.DisableThinkingPrefill"/> for the measurement behind it.
        ///
        /// Applied after templating rather than through the template's own variables: the GGUF's
        /// embedded template is the authority on the wire format here, and whether LLamaSharp
        /// surfaces a given template variable is not something this class should depend on.
        /// </summary>
        private string ApplyThinkingSuppression(string prompt)
        {
            var prefill = ResolveConfiguredModel()?.DisableThinkingPrefill;
            if (string.IsNullOrEmpty(prefill))
            {
                return prompt;
            }

            // Only when the template actually handed the turn to the assistant. If it did not, the
            // prompt is in a shape this class does not recognise, and appending text could put it
            // in the wrong place — worse than leaving the model to think.
            if (!prompt.EndsWith(AssistantHeader, StringComparison.Ordinal))
            {
                Debug.WriteLine(
                    "[LocalLlama] Thinking suppression skipped: prompt does not end with the "
                    + "assistant header.");
                return prompt;
            }

            return prompt + prefill;
        }

        /// <summary>
        /// Prepends the tool catalogue as a system turn when tools are in play.
        ///
        /// The local backend has no native tool-calling channel, so the definitions have to travel
        /// in the prompt. Doing it here rather than at the call site means every local request is
        /// consistent, and it is the same reasoning that keeps the grammar in this class: the
        /// backend owns the wire format, the agent layer owns the decision.
        /// </summary>
        private static IReadOnlyList<LlmMessage> BuildEffectiveMessages(LlmChatRequest request)
        {
            if (request.Tools.Count == 0)
            {
                return request.Messages;
            }

            var instructions = ToolPromptBuilder.BuildToolInstructions(request.Tools);
            if (string.IsNullOrEmpty(instructions))
            {
                return request.Messages;
            }

            var messages = new List<LlmMessage>(request.Messages.Count + 1)
            {
                LlmMessage.System(instructions)
            };

            messages.AddRange(request.Messages);
            return messages;
        }

        private static string BuildFallbackPrompt(IReadOnlyList<LlmMessage> messages)
        {
            var sb = new StringBuilder();
            foreach (var message in messages)
            {
                sb.Append("<|im_start|>").Append(RoleName(message.Role)).Append('\n');
                sb.Append(message.Content).Append("<|im_end|>\n");
            }
            sb.Append(AssistantHeader);
            return sb.ToString();
        }

        private static string RoleName(LlmRole role) => role switch
        {
            LlmRole.System => "system",
            LlmRole.Assistant => "assistant",
            LlmRole.Tool => "tool",
            _ => "user"
        };
#endif

        private LocalModelDescriptor? ResolveConfiguredModel() =>
            LocalModelCatalog.FindById(_settingsService.LocalLlmModelId);

        private void DisposeModel()
        {
#if LLAMA_LOCAL
            _context?.Dispose();
            _context = null;
            _weights?.Dispose();
            _weights = null;
            _loadedModelPath = null;
            _loadedTuningKey = null;
#endif
        }

        /// <summary>
        /// Frees the model. Two details here are deliberate, and both are about the same failure:
        /// llama.cpp does not validate the <c>llama_context*</c> it is handed, so calling into a
        /// context that has already been released is a SIGSEGV rather than an exception — three
        /// tombstones on 2026-09-30, all inside <c>llama_n_ctx</c> with <c>x0 = 0</c>.
        ///
        /// 1. The lock is taken first, so teardown cannot free native state under a decode that is
        ///    still running. It is best effort with a deadline: leaking a 1 GB model is worse than
        ///    a late free, but a <c>Dispose</c> that never returns is worse than both.
        /// 2. The semaphore itself is deliberately NOT disposed. A waiter parked on it would then
        ///    throw <see cref="ObjectDisposedException"/> out of its own <c>finally</c> block, and
        ///    <see cref="SemaphoreSlim"/> holds no unmanaged resources, so it needs no teardown.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            var acquired = false;
            try
            {
                acquired = _inferenceLock.Wait(TimeSpan.FromSeconds(10));
            }
            catch (ObjectDisposedException)
            {
                // Already torn down elsewhere; there is nothing left to protect.
            }

            try
            {
                DisposeModel();
            }
            finally
            {
                if (acquired)
                {
                    _inferenceLock.Release();
                }
            }
        }
    }
}
