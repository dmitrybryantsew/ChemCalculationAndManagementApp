using System;
using System.Collections.Generic;
using System.Linq;

namespace ChemCalculationAndManagementApp.Services.Asr;

/// <summary>
/// Which engine implementation backs a testable path.
///
/// This is deliberately separate from the settings strings ("AndroidWhisperCpp", "CpuWhisperNet",
/// ...) that <c>TranscriptionRouterService</c> dispatches on. Those are persisted user preferences
/// and must stay stable; these are internal identities for the test lab.
/// </summary>
public enum AsrEngineKind
{
    /// <summary>Raw JNI into the app's own <c>libwhisper.so</c>. Android only.</summary>
    AndroidWhisperCpp,

    /// <summary>Whisper.net managed binding over ggml. Cross-platform.</summary>
    WhisperNet,

    /// <summary>WhisperNet DirectCompute (sibling repo). Windows only.</summary>
    WhisperNetGpu,

    /// <summary>sherpa-onnx. The only path that streams.</summary>
    SherpaOnnx,

    /// <summary>Vosk. Smallest models, lowest accuracy.</summary>
    Vosk,

    /// <summary>Android's built-in recogniser. Zero model, OEM-dependent.</summary>
    AndroidSpeechRecognizer,

    /// <summary>Cloud baseline (Chutes / OpenAI-compatible proxy).</summary>
    Cloud
}

/// <summary>
/// How much work a path still needs before it can be tested.
///
/// Surfaced in the UI on purpose: the point of the lab is to compare paths, and a path that
/// cannot run yet should say so rather than silently produce no row.
/// </summary>
public enum AsrPathStatus
{
    /// <summary>Wired up, runnable, and known to work.</summary>
    Ready,

    /// <summary>Runs, but only on one platform.</summary>
    ReadyOnOnePlatform,

    /// <summary>
    /// Code exists and should run, but it has never actually been executed on the hardware.
    ///
    /// This status was added because a path was marked <see cref="Ready"/> on the strength of
    /// reading its own source, and it was in fact broken: the Java bridge and the shipped
    /// libwhisper.so disagreed about the JNI class name, so every call would have thrown
    /// UnsatisfiedLinkError. Nothing caught it because nothing had ever run it.
    ///
    /// So: "the code looks right" and "the code works" are different claims, and the catalogue now
    /// has a word for the first one. A path in this state stays <i>runnable</i> — running it is
    /// exactly how it graduates to <see cref="Ready"/>.
    /// </summary>
    Unverified,

    /// <summary>No driver yet — the harness will report it as skipped.</summary>
    NotImplemented
}

/// <summary>
/// One testable ASR path: an engine implementation plus the model format it consumes.
///
/// <see cref="WorksOnWindows"/> matters more than it looks. Every path that runs on Windows can be
/// iterated on a desktop in seconds; only the JNI and Android-API paths force a phone deploy. The
/// fastest way to compare accuracy is therefore to run the cross-platform paths on PC first and
/// only deploy the shortlist.
/// </summary>
public sealed record AsrPathDescriptor
{
    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    public required AsrEngineKind Engine { get; init; }

    public required bool WorksOnWindows { get; init; }

    public required bool WorksOnAndroid { get; init; }

    public required AsrPathStatus Status { get; init; }

    /// <summary>True if the engine can emit partial results while audio is still arriving.</summary>
    public required bool SupportsStreaming { get; init; }

    /// <summary>Model container this engine consumes, e.g. "single .bin (ggml)".</summary>
    public required string ModelFormat { get; init; }

    /// <summary>What is left to build, in one line. Empty for ready paths.</summary>
    public string OutstandingWork { get; init; } = string.Empty;

    /// <summary>
    /// Non-null when <i>this build</i> does not contain what the path needs, even though the path
    /// may be perfectly valid on this platform.
    ///
    /// Platform support and build contents are different questions. The Android native stack is
    /// chosen at build time — the prebuilt whisper.cpp bridge and Whisper.net both ship a
    /// <c>lib/arm64-v8a/libwhisper.so</c>, so an APK has one or the other, never both. A path whose
    /// natives are not in the build must be reported as skipped with this reason rather than run
    /// and reported as a failure: "ran and threw" and "not in this build" are different claims, and
    /// conflating them is how a missing dependency gets misread as a broken engine.
    /// </summary>
    public string? MissingFromBuildReason { get; init; }

