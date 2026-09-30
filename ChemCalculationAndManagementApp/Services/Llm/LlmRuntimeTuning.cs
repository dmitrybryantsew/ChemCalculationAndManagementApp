namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// Which grammar-optimization mode the sampler should use.
    ///
    /// Deliberately a local enum rather than <c>DefaultSamplingPipeline.GrammarOptimizationMode</c>:
    /// that type only exists when LLamaSharp is compiled in, and this file has to compile for every
    /// TFM. The mapping onto the real enum happens inside <c>#if LLAMA_LOCAL</c>.
    /// </summary>
    public enum LlmGrammarOptimization
    {
        /// <summary>Whatever the production code chooses. Not "off".</summary>
        Default = 0,

        /// <summary>No optimization: the grammar is applied to the entire vocabulary every token.</summary>
        None,

        /// <summary>Return early by applying the grammar only to the selected token.</summary>
        Basic,

        /// <summary>Return early by applying the grammar to the top-K tokens.</summary>
        Extended
    }

    /// <summary>
    /// What llama.cpp actually ended up with, read back from the live context rather than inferred
    /// from the parameters that were passed in.
    ///
    /// This exists because the two can differ. llama.cpp adjusts <c>n_batch</c>, <c>n_ubatch</c> and
    /// <c>n_ctx</c> at context-creation time — it clamps them against each other and against the
    /// model's training context, and it may fall back to a smaller micro-batch when the compute
    /// buffer will not allocate. None of that is visible from the outside, and on a 6 GB phone it is
    /// the difference between prompt processing being batched and not.
    /// </summary>
    public sealed record LlmContextProbe
    {
        public required string ModelId { get; init; }
        public required long ModelFileBytes { get; init; }

        /// <summary>llama.cpp's <c>llama_n_ctx</c> — the context actually allocated.</summary>
        public required uint ContextSize { get; init; }

        /// <summary>llama.cpp's <c>llama_n_batch</c> — the logical batch the executor chunks by.</summary>
        public required uint BatchSize { get; init; }

        /// <summary>llama.cpp's <c>llama_n_ubatch</c> — the physical batch a graph is built for.</summary>
        public required uint UBatchSize { get; init; }

        /// <summary>llama.cpp's <c>llama_n_seq_max</c>.</summary>
        public required uint MaxSeq { get; init; }

        /// <summary><c>n_threads</c> (generation), read from the native library, or null if unavailable.</summary>
        public int? Threads { get; init; }

        /// <summary><c>n_threads_batch</c> (prompt processing), read from the native library, or null.</summary>
        public int? ThreadsBatch { get; init; }

        /// <summary>The flash-attention value the app asked for; null means llama.cpp's AUTO.</summary>
        public bool? FlashAttentionRequested { get; init; }

        /// <summary>The tuning key this context was built under — see <see cref="LlmRuntimeTuning.ReloadKey"/>.</summary>
        public required string TuningKey { get; init; }

        /// <summary>Wall-clock cost of loading weights and creating the context, if this call created it.</summary>
        public long LoadMs { get; init; }

        /// <summary>True when this call reused an already-loaded context rather than building one.</summary>
        public bool ReusedExistingContext { get; init; }
    }

    /// <summary>
    /// A separated prefill/decode measurement, taken on a caller-supplied prompt through the same
    /// context and the same inference loop that serve a real request.
    ///
    /// This exists because the two halves of a request scale with different things — prefill with
    /// prompt length, decode with model size — and every instrument the app had before reported only
    /// their sum. <c>chat</c> gives one wall-clock figure for "send and wait", which conflates the two
    /// *and* varies with the conversation history it appends to. <c>agent</c> is repeatable but carries
    /// the ~382-token tool schema and may run the model twice when it picks a tool.
    ///
    /// So neither could answer the only question an A/B of <c>flashAttention</c> or <c>threads</c> is
    /// asking: which half moved?
    /// </summary>
    public sealed record LlmBenchResult
    {
        public required string ModelId { get; init; }

        /// <summary>Prompt length actually tokenised, so the prefill figure has a denominator.</summary>
        public required int PromptTokens { get; init; }

        /// <summary>Wall-clock cost of the one batched prompt decode.</summary>
        public required long PrefillMs { get; init; }

        /// <summary>How many single-token decodes were timed.</summary>
        public required int DecodeTokens { get; init; }

        /// <summary>Wall-clock cost of those decodes, sampler included.</summary>
        public required long DecodeMs { get; init; }

        public double PrefillMsPerToken => PromptTokens > 0 ? (double)PrefillMs / PromptTokens : 0;

        public double DecodeMsPerToken => DecodeTokens > 0 ? (double)DecodeMs / DecodeTokens : 0;

        /// <summary>
        /// The live context's own numbers. A timing is never reportable without them: the same prompt
        /// costs different amounts at a different <c>n_ctx</c> or thread count, and the tuning key is
        /// what makes two runs provably comparable.
        /// </summary>
        public required uint ContextSize { get; init; }

        /// <inheritdoc cref="LlmContextProbe.BatchSize"/>
        public required uint BatchSize { get; init; }

        /// <inheritdoc cref="LlmContextProbe.UBatchSize"/>
        public required uint UBatchSize { get; init; }

        /// <inheritdoc cref="LlmContextProbe.Threads"/>
        public int? Threads { get; init; }

        /// <inheritdoc cref="LlmContextProbe.ThreadsBatch"/>
        public int? ThreadsBatch { get; init; }

        /// <inheritdoc cref="LlmContextProbe.FlashAttentionRequested"/>
        public bool? FlashAttentionRequested { get; init; }

        /// <inheritdoc cref="LlmContextProbe.TuningKey"/>
        public required string TuningKey { get; init; }

        /// <summary>
        /// True when this call paid for a model load. A first run after a tuning change is a reload,
        /// and its timings include the load — so this has to be visible or two arms of an A/B can be
        /// compared while one of them is not measuring the same thing.
        /// </summary>
        public required bool LoadedThisCall { get; init; }

        public long LoadMs { get; init; }
    }

    /// <summary>
    /// Process-local overrides for the LLM knobs that are otherwise compile-time constants.
    ///
    /// These exist because a single build has to be able to A/B the parameters that dominate
    /// on-device latency. The alternative is one ~20-minute build per candidate, and the parameters
    /// are not user-facing settings — <c>ISettingsService</c> deliberately exposes only the provider
    /// and the model choice, so there is nowhere legitimate to persist them.
    ///
    /// <b>Every override defaults to unset, and unset means "use the code's own value".</b> Nothing
    /// here changes production behaviour unless the DevConsole sets it, and nothing is persisted: a
    /// restart restores the built-in values, so a stale override cannot silently survive into a
    /// measurement the operator did not intend.
    /// </summary>
    public static class LlmRuntimeTuning
    {
        // `volatile` is allowed on an enum-typed field (its underlying type is an int) but NOT on a
        // Nullable<int>, so the ints use 0 as "unset" instead. 0 is not a legal value for any of
        // these knobs, which is what makes the sentinel safe rather than merely conventional.
        private static volatile LlmGrammarOptimization _grammarOptimization;
        private static volatile int _threads;
        private static volatile int _batchThreads;
        private static volatile int _contextSize;
        private static volatile int _batchSize;
        private static volatile int _uBatchSize;

        // FlashAttention is a `bool?`, which `volatile` cannot hold either, so it gets an explicit
        // tri-state: 0 unset, 1 true, 2 false. 0 is not a value `bool?` can be, so it stays a
        // sentinel rather than a silent third option.
        private static volatile int _flashAttention;


        public static LlmGrammarOptimization GrammarOptimization
        {
            get => _grammarOptimization;
            set => _grammarOptimization = value;
        }

        /// <summary>
        /// Threads for *generation* (llama.cpp's <c>n_threads</c>), or null to use the descriptor.
        ///
        /// This is not the knob that controls prompt processing. See <see cref="BatchThreads"/>.
        /// </summary>
        public static int? Threads
        {
            get => _threads > 0 ? _threads : null;
            set => _threads = value is > 0 ? value.Value : 0;
        }

        /// <summary>
        /// Threads for *prompt processing* (llama.cpp's <c>n_threads_batch</c>), or null to use the
        /// descriptor.
        ///
        /// This exists because it was, until 2026-09-30, impossible to set. llama.cpp keeps
        /// <c>n_threads</c> and <c>n_threads_batch</c> as separate context parameters, and
        /// <c>ModelParams.BatchThreads</c> is an <c>int?</c> that defaults to null — so passing only
        /// <c>Threads</c> left prompt processing on llama.cpp's own default and no thread sweep could
        /// touch it. Measured symptom: time-to-first-token stayed flat at 9.2–9.5 s across
        /// <c>threads=1..8</c> while decode improved 3.6×.
        /// </summary>
        public static int? BatchThreads
        {
            get => _batchThreads > 0 ? _batchThreads : null;
            set => _batchThreads = value is > 0 ? value.Value : 0;
        }

        /// <summary>Context size, or null to use the model descriptor's own value.</summary>
        public static int? ContextSize
        {
            get => _contextSize > 0 ? _contextSize : null;
            set => _contextSize = value is > 0 ? value.Value : 0;
        }

        /// <summary>
        /// LLamaSharp 0.27's own defaults for <c>ModelParams.BatchSize</c> / <c>UBatchSize</c>,
        /// confirmed against the shipped assembly (`ModelParams.cs:53` and `:56`).
        ///
        /// Spelled out rather than left implicit so that "unset" has a named fallback the DevConsole can
        /// compare a read-back against, and so a future LLamaSharp changing its default cannot quietly
        /// move this app's behaviour. Writing these values out changes nothing: they are already what
        /// the app has always passed through.
        /// </summary>
        public const int DefaultBatchSize = 512;

        /// <inheritdoc cref="DefaultBatchSize"/>
        public const int DefaultUBatchSize = 512;

        /// <summary>
        /// llama.cpp's <c>n_batch</c> — the logical batch the prompt is chunked into — or null for
        /// LLamaSharp's own default (512).
        ///
        /// This is the knob that decides whether prompt processing is one pass over the weights or
        /// one pass per prompt token, so it is the first thing to sweep when prefill is slow.
        /// </summary>
        public static int? BatchSize
        {
            get => _batchSize > 0 ? _batchSize : null;
            set => _batchSize = value is > 0 ? value.Value : 0;
        }

        /// <summary>
        /// llama.cpp's <c>n_ubatch</c> — the physical micro-batch a compute graph is built for — or
        /// null for LLamaSharp's own default (512).
        ///
        /// <c>n_ubatch</c> is the one that costs memory: the compute buffer is sized from it, and
        /// when it will not allocate llama.cpp retries smaller, which is invisible from outside and
        /// is the leading explanation for a batch that does not behave like one.
        /// </summary>
        public static int? UBatchSize
        {
            get => _uBatchSize > 0 ? _uBatchSize : null;
            set => _uBatchSize = value is > 0 ? value.Value : 0;
        }

        /// <summary>
        /// Flash attention: null leaves llama.cpp on AUTO, which is what the app has always done.
        ///
        /// ⚠ <b><c>false</c> is not a usable arm on this build.</b> The app pins <c>TypeK</c>/<c>TypeV</c>
        /// to Q8_0, and llama.cpp cannot build a context with a quantised KV cache and flash attention
        /// disabled — <c>llama_init_from_model</c> returns NULL. Measured 2026-09-30: setting it to
        /// <c>false</c> made <c>llmprobe</c> — context creation alone, no inference involved — kill the
        /// process with SIGSEGV in <c>llama_n_ctx</c>, <c>x0 = 0</c>, which is the same tombstone shape
        /// as a use-after-dispose and was misread as one. <c>LocalLlamaService</c> now refuses it with a
        /// managed exception instead. <b>The comparison worth making is <c>auto</c> against <c>true</c>.</b>
        /// </summary>
        public static bool? FlashAttention
        {
            get => _flashAttention switch { 1 => true, 2 => false, _ => null };
            set => _flashAttention = value switch { true => 1, false => 2, _ => 0 };
        }

        /// <summary>
        /// Identifies the values that require the model and its context to be rebuilt.
        ///
        /// Threads, batch threads, context size and the batch geometry are all fixed when the context
        /// is created, so changing any of them has no effect on an already-loaded one — the next
        /// inference would silently keep the old values and the measurement would be of nothing.
        /// <c>LocalLlamaService</c> therefore keys its cache on this string as well as on the model
        /// path.
        /// </summary>
        public static string ReloadKey =>
            $"{_threads}/{_batchThreads}/{_contextSize}/{_batchSize}/{_uBatchSize}/{_flashAttention}";

        /// <summary>True when nothing has been overridden, i.e. the build's own values are in force.</summary>
        public static bool IsPristine =>
            _grammarOptimization == LlmGrammarOptimization.Default
            && _threads == 0 && _batchThreads == 0 && _contextSize == 0
            && _batchSize == 0 && _uBatchSize == 0 && _flashAttention == 0;

        public static void Reset()
        {
            GrammarOptimization = LlmGrammarOptimization.Default;
            Threads = null;
            BatchThreads = null;
            ContextSize = null;
            BatchSize = null;
            UBatchSize = null;
            FlashAttention = null;
        }
    }
}
