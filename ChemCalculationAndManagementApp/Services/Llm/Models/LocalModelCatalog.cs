using System;
using System.Collections.Generic;
using System.Linq;

namespace ChemCalculationAndManagementApp.Services.Llm.Models
{
    /// <summary>
    /// What a model is good for. The distinction is not cosmetic: tool calling is the capability
    /// aggressive quantization damages most, so a model that is excellent for chat can be a poor
    /// agent and vice versa. See doc/local-llm-android-options.md §5.1.
    /// </summary>
    public enum LocalModelTier
    {
        /// <summary>Fastest and smallest. Lowest quality, for short answers on weak hardware.</summary>
        Fastest,

        /// <summary>Best quality per byte for conversational use.</summary>
        Chat,

        /// <summary>Trained for function calling. Slower and larger, but the only tier that
        /// should be trusted with an agentic loop.</summary>
        ToolCalling
    }

    /// <summary>
    /// A downloadable GGUF model.
    ///
    /// <see cref="FileName"/> is intentionally nullable. Hardcoding a filename against a
    /// Hugging Face repo is fragile — repos get re-uploaded and quant names drift — so when it is
    /// null the download service resolves the real filename from the repo's file listing and
    /// matches <see cref="FileNameSuffix"/>. Set it explicitly only once you have confirmed the
    /// name and pinned a hash. Every shipped entry now does both, so resolution never has to
    /// touch the network; the suffix stays as a second opinion and as the error message's wording.
    /// </summary>
    public sealed record LocalModelDescriptor
    {
        /// <summary>Stable key used in settings. Never change once shipped.</summary>
        public required string Id { get; init; }

        public required string DisplayName { get; init; }

        /// <summary>Hugging Face repo, e.g. "prism-ml/Ternary-Bonsai-1.7B-gguf".</summary>
        public required string RepoId { get; init; }

        /// <summary>Exact file name, or null to resolve from the repo listing.</summary>
        public string? FileName { get; init; }

        /// <summary>Matched against the repo's file list when <see cref="FileName"/> is null.</summary>
        public required string FileNameSuffix { get; init; }

        /// <summary>Approximate size, used for the pre-flight disk-space check and the UI.
        /// The real value comes from Content-Length at download time.</summary>
        public required long ApproxSizeBytes { get; init; }

        public required LocalModelTier Tier { get; init; }

        /// <summary>
        /// Context window to actually use. Deliberately far below what the model advertises:
        /// the KV cache is the memory trap on a 6 GB device, not the weights.
        /// </summary>
        public int ContextSize { get; init; } = 2048;

        /// <summary>
        /// Generation thread count, i.e. llama.cpp's <c>n_threads</c>.
        ///
        /// 6 is measured, not inferred. The previous value of 4 carried the comment "more threads is
        /// slower — not faster", which was never tested and is wrong on this silicon: sweeping
        /// 1,2,3,4,6,8 gave 0.39 / 0.76 / 0.85 / 1.10 / **1.43** / 1.09 tok/s, reproduced twice. 6 beats
        /// the old default by ~30%, and the 2-4 range the design notes recommended is the *worst* part
        /// of the curve apart from a single thread.
        ///
        /// The reason the "wait on the slowest thread" intuition fails here: decode is memory-bandwidth
        /// bound, not compute bound, so the little cores still add useful outstanding loads even though
        /// each one is individually slow. The barrier costs less than the extra parallelism gains —
        /// until 8, where the two big cores are oversubscribed and it tips back.
        ///
        /// ⚠ This is <c>n_threads</c> only. Prompt processing uses <c>n_threads_batch</c>, which is a
        /// separate field — see <c>LlmRuntimeTuning.BatchThreads</c>.
        /// </summary>
        public int Threads { get; init; } = 6;

        /// <summary>
        /// Text to append to the prompt's assistant header to pre-close a reasoning block, for
        /// models that otherwise spend their whole output budget thinking.
        ///
        /// Measured on the Infinix X663B, Qwen3-1.7B Q4_K_M: asked "what is a mole?" it emitted
        /// 1919 and then 2008 characters of <c>&lt;think&gt;</c> and hit the 512-token cap with the
        /// block still open — no answer at all, twice, at ~0.6 tok/s. The same model asked "what is
        /// 2+2?" closed its reasoning at 435 characters and answered correctly, so the failure is
        /// budget exhaustion rather than a broken model.
        ///
        /// Qwen3's template emits exactly this text when it is asked not to think, so appending it
        /// after the assistant header is equivalent to disabling thinking, without depending on
        /// LLamaSharp exposing the template's own variables. It is opt-in per model because
        /// injecting a thinking block into a model that does not use one would corrupt the prompt.
        /// </summary>
        public string? DisableThinkingPrefill { get; init; }