    public string Notes { get; init; } = string.Empty;

    public bool IsRunnableOnThisPlatform =>
        Status != AsrPathStatus.NotImplemented && (WorksOnWindows || WorksOnAndroid);

    public string PlatformText => (WorksOnWindows, WorksOnAndroid) switch
    {
        (true, true) => "PC + Android",
        (true, false) => "PC only",
        (false, true) => "Android only",
        _ => "—"
    };

    public string StatusText => Status switch
    {
        AsrPathStatus.Ready => "ready",
        AsrPathStatus.ReadyOnOnePlatform => "partial",
        AsrPathStatus.Unverified => "unverified",
        _ => "not wired"
    };
}

/// <summary>
/// A model file the lab can download, install and feed to a driver.
///
/// Only single-file containers appear here, because the downloader installs one file. That is
/// why sherpa-onnx models are absent: they are loose multi-file sets rather than one file, so
/// supporting them needs a per-model file list. See <see cref="AsrModelCatalogLimitations"/>.
/// </summary>
public sealed record AsrModelDescriptor
{
    /// <summary>Stable key. Never change once shipped — it is persisted in settings.</summary>
    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    /// <summary>Engines that can load this file.</summary>
    public required IReadOnlyList<AsrEngineKind> UsableBy { get; init; }

    /// <summary>Hugging Face repo, e.g. "ggerganov/whisper.cpp".</summary>
    public required string RepoId { get; init; }

    /// <summary>Matched against the repo's file listing when <see cref="FileName"/> is null.</summary>
    public required string FileNameSuffix { get; init; }

    /// <summary>Exact file name, or null to resolve from the repo listing.</summary>
    public string? FileName { get; init; }

    public required long ApproxSizeBytes { get; init; }

    /// <summary>
    /// SHA-256 of the model file. Null means "verify length only" — populate before shipping.
    ///
    /// Taken from <c>lfs.oid</c> on the Hugging Face tree API
    /// (<c>/api/models/{repo}/tree/main?recursive=true</c>), which is the file's SHA-256. The
    /// <c>oid</c> field beside it is the git blob's SHA-1 and is **not** the file hash.
    /// </summary>
    public string? Sha256 { get; init; }

    /// <summary>Language coverage, for filtering the picker.</summary>
    public required bool IsEnglishOnly { get; init; }

    public string Notes { get; init; } = string.Empty;

    /// <summary>
    /// Bytes needed free before starting, including room for the .part file plus runtime headroom.
    /// </summary>
    public long RequiredFreeBytes => ApproxSizeBytes + (128L * 1024 * 1024);

    /// <summary>Megabyte figure for the UI, which is how model sizes are conventionally quoted.</summary>
    public double SizeMb => ApproxSizeBytes / (1024.0 * 1024);

    public string SizeDisplay => ApproxSizeBytes >= 1024L * 1024 * 1024
        ? $"{ApproxSizeBytes / (1024.0 * 1024 * 1024):0.00} GB"
        : $"{SizeMb:0} MB";

    /// <summary>True when a driver exists that can actually load this file.</summary>
    public bool HasRunnableEngine => UsableBy.Any(engine =>
        AsrPathCatalog.Paths.Any(p =>
            p.Engine == engine && p.Status != AsrPathStatus.NotImplemented));
}

