using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services.Transcription;

namespace ChemCalculationAndManagementApp.Services.Asr;

/// <summary>
/// One measurement of one path against one clip.
///
/// The point of the lab is comparison, so a result carries the numbers needed to compare rather
/// than just the transcript: wall time, audio duration, and the derived real-time factor. RTF is
/// the only figure that stays meaningful across models and devices — below 1.0 is faster than
/// real time, above 1.0 is not.
/// </summary>
public sealed record AsrBenchmarkResult
{
    public required string PathId { get; init; }

    public required string PathName { get; init; }

    /// <summary>Null for paths that take no model (cloud, Android SpeechRecognizer).</summary>
    public string? ModelId { get; init; }

    public string? ModelName { get; init; }

    public string Text { get; init; } = string.Empty;

    /// <summary>Populated only when the run failed. Skipped runs leave this null.</summary>
    public string? Error { get; init; }

    /// <summary>True when the path could not run at all on this target / configuration.</summary>
    public bool Skipped { get; init; }

    public string SkipReason { get; init; } = string.Empty;

    public TimeSpan Elapsed { get; init; }

    /// <summary>Duration of the input clip, used for the real-time factor.</summary>
    public double AudioSeconds { get; init; }

    /// <summary>
    /// Accuracy against a reference transcript, when one was supplied. Null means "not scored",
    /// which is different from "scored zero" — the lab can measure speed without a reference but
    /// cannot measure accuracy.
    /// </summary>
    public WordErrorRateResult? ErrorRate { get; init; }

    public bool IsScored => ErrorRate is not null;

    public string AccuracyDisplay => ErrorRate?.Display ?? "not scored";

    public bool Succeeded => !Skipped && Error is null;

    /// <summary>
    /// Wall time divided by audio duration. Below 1.0 means the engine keeps up with speech.
    /// </summary>
    public double RealTimeFactor =>
        AudioSeconds > 0 && Elapsed > TimeSpan.Zero ? Elapsed.TotalSeconds / AudioSeconds : 0;

    public string SpeedDisplay => Skipped || Elapsed == TimeSpan.Zero
        ? "—"
        : $"{Elapsed.TotalSeconds:0.00}s · {RealTimeFactor:0.00}× real time";

    public string StatusDisplay => Skipped
        ? $"skipped: {SkipReason}"
        : Error is not null
            ? $"failed: {Error}"
            : "ok";

    /// <summary>One line per result for a copyable report.</summary>
    public string ToReportLine()
    {
        var model = ModelName is null ? "no model" : ModelName;
        var outcome = Succeeded
            ? $"{SpeedDisplay,-26} {AccuracyDisplay,-34} \"{Truncate(Text, 60)}\""
            : StatusDisplay;
        return $"{PathName,-32} | {model,-26} | {outcome}";
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + "…";
}

/// <summary>Input for a single benchmark run.</summary>
public sealed record AsrBenchmarkRequest
{
    /// <summary>The clip, already 16 kHz mono PCM16 WAV — every engine here requires that.</summary>
    public required byte[] WavBytes { get; init; }

    public required string Language { get; init; }

    /// <summary>The catalogue model under test, if the path takes one.</summary>
    public AsrModelDescriptor? Model { get; init; }

    /// <summary>
    /// Where the model file actually is. Drivers that read a path from settings still need this
    /// so the lab can test a model that is not the currently-selected one.
    /// </summary>
    public string? ModelPath { get; init; }

    /// <summary>Duration of <see cref="WavBytes"/>, used for the real-time factor.</summary>
    public double AudioSeconds { get; init; }

    /// <summary>
    /// What the clip actually says. Optional: without it the lab still reports speed, but accuracy
    /// cannot be scored — and accuracy is usually the question that decides whether a model ships.
    /// </summary>
    public string? ReferenceText { get; init; }
}

/// <summary>
/// A runnable ASR path. One implementation per engine.
///
/// Drivers are deliberately thin: all of the engines that already exist in this app sit behind
/// <see cref="ITranscriptionService"/>, so one adapter covers four of them and adding a new engine
/// means adding one driver rather than touching the harness.
/// </summary>
public interface IAsrPathDriver
{
    /// <summary>Must match <see cref="AsrPathDescriptor.Id"/>.</summary>
    string PathId { get; }

    /// <summary>
    /// Whether the driver can run at all here — right platform, dependency present, settings
    /// satisfied. Returning false is not a failure; the harness records it as skipped.
    /// </summary>
    bool IsAvailable(out string? reason);