        /// <summary>
        /// SHA-256 of the model file. Null means "verify length only". Populate before shipping
        /// so a truncated or tampered download cannot be silently loaded.
        ///
        /// Obtained from the Hugging Face tree API — note it is
        /// <c>/api/models/{repo}/tree/main?recursive=true</c>, whose <c>lfs.oid</c> is the file's
        /// SHA-256. The sibling listing at <c>/api/models/{repo}?blobs=true</c> reports sizes but
        /// **no** oid, so querying only that endpoint looks like "this file has no hash".
        /// Re-verify by re-running that query after any repo change.
        /// </summary>
        public string? Sha256 { get; init; }

        /// <summary>True for gated repos (e.g. some Gemma builds) that need an HF token.</summary>
        public bool RequiresAuthToken { get; init; }

        public string Notes { get; init; } = string.Empty;

        /// <summary>
        /// Bytes needed free before starting, including room for the .part file plus headroom
        /// for the KV cache and runtime.
        /// </summary>
        public long RequiredFreeBytes => ApproxSizeBytes + (256L * 1024 * 1024);

        public string ApproxSizeDisplay => ApproxSizeBytes >= 1024L * 1024 * 1024
            ? $"{ApproxSizeBytes / (1024.0 * 1024 * 1024):0.00} GB"
            : $"{ApproxSizeBytes / (1024.0 * 1024):0} MB";
    }

    /// <summary>
    /// The models this app offers for on-device inference.
    ///
    /// Sizing rule of thumb for the target device (Helio G88, 6 GB, 13.41 GB/s memory
    /// bandwidth): <c>tok/s ≈ 6.7 / size_in_GB</c>. Anything above roughly 1.5 GB is below the
    /// usable threshold.
    ///
    /// **Invariant: every entry pins both <see cref="LocalModelDescriptor.FileName"/> and
    /// <see cref="LocalModelDescriptor.Sha256"/>.** A null hash degrades verification to
    /// length-only, and a null filename costs a repo-API round-trip and can resolve ambiguously
    /// once a repo gains a second matching quant. A test enforces both.
    /// </summary>
    public static class LocalModelCatalog
    {
        /// <summary>
        /// Qwen3's chat template emits this verbatim when it is told not to think. Shared by every
        /// Qwen3 entry so the two cannot drift apart. See
        /// <see cref="LocalModelDescriptor.DisableThinkingPrefill"/>.
        /// </summary>
        public const string QwenThinkingOff = "<think>\n\n</think>\n\n";

        public static IReadOnlyList<LocalModelDescriptor> All { get; } = new[]
        {
            new LocalModelDescriptor
            {
                Id = "bonsai-1.7b-q1",
                DisplayName = "Bonsai 1.7B (1-bit)",
                RepoId = "prism-ml/Bonsai-1.7B-gguf",
                FileName = "Bonsai-1.7B-Q1_0.gguf",
                FileNameSuffix = "Q1_0.gguf",
                Sha256 = "3d7c6c90dd98717a203adb22d5eacd2581850e40aa5327e144b97766cae5f7e3",
                ApproxSizeBytes = 248_302_272L,
                Tier = LocalModelTier.Fastest,
                ContextSize = 2048,
                Notes = "Smallest usable model. Q1_0 is merged into mainline llama.cpp, so it needs "
                      + "no fork. Expect ~28 tok/s. Weak at tool calling — chat only."
            },

            new LocalModelDescriptor
            {
                Id = "ternary-bonsai-1.7b",
                DisplayName = "Ternary Bonsai 1.7B",
                RepoId = "prism-ml/Ternary-Bonsai-1.7B-gguf",
                FileName = "Ternary-Bonsai-1.7B-Q2_0_g64.gguf",
                FileNameSuffix = "Q2_0_g64.gguf",
                Sha256 = "6d0ecb3d9055969b5cde332b6fdb60e67ed3599e9f73e56b977731e1467e5c91",
                ApproxSizeBytes = 490_163_968L,
                Tier = LocalModelTier.Chat,
                ContextSize = 2048,
                Notes = "Best quality per byte for chat. Use the Q2_0_g64 packing, NOT PQ2_0 — "
                      + "the latter needs PrismML fork binaries. Expect ~15 tok/s. Loses 29% of "
                      + "its tool-calling ability to quantization, so do not use it as an agent."
            },

            new LocalModelDescriptor
            {
                Id = "qwen3.5-0.8b-q4",
                DisplayName = "Qwen3.5 0.8B (Q4)",
                RepoId = "unsloth/Qwen3.5-0.8B-GGUF",
                FileName = "Qwen3.5-0.8B-Q4_K_M.gguf",
                FileNameSuffix = "Q4_K_M.gguf",
                Sha256 = "bd258782e35f7f458f8aced1adc053e6e92e89bc735ba3be89d38a06121dc517",
                ApproxSizeBytes = 532_517_120L,
                Tier = LocalModelTier.Fastest,
                ContextSize = 2048,
                DisableThinkingPrefill = QwenThinkingOff,
                Notes = "Current-generation small model, good instruction following for its size. "
                      + "Expect ~13 tok/s. Tool calling is unproven at this size."
            },

            new LocalModelDescriptor
            {
                Id = "qwen3-1.7b-q4",
                DisplayName = "Qwen3 1.7B (Q4_K_M)",
                // NOT Qwen/Qwen3-1.7B-GGUF: that repo holds only Qwen3-1.7B-Q8_0.gguf, so the
                // Q4_K_M suffix could never resolve and the download threw at runtime. The
                // official quantised repo is unsloth's.
                RepoId = "unsloth/Qwen3-1.7B-GGUF",
                FileName = "Qwen3-1.7B-Q4_K_M.gguf",
                FileNameSuffix = "Q4_K_M.gguf",
                Sha256 = "b139949c5bd74937ad8ed8c8cf3d9ffb1e99c866c823204dc42c0d91fa181897",
                ApproxSizeBytes = 1_107_409_472L,
                Tier = LocalModelTier.ToolCalling,
                ContextSize = 2048,
                DisableThinkingPrefill = QwenThinkingOff,
                Notes = "The compromise when one model must serve both chat and tools. BFCLv3 71.8 "
                      + "— the best tool caller per byte that fits this device. Expect ~7 tok/s. "
                      + "⚠ Measured on the X663B at ~0.6-1.1 tok/s, roughly 7-10x below this "
                      + "estimate — see doc/device-verification-plan.md Step 3. The ~7 tok/s figure "
                      + "is not yet reproduced on hardware and should not be relied on for timeouts."
            },

            new LocalModelDescriptor
            {
                Id = "minicpm5-2b-q4",
                DisplayName = "MiniCPM5 2B (Q4_K_M)",
                RepoId = "openbmb/MiniCPM5-2B-GGUF",
                FileName = "MiniCPM5-2B-Q4_K_M.gguf",
                FileNameSuffix = "Q4_K_M.gguf",
                Sha256 = "ec2d5801640099e97d8d7e8003ad4d81f336e757811f03a26173dddf386602fd",
                ApproxSizeBytes = 1_561_318_368L,
                Tier = LocalModelTier.ToolCalling,
                ContextSize = 2048,
                Notes = "Purpose-built for on-device agents: BFCL v4 66.6, tau2-Bench Telecom 97.1, "
                      + "Apache-2.0, standard LlamaForCausalLM. Only 2 KV heads, so long tool "
                      + "schemas are cheap. Expect ~4.3 tok/s. Set min_p=0.0 — the llama.cpp "
                      + "default of 0.05 causes repetition loops on this model."
            }
        };