/// <summary>
/// The paths and models the ASR lab offers.
///
/// Sizing note for the target device (Infinix Note 11, Helio G88, 6 GB): whisper.cpp on 4 threads
/// runs <c>tiny.en</c> comfortably faster than real time and <c>small.en</c> slower than real time.
/// Push-to-talk tolerates slower-than-real-time; only streaming needs the former.
/// </summary>
public static class AsrPathCatalog
{
    /// <summary>
    /// Every path worth testing, ordered cheapest-to-adopt first.
    ///
    /// "Good enough to include" means: it can plausibly beat the status quo on this device, and
    /// the driver is either already written or small. Paths that would need a new native stack
    /// plus a new interface (streaming) are listed but marked, so the cost is visible instead of
    /// hidden.
    /// </summary>
    public static IReadOnlyList<AsrPathDescriptor> Paths { get; } = new[]
    {
        new AsrPathDescriptor
        {
            Id = "whispercpp-android",
            DisplayName = "whisper.cpp (JNI)",
            Engine = AsrEngineKind.AndroidWhisperCpp,
            WorksOnWindows = false,
            WorksOnAndroid = true,
            Status = AsrPathStatus.Unverified,
            SupportsStreaming = false,
            ModelFormat = "single .bin (ggml)",

            // Absent from a build that swapped in Whisper.net. Reported as skipped-with-a-reason
            // rather than run, so the lab never presents "natives not in this APK" as an engine
            // failure. See AsrPathDescriptor.MissingFromBuildReason.
            MissingFromBuildReason = Transcription.TranscriptionBuildOptions.AndroidUsesWhisperNet
                ? "Not in this build — the Android natives were swapped for Whisper.net "
                + "(-p:AndroidWhisperNetEnabled=true). Use the Whisper.net path, or rebuild without "
                + "that switch."
                : null,

            OutstandingWork = "Bridge realigned to the shipped libwhisper.so symbols; not yet run on "
                            + "a device. Run it here once to confirm, then mark it ready.",
            Notes = "The status quo, and the only path that needs no download to exist at all. Raw "
                  + "JNI into the app's own libwhisper.so, context now cached across utterances. "
                  + "Batch only. The native bridge takes no language argument, so it is English-only "
                  + "by construction."
        },

        new AsrPathDescriptor
        {
            Id = "whispernet-cpu",
            DisplayName = "Whisper.net (CPU)",
            Engine = AsrEngineKind.WhisperNet,
            WorksOnWindows = true,
            WorksOnAndroid = true,
            Status = AsrPathStatus.ReadyOnOnePlatform,
            SupportsStreaming = false,
            ModelFormat = "single .bin (ggml)",
            OutstandingWork = "Android needs -p:AndroidWhisperNetEnabled=true to ship the natives, "
                            + "and has not been run on a device yet. (An earlier note blamed "
                            + "RuntimeIdentifiers; that was wrong — the gate already fires, and the "
                            + "cause was the package reference being scoped to the Windows TFM.)",
            Notes = "Same ggml models as whisper.cpp, ~40 lines of managed code, and it runs on PC "
                  + "today. Its natives are namespaced (libggml-*-whisper.so), so it does not "
                  + "collide with the llama.cpp natives the local-LLM feature adds — which is what "
                  + "makes it the replacement for the hand-rolled JNI stack."
        },

        new AsrPathDescriptor
        {
            Id = "whispernet-gpu",
            DisplayName = "WhisperNet DirectCompute (GPU)",
            Engine = AsrEngineKind.WhisperNetGpu,
            WorksOnWindows = true,
            WorksOnAndroid = false,
            Status = AsrPathStatus.ReadyOnOnePlatform,
            SupportsStreaming = false,
            ModelFormat = "single .bin (ggml)",
            OutstandingWork = "Needs the sibling ..\\..\\Whisper\\ repo built, else throws.",
            Notes = "PC-only baseline for how much a GPU buys on a desktop. Irrelevant on the "
                  + "phone: the Mali-G52 shares the same memory bus, so decode does not speed up."
        },

        new AsrPathDescriptor
        {
            Id = "cloud-baseline",
            DisplayName = "Cloud (Chutes / proxy)",
            Engine = AsrEngineKind.Cloud,
            WorksOnWindows = true,
            WorksOnAndroid = true,
            Status = AsrPathStatus.Ready,
            SupportsStreaming = false,
            ModelFormat = "none (server-side)",
            Notes = "The accuracy ceiling to compare local paths against, and the existing fallback. "
                  + "Needs an API key and a network."
        },

        new AsrPathDescriptor
        {
            Id = "android-speechrecognizer",
            DisplayName = "Android SpeechRecognizer",
            Engine = AsrEngineKind.AndroidSpeechRecognizer,
            WorksOnWindows = false,
            WorksOnAndroid = true,
            Status = AsrPathStatus.NotImplemented,
            SupportsStreaming = true,
            ModelFormat = "none (OEM language pack)",
            OutstandingWork = "Needs a driver; ~1 file, no native dependency.",
            Notes = "Zero download and it streams, but it depends on an OEM or downloaded language "
                  + "pack that cannot be shipped or versioned. Worth measuring, not worth relying on."
        },

        new AsrPathDescriptor
        {
            Id = "sherpa-onnx",
            DisplayName = "sherpa-onnx",
            Engine = AsrEngineKind.SherpaOnnx,
            WorksOnWindows = true,
            WorksOnAndroid = true,
            Status = AsrPathStatus.NotImplemented,
            SupportsStreaming = true,
            ModelFormat = "loose .onnx set: encoder + decoder [+ joiner] + tokens.txt",
            OutstandingWork = "Needs a streaming interface (ITranscriptionService is batch-only) and "
                            + "a per-model multi-file download entry. Packaging is verified — no RID "
                            + "configuration and no archive extractor required.",
            Notes = "The only genuinely streaming option, and the strongest accuracy-per-byte for "
                  + "multilingual. Its int8 20M English model is 42 MB — smaller than the tiny.en "
                  + "already shipping, while adding streaming."
        },

        new AsrPathDescriptor
        {
            Id = "vosk",
            DisplayName = "Vosk",
            Engine = AsrEngineKind.Vosk,
            WorksOnWindows = true,
            WorksOnAndroid = false,
            Status = AsrPathStatus.NotImplemented,
            SupportsStreaming = true,
            ModelFormat = "zip archive of a model directory (alphacephei.com; not HF-listed)",
            OutstandingWork = "Blocked on Android, not merely unwired: the official NuGet package "
                            + "(0.3.38, netstandard2.0, unchanged since 2022) ships win-x64 / "
                            + "linux-x64 / osx natives and no Android .so, so Android would need the "
                            + "AAR plus hand-written JNI.",
            Notes = "Measurable on PC through its win-x64 native, so it is not useless as a floor "
                  + "reference — but it cannot ship on Android. Accuracy is the weakest of the group."
        }
    };