    Task<AsrBenchmarkResult> RunAsync(AsrBenchmarkRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Adapts any <see cref="ITranscriptionService"/> into a benchmarkable path.
///
/// This is what makes the lab cheap: whisper.cpp (JNI), Whisper.net CPU, the DirectCompute backend
/// and the cloud fallback are all already ITranscriptionService implementations, so they need no
/// new code to be measured — only a different instance.
/// </summary>
public sealed class TranscriptionServiceDriver : IAsrPathDriver
{
    private readonly ITranscriptionService _service;
    private readonly AsrPathDescriptor _path;
    private readonly AsrHostPlatform _host;

    public TranscriptionServiceDriver(
        AsrPathDescriptor path,
        ITranscriptionService service,
        AsrHostPlatform? host = null)
    {
        _path = path;
        _service = service;
        _host = host ?? AsrHost.Current;
    }

    public string PathId => _path.Id;

    /// <summary>
    /// Skips a path that cannot exist on the current host.
    ///
    /// Without this, a sweep on Android would run the Windows-only backends and report them as
    /// failures — technically true, but it buries the real result. A path that is structurally
    /// unavailable is "skipped", which is a different claim from "ran and produced garbage".
    /// </summary>
    public bool IsAvailable(out string? reason)
    {
        reason = AsrHost.ExplainUnavailable(_path, _host);
        return reason is null;
    }

    public async Task<AsrBenchmarkResult> RunAsync(
        AsrBenchmarkRequest request,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var text = await _service.TranscribeAsync(
                request.WavBytes, request.Language, cancellationToken);
            stopwatch.Stop();

            return new AsrBenchmarkResult
            {
                PathId = _path.Id,
                PathName = _path.DisplayName,
                ModelId = request.Model?.Id,
                ModelName = request.Model?.DisplayName,
                Text = text ?? string.Empty,
                Elapsed = stopwatch.Elapsed,
                AudioSeconds = request.AudioSeconds
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            stopwatch.Stop();

            // A driver failure is a result, not an exception: "this path does not work here" is
            // exactly what the lab is meant to discover.
            return new AsrBenchmarkResult
            {
                PathId = _path.Id,
                PathName = _path.DisplayName,
                ModelId = request.Model?.Id,
                ModelName = request.Model?.DisplayName,
                Error = ex.Message,
                Elapsed = stopwatch.Elapsed,
                AudioSeconds = request.AudioSeconds
            };
        }
    }
}

/// <summary>Progress for a sweep, so the UI can show which path is running.</summary>
public sealed record AsrSweepProgress(int Completed, int Total, string CurrentPathName);

/// <summary>
/// Runs one or all paths against one clip.
///
/// Runs are strictly sequential. That is not an oversight: the target device has 6 GB and the
/// engines are memory-bandwidth-bound, so overlapping two of them would both slow each other down
/// and produce numbers that do not reflect real use.
/// </summary>
public sealed class AsrBenchmarkService
{
    private readonly IReadOnlyList<IAsrPathDriver> _drivers;

    public AsrBenchmarkService(IEnumerable<IAsrPathDriver> drivers)
    {
        _drivers = drivers.ToList();
    }

    public IReadOnlyList<IAsrPathDriver> Drivers => _drivers;

    /// <summary>Drivers whose path descriptor is not marked as unimplemented.</summary>
    public IEnumerable<IAsrPathDriver> RunnableDrivers => _drivers.Where(d =>
        AsrPathCatalog.FindPathById(d.PathId)?.Status != AsrPathStatus.NotImplemented);

    public async Task<AsrBenchmarkResult> RunAsync(
        string pathId,
        AsrBenchmarkRequest request,
        CancellationToken cancellationToken = default)
    {
        var driver = _drivers.FirstOrDefault(d =>
            string.Equals(d.PathId, pathId, StringComparison.OrdinalIgnoreCase));

        var path = AsrPathCatalog.FindPathById(pathId);

        if (driver is null)
        {
            return new AsrBenchmarkResult
            {
                PathId = pathId,
                PathName = path?.DisplayName ?? pathId,
                Skipped = true,
                SkipReason = "no driver registered for this path yet",
                AudioSeconds = request.AudioSeconds
            };
        }

        if (!driver.IsAvailable(out var reason))
        {
            return new AsrBenchmarkResult
            {
                PathId = pathId,
                PathName = path?.DisplayName ?? pathId,
                Skipped = true,
                SkipReason = reason ?? "unavailable on this target",
                AudioSeconds = request.AudioSeconds
            };
        }

        return Score(await driver.RunAsync(request, cancellationToken), request.ReferenceText);
    }

    /// <summary>
    /// Attaches a WER score when a reference transcript was supplied.
    ///
    /// Done here rather than inside each driver so that scoring stays a property of the harness:
    /// a driver's job is to run an engine, and every engine should be scored by the same code.
    /// Skipped and failed runs are left unscored — scoring an error message against a reference
    /// would produce a number with no meaning.
    /// </summary>
    private static AsrBenchmarkResult Score(AsrBenchmarkResult result, string? reference)
    {
        if (result.Skipped || result.Error is not null || string.IsNullOrWhiteSpace(reference))
        {
            return result;
        }

        return result with { ErrorRate = WordErrorRate.Compute(reference, result.Text) };
    }

    /// <summary>
    /// Runs every runnable path. Never throws for an individual failure — a path that blows up is
    /// reported as a failed row so the sweep still produces a comparable table.
    /// </summary>
    public async Task<IReadOnlyList<AsrBenchmarkResult>> RunAllAsync(
        AsrBenchmarkRequest request,
        IProgress<AsrSweepProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var targets = RunnableDrivers.ToList();
        var results = new List<AsrBenchmarkResult>(targets.Count);

        for (var i = 0; i < targets.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var driver = targets[i];
            var path = AsrPathCatalog.FindPathById(driver.PathId);

            progress?.Report(new AsrSweepProgress(i, targets.Count, path?.DisplayName ?? driver.PathId));

            results.Add(await RunAsync(driver.PathId, request, cancellationToken));
        }

        progress?.Report(new AsrSweepProgress(targets.Count, targets.Count, "done"));
        return results;
    }

    /// <summary>
    /// Paths listed in the catalogue that have no driver, so the UI can show what is still to
    /// come rather than silently omitting it.
    /// </summary>
    public IEnumerable<AsrPathDescriptor> PathsWithoutDrivers()
    {
        var implemented = _drivers.Select(d => d.PathId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return AsrPathCatalog.Paths.Where(p => !implemented.Contains(p.Id));
    }
}