        public static LocalModelDescriptor? FindById(string? id) =>
            string.IsNullOrWhiteSpace(id)
                ? null
                : All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Whether a model may be put behind the agent.
        ///
        /// The single definition of the rule, so the backend that reports the capability and the UI
        /// that labels it cannot drift apart. <see cref="LocalModelTier"/> is the whole of it — see
        /// its own summary for why tool calling is the axis: aggressive quantization damages that
        /// capability first, which is why this catalogue says of <c>bonsai</c> "weak at tool
        /// calling — chat only" and of <c>ternary-bonsai</c> "do not use it as an agent".
        ///
        /// ⚠ <b>This rule existed and was never enforced.</b> It was written as
        /// <see cref="ForToolCalling"/>, whose own doc says "filtering the picker by this is the
        /// cheapest possible guard against a bad user choice" — but that method had <b>no
        /// production caller</b>, only a test. So a chat-only model could be selected as the only
        /// model and the agent would run on it regardless: the picker labelled it "chat only" via
        /// <c>ModelManagerViewModel.TierText</c> and nothing anywhere acted on the label. A grammar
        /// makes a tool call <i>well-formed</i>, never <i>correct</i>, so a chat-only model behind a
        /// grammar mis-selects confidently — which is the failure mode this project has already
        /// measured once (the write tool chosen 8/8 for a read question). Consulted from
        /// <c>LocalLlamaService.SupportsToolCalling</c> since 2026-09-30.
        /// </summary>
        public static bool IsAgentCapable(string? modelId) =>
            FindById(modelId)?.Tier == LocalModelTier.ToolCalling;

        /// <summary>
        /// Models that are safe to put behind an agentic loop. Expressed through
        /// <see cref="IsAgentCapable"/> rather than repeating the tier test, so the two cannot
        /// disagree.
        /// </summary>
        public static IEnumerable<LocalModelDescriptor> ForToolCalling() =>
            All.Where(m => IsAgentCapable(m.Id));

        /// <summary>
        /// Direct download URL for a resolved model file.
        /// </summary>
        public static string BuildDownloadUrl(LocalModelDescriptor model, string resolvedFileName) =>
            $"https://huggingface.co/{model.RepoId}/resolve/main/{Uri.EscapeDataString(resolvedFileName)}?download=true";

        /// <summary>Repo metadata endpoint, used to resolve a filename when it is not pinned.</summary>
        public static string BuildRepoApiUrl(LocalModelDescriptor model) =>
            $"https://huggingface.co/api/models/{model.RepoId}";
    }
}