    /// <summary>
    /// Downloadable models. Every entry here is a single file, which is what the downloader
    /// supports — see <see cref="AsrModelCatalogLimitations"/> for what that excludes.
    /// </summary>
    public static IReadOnlyList<AsrModelDescriptor> Models { get; } = new[]
    {
        new AsrModelDescriptor
        {
            Id = "whisper-tiny-en-q5_1",
            DisplayName = "Whisper tiny.en (q5_1)",
            UsableBy = new[] { AsrEngineKind.AndroidWhisperCpp, AsrEngineKind.WhisperNet, AsrEngineKind.WhisperNetGpu },
            RepoId = "ggerganov/whisper.cpp",
            FileNameSuffix = "ggml-tiny.en-q5_1.bin",
            Sha256 = "c77c5766f1cef09b6b7d47f21b546cbddd4157886b3b5d6d4f709e91e66c7c2b",
            ApproxSizeBytes = 32_166_155L,
            IsEnglishOnly = true,
            Notes = "Smallest useful English model. The first thing to try — if this is not accurate "
                  + "enough, no quantisation of a bigger model will be fast enough either."
        },

        new AsrModelDescriptor
        {
            Id = "whisper-tiny-en",
            DisplayName = "Whisper tiny.en",
            UsableBy = new[] { AsrEngineKind.AndroidWhisperCpp, AsrEngineKind.WhisperNet, AsrEngineKind.WhisperNetGpu },
            RepoId = "ggerganov/whisper.cpp",
            FileNameSuffix = "ggml-tiny.en.bin",
            Sha256 = "921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f",
            ApproxSizeBytes = 77_704_715L,
            IsEnglishOnly = true,
            Notes = "The fp16 tiny.en. Compare against the q5_1 above to see what 5-bit quantisation "
                  + "costs in accuracy — that trade is the single most useful measurement here."
        },

        new AsrModelDescriptor
        {
            Id = "whisper-tiny-multi",
            DisplayName = "Whisper tiny (multilingual)",
            UsableBy = new[] { AsrEngineKind.AndroidWhisperCpp, AsrEngineKind.WhisperNet, AsrEngineKind.WhisperNetGpu },
            RepoId = "ggerganov/whisper.cpp",
            FileNameSuffix = "ggml-tiny.bin",
            Sha256 = "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21",
            ApproxSizeBytes = 77_691_713L,
            IsEnglishOnly = false,
            Notes = "Same size as tiny.en but covers ~99 languages at somewhat worse English "
                  + "accuracy. Only worth testing if non-English input is a real requirement — and "
                  + "note the Android JNI path currently rejects any language but English."
        },

        new AsrModelDescriptor
        {
            Id = "whisper-base-en",
            DisplayName = "Whisper base.en",
            UsableBy = new[] { AsrEngineKind.AndroidWhisperCpp, AsrEngineKind.WhisperNet, AsrEngineKind.WhisperNetGpu },
            RepoId = "ggerganov/whisper.cpp",
            FileNameSuffix = "ggml-base.en.bin",
            Sha256 = "a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002",
            ApproxSizeBytes = 147_964_211L,
            IsEnglishOnly = true,
            Notes = "The accuracy step up from tiny. On a G88 expect it to be around real time on "
                  + "4 threads — acceptable for push-to-talk, too slow for streaming."
        },

        new AsrModelDescriptor
        {
            Id = "whisper-small-en-q5_1",
            DisplayName = "Whisper small.en (q5_1)",
            UsableBy = new[] { AsrEngineKind.AndroidWhisperCpp, AsrEngineKind.WhisperNet, AsrEngineKind.WhisperNetGpu },
            RepoId = "ggerganov/whisper.cpp",
            FileNameSuffix = "ggml-small.en-q5_1.bin",
            Sha256 = "bfdff4894dcb76bbf647d56263ea2a96645423f1669176f4844a1bf8e478ad30",
            ApproxSizeBytes = 190_098_681L,
            IsEnglishOnly = true,
            Notes = "Quantised small.en — roughly base.en's footprint with noticeably better "
                  + "accuracy. The best accuracy-per-megabyte candidate for this device."
        },

        new AsrModelDescriptor
        {
            Id = "whisper-small-en",
            DisplayName = "Whisper small.en",
            UsableBy = new[] { AsrEngineKind.AndroidWhisperCpp, AsrEngineKind.WhisperNet, AsrEngineKind.WhisperNetGpu },
            RepoId = "ggerganov/whisper.cpp",
            FileNameSuffix = "ggml-small.en.bin",
            Sha256 = "c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d",
            ApproxSizeBytes = 487_614_201L,
            IsEnglishOnly = true,
            Notes = "Full-precision small.en. Expect well below real time on a G88 — include it to "
                  + "find the ceiling, not as a shipping candidate."
        }
    };

    /// <summary>
    /// Direct download URL for a resolved model file.
    /// </summary>
    public static string BuildDownloadUrl(AsrModelDescriptor model, string resolvedFileName) =>
        $"https://huggingface.co/{model.RepoId}/resolve/main/{Uri.EscapeDataString(resolvedFileName)}?download=true";

    /// <summary>Repo metadata endpoint, used to resolve a filename when it is not pinned.</summary>
    public static string BuildRepoApiUrl(AsrModelDescriptor model) =>
        $"https://huggingface.co/api/models/{model.RepoId}";

    public static AsrModelDescriptor? FindModelById(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    public static AsrPathDescriptor? FindPathById(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : Paths.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Models a given engine can load.</summary>
    public static IEnumerable<AsrModelDescriptor> ModelsForEngine(AsrEngineKind engine) =>
        Models.Where(m => m.UsableBy.Contains(engine));
}

/// <summary>
/// What this catalogue deliberately does not cover, so the gap is documented rather than
/// rediscovered. Kept as a constant string so it can be shown in the UI.
/// </summary>
public static class AsrModelCatalogLimitations
{
    public const string Text =
        "Only single-file models are listed, because the downloader installs one file. "
        + "sherpa-onnx models are published as loose multi-file sets (encoder + decoder + joiner "
        + "+ tokens.txt) rather than archives, so adding them needs a per-model file list, not an "
        + "extractor. Vosk cannot be packaged for Android at all: the official NuGet package ships "
        + "no Android natives.";
}
