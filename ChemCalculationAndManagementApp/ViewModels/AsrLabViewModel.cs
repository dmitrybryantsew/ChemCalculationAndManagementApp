using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Asr;
using ChemCalculationAndManagementApp.Services.Audio;
using ChemCalculationAndManagementApp.Services.Llm.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ChemCalculationAndManagementApp.ViewModels;

/// <summary>
/// The ASR lab: capture one clip, then run it through every available recognition path and compare
/// the transcripts, the wall times and the real-time factors.
///
/// The reason this page exists: the app already ships four working transcription backends, but
/// nothing ever exercised them side by side, so "which one is actually good enough on this phone"
/// could not be answered without guesswork. Measuring one fixed clip across all paths turns that
/// into a table.
///
/// Two deliberate limitations, both visible in the UI rather than hidden:
///  - A path with no driver is listed and marked, not omitted, so the gap is visible.
///  - Running a model points the app's local-Whisper setting at that model, because the engines
///    read the path from settings. The lab says so rather than silently mutating state.
/// </summary>
public partial class AsrLabViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly IModelDownloadService _downloadService;
    private readonly AsrBenchmarkService _benchmark;
    private readonly IAudioRecorderService _recorder;
    private readonly IClipboardService _clipboard;

    private byte[]? _clip;
    private double _clipSeconds;
    private CancellationTokenSource? _runCts;

    public AsrLabViewModel(
        ISettingsService settingsService,
        IModelDownloadService downloadService,
        AsrBenchmarkService benchmark,
        IAudioRecorderService recorder,
        IClipboardService clipboard)
    {
        _settingsService = settingsService;
        _downloadService = downloadService;
        _benchmark = benchmark;
        _recorder = recorder;
        _clipboard = clipboard;

        foreach (var model in AsrPathCatalog.Models)
        {
            Models.Add(new AsrModelRowViewModel(model, downloadService, SelectModel, ReportStatus));
        }

        var implemented = benchmark.Drivers.Select(d => d.PathId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in AsrPathCatalog.Paths)
        {
            Paths.Add(new AsrPathRowViewModel(path, implemented.Contains(path.Id), RunPathAsync));
        }

        language = string.IsNullOrWhiteSpace(settingsService.TranscriptionLanguage)
            ? "en"
            : settingsService.TranscriptionLanguage;

        StatusText = "Record or pick a 16 kHz mono WAV clip, then run one path or all of them.";
    }

    public ObservableCollection<AsrModelRowViewModel> Models { get; } = new();

    /// <summary>
    /// How a model row reports into the page-level status line.
    ///
    /// Without this a download's progress and its failure were confined to a small label inside
    /// one row, which on a long list is off-screen — so a click could genuinely produce no visible
    /// change anywhere the user was looking.
    /// </summary>
    private void ReportStatus(string message) => StatusText = message;

    public ObservableCollection<AsrPathRowViewModel> Paths { get; } = new();

    /// <summary>Newest first, so a sweep reads top-down in the order it finished.</summary>
    public ObservableCollection<AsrBenchmarkResult> Results { get; } = new();

    /// <summary>Explains what the lab cannot cover yet, straight from the catalogue.</summary>
    public string LimitationsText => AsrModelCatalogLimitations.Text;

    [ObservableProperty]
    private string language;

    /// <summary>
    /// What the clip actually says. Optional, but without it the lab can only report speed —
    /// and accuracy is the measurement that usually decides whether a model is good enough.
    /// </summary>
    [ObservableProperty]
    private string referenceText = string.Empty;

    [ObservableProperty]
    private string statusText = string.Empty;

    [ObservableProperty]
    private string clipInfo = "No clip loaded.";

    [ObservableProperty]
    private string reportText = string.Empty;

    [ObservableProperty]
    private string selectedModelText = "No model selected.";

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordButtonText))]
    private bool isRecording;

    public string RecordButtonText => IsRecording ? "Stop recording" : "Record clip";

    public bool HasClip => _clip is not null;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            foreach (var row in Models)
            {
                await row.RefreshAsync();
            }

            var free = await _downloadService.GetFreeSpaceBytesAsync();
            StatusText = free < 0
                ? "Free space unknown on this platform."
                : $"Free space: {ModelDownloadProgress.FormatBytes(free)}";
        }
        catch (Exception ex)
        {
            // AsyncRelayCommand keeps an unobserved exception on ExecutionTask and drops it. An
            // unguarded failure here would leave the page showing "Checking…" forever with no
            // explanation — the same "the button did nothing" symptom in a different place.
            StatusText = $"Could not refresh model state: {ex.Message}";
            Debug.WriteLine($"[AsrLab] Refresh failed: {ex}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Records, or stops and adopts the recording. One button, because the lab only ever wants a
    /// short clip and a two-button flow just adds a way to get it wrong.
    /// </summary>
    [RelayCommand]
    private async Task ToggleRecordAsync()
    {
        if (IsRecording)
        {
            try
            {
                _clip = await _recorder.StopRecordingAsync();
                _clipSeconds = AsrModelDownloads.GetWavDurationSeconds(_clip);
                ClipInfo = DescribeClip();
                StatusText = "Clip captured.";
            }
            catch (Exception ex)
            {
                StatusText = $"Recording failed: {ex.Message}";
            }
            finally
            {
                IsRecording = false;
                OnPropertyChanged(nameof(HasClip));
            }

            return;
        }

        try
        {
            if (!await _recorder.RequestPermissionAsync())
            {
                StatusText = "Microphone permission denied.";
                return;
            }

            if (!await _recorder.StartRecordingAsync())
            {
                StatusText = "Could not start recording.";
                return;
            }

            IsRecording = true;
            StatusText = "Recording… speak, then press stop.";
        }
        catch (Exception ex)
        {
            IsRecording = false;
            StatusText = $"Recording failed: {ex.Message}";
        }
    }

    /// <summary>
    /// Loads a WAV from disk instead of recording. Useful because a fixed clip makes results
    /// comparable across runs, which a re-recording does not.
    /// </summary>
    [RelayCommand]
    private async Task PickClipAsync()
    {
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Pick a 16 kHz mono WAV"
            });

            if (file is null)
            {
                return;
            }

            await using var stream = await file.OpenReadAsync();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);

            _clip = buffer.ToArray();
            _clipSeconds = AsrModelDownloads.GetWavDurationSeconds(_clip);
            ClipInfo = DescribeClip();
            StatusText = _clipSeconds <= 0
                ? "Loaded, but the WAV header was not understood — the real-time factor will be unavailable."
                : "Clip loaded.";
            OnPropertyChanged(nameof(HasClip));
        }
        catch (Exception ex)
        {
            StatusText = $"Could not load clip: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task RunAllAsync()
    {
        if (_clip is null)
        {
            StatusText = "Record or pick a clip first.";
            return;
        }

        var runnable = _benchmark.RunnableDrivers.ToList();
        if (runnable.Count == 0)
        {
            StatusText = "No path has a driver on this target.";
            return;
        }

        IsBusy = true;
        _runCts = new CancellationTokenSource();

        try
        {
            var request = BuildRequest();

            var progress = new Progress<AsrSweepProgress>(p =>
                StatusText = $"Running {p.CurrentPathName} ({p.Completed + 1}/{p.Total})…");

            var results = await _benchmark.RunAllAsync(request, progress, _runCts.Token);

            foreach (var result in results)
            {
                Results.Insert(0, result);
            }

            RebuildReport();
            StatusText = $"Sweep finished — {results.Count(r => r.Succeeded)} ok, "
                       + $"{results.Count(r => !r.Succeeded && !r.Skipped)} failed, "
                       + $"{results.Count(r => r.Skipped)} skipped.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Sweep cancelled.";
        }
        catch (Exception ex)
        {
            // A per-path failure is already a result row, so reaching here means something outside
            // the harness broke. Say so rather than letting the framework swallow it.
            StatusText = $"Sweep failed: {ex.Message}";
            Debug.WriteLine($"[AsrLab] Sweep failed: {ex}");
        }
        finally
        {
            IsBusy = false;
            _runCts?.Dispose();
            _runCts = null;
        }
    }

    [RelayCommand]
    private void CancelRun() => _runCts?.Cancel();

    [RelayCommand]
    private void ClearResults()
    {
        Results.Clear();
        ReportText = string.Empty;
        StatusText = "Results cleared.";
    }

    [RelayCommand]
    private async Task CopyReportAsync()
    {
        if (ReportText.Length == 0)
        {
            StatusText = "Nothing to copy yet.";
            return;
        }

        try
        {
            await _clipboard.SetTextAsync(ReportText);
            StatusText = "Report copied to the clipboard.";
        }
        catch (Exception ex)
        {
            StatusText = $"Could not copy the report: {ex.Message}";
            Debug.WriteLine($"[AsrLab] Clipboard write failed: {ex}");
        }
    }

    private async Task RunPathAsync(string pathId)
    {
        if (_clip is null)
        {
            StatusText = "Record or pick a clip first.";
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _benchmark.RunAsync(pathId, BuildRequest(), CancellationToken.None);
            Results.Insert(0, result);
            RebuildReport();

            StatusText = result.Skipped
                ? $"{result.PathName}: {result.SkipReason}"
                : result.Error is not null
                    ? $"{result.PathName}: {result.Error}"
                    : $"{result.PathName}: {result.SpeedDisplay}";
        }
        catch (Exception ex)
        {
            StatusText = $"{pathId}: run failed — {ex.Message}";
            Debug.WriteLine($"[AsrLab] Run of {pathId} failed: {ex}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private AsrBenchmarkRequest BuildRequest()
    {
        var model = SelectedModel?.Descriptor;

        string? modelPath = null;
        if (model is not null)
        {
            modelPath = _downloadService.GetInstalledPath(model.ToDownloadDescriptor());

            // The engines read the model path from settings, so testing a model means pointing the
            // app at it. Said out loud in the UI rather than done silently.
            _settingsService.LocalWhisperModelPath = modelPath;
            _settingsService.TranscriptionLanguage = Language;
        }

        return new AsrBenchmarkRequest
        {
            WavBytes = _clip!,
            Language = Language,
            Model = model,
            ModelPath = modelPath,
            AudioSeconds = _clipSeconds,
            ReferenceText = ReferenceText
        };
    }

    private void SelectModel(AsrModelRowViewModel? row)
    {
        foreach (var candidate in Models)
        {
            candidate.IsSelected = ReferenceEquals(candidate, row);
        }

        SelectedModel = row;
        SelectedModelText = row is null
            ? "No model selected."
            : $"Model under test: {row.Descriptor.DisplayName} ({row.Descriptor.SizeDisplay}). "
              + "Running a path will point the app's local Whisper setting at it.";
    }

    private AsrModelRowViewModel? _selectedModel;

    public AsrModelRowViewModel? SelectedModel
    {
        get => _selectedModel;
        private set => SetProperty(ref _selectedModel, value);
    }

    private string DescribeClip()
    {
        var bytes = _clip?.Length ?? 0;
        var size = ModelDownloadProgress.FormatBytes(bytes);
        return _clipSeconds > 0
            ? $"Clip: {_clipSeconds:0.0}s, {size}"
            : $"Clip: {size} (duration unknown)";
    }

    /// <summary>
    /// A plain-text table, because the useful next step after a sweep is usually pasting the
    /// numbers into a note or an issue.
    /// </summary>
    private void RebuildReport()
    {
        if (Results.Count == 0)
        {
            ReportText = string.Empty;
            return;
        }

        var builder = new StringBuilder();
        builder.AppendLine($"ASR lab — clip {_clipSeconds:0.0}s, language '{Language}'");
        builder.AppendLine(string.IsNullOrWhiteSpace(ReferenceText)
            ? "No reference transcript supplied — speed only, accuracy not scored."
            : $"Reference: \"{ReferenceText}\"");
        builder.AppendLine(new string('-', 78));

        foreach (var result in Results.Reverse())
        {
            builder.AppendLine(result.ToReportLine());
        }

        ReportText = builder.ToString();
    }
}

/// <summary>
/// One selectable model: catalogue entry, on-disk state, and its own download/delete commands.
///
/// Mirrors the LLM model manager's row deliberately — same interaction, same progress reporting —
/// so the two pages do not feel like different applications.
/// </summary>
public partial class AsrModelRowViewModel : ObservableObject
{
    private readonly IModelDownloadService _downloadService;
    private readonly Action<AsrModelRowViewModel?> _onSelected;
    private readonly Action<string>? _onStatus;
    private CancellationTokenSource? _downloadCts;

    public AsrModelRowViewModel(
        AsrModelDescriptor descriptor,
        IModelDownloadService downloadService,
        Action<AsrModelRowViewModel?> onSelected,
        Action<string>? onStatus = null)
    {
        Descriptor = descriptor;
        _downloadService = downloadService;
        _onSelected = onSelected;
        _onStatus = onStatus;
    }

    public AsrModelDescriptor Descriptor { get; }

    public string Title => Descriptor.DisplayName;

    /// <summary>Megabytes, which is how ASR model sizes are conventionally quoted.</summary>
    public string SizeText => Descriptor.SizeDisplay;

    public string LanguageText => Descriptor.IsEnglishOnly ? "English only" : "Multilingual";

    public string Notes => Descriptor.Notes;

    /// <summary>
    /// Engines that can load this file, so a model that no wired-up path can use says so before
    /// the user spends bandwidth on it.
    /// </summary>
    public string UsableByText
    {
        get
        {
            var names = Descriptor.UsableBy
                .Select(e => AsrPathCatalog.Paths.FirstOrDefault(p => p.Engine == e))
                .Where(p => p is not null)
                .Select(p => p!.DisplayName)
                .ToList();

            return names.Count == 0
                ? "No path can load this file."
                : $"Loadable by: {string.Join(", ", names)}";
        }
    }

    [ObservableProperty]
    private string stateText = "Checking…";

    [ObservableProperty]
    private string progressText = string.Empty;

    [ObservableProperty]
    private double progressFraction;

    /// <summary>
    /// The result of the last download attempt — "installed", or the reason it failed.
    ///
    /// This is deliberately separate from <see cref="ProgressText"/>. Progress is transient and is
    /// cleared as soon as the attempt ends, so an outcome written there was erased by the refresh
    /// that follows every attempt, and a failing download became indistinguishable from a click
    /// that did nothing. An outcome has to outlive the refresh to be worth writing down.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutcome))]
    private string outcomeText = string.Empty;

    /// <summary>Drives the colour of <see cref="OutcomeText"/>, so a failure does not read as success.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutcomeTextColor))]
    private bool outcomeIsError;

    public bool HasOutcome => OutcomeText.Length > 0;

    /// <summary>Plain colour string rather than a converter — the row template stays declarative.</summary>
    public string OutcomeTextColor => OutcomeIsError ? "#AA3333" : "#2E7D32";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    private bool isDownloading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    private bool isInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    private bool isSelected;

    public bool CanDownload => !IsDownloading && !IsInstalled;

    public bool CanSelect => IsInstalled && !IsSelected;

    public async Task RefreshAsync()
    {
        var state = await _downloadService.GetStateAsync(Descriptor.ToDownloadDescriptor());

        IsInstalled = state.IsUsable;

        StateText = state.State switch
        {
            ModelInstallState.Installed => $"Installed · {state.InstalledSizeDisplay}",
            ModelInstallState.PartiallyDownloaded =>
                $"Partly downloaded · {ModelDownloadProgress.FormatBytes(state.PartialBytes)} kept, resumable",
            _ => $"Not installed · needs {ModelDownloadProgress.FormatBytes(Descriptor.RequiredFreeBytes)} free"
        };

        if (!IsDownloading)
        {
            ProgressText = string.Empty;
            ProgressFraction = 0;
        }
    }

    [RelayCommand]
    private async Task DownloadAsync()
    {
        if (IsDownloading)
        {
            return;
        }

        IsDownloading = true;
        OutcomeText = string.Empty;
        OutcomeIsError = false;

        // Say something before the first await. A download that fails during its pre-flight checks
        // — no connection, metered link, not enough space — otherwise produces no visible change
        // at all between the click and the failure.
        ProgressFraction = 0;
        ProgressText = "starting…";
        _onStatus?.Invoke($"{Descriptor.DisplayName}: starting download…");

        _downloadCts = new CancellationTokenSource();

        var progress = new Progress<ModelDownloadProgress>(p =>
        {
            ProgressFraction = p.Fraction ?? 0;
            ProgressText = p.Display;
            _onStatus?.Invoke($"{Descriptor.DisplayName}: {p.Display}");
        });

        try
        {
            var installedPath = await _downloadService.DownloadAsync(
                Descriptor.ToDownloadDescriptor(), progress, _downloadCts.Token);

            OutcomeText = $"Installed to {installedPath}";
            _onStatus?.Invoke($"{Descriptor.DisplayName}: installed ({Descriptor.SizeDisplay}).");
        }
        catch (OperationCanceledException)
        {
            OutcomeText = "Cancelled — the partial file was kept and will resume.";
            _onStatus?.Invoke($"{Descriptor.DisplayName}: download cancelled.");
        }
        catch (Exception ex)
        {
            OutcomeIsError = true;
            OutcomeText = $"Failed: {ex.Message}";
            _onStatus?.Invoke($"{Descriptor.DisplayName}: download failed — {ex.Message}");
            Debug.WriteLine($"[AsrLab] Download of {Descriptor.Id} failed: {ex}");
        }
        finally
        {
            IsDownloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;

            // RefreshAsync clears ProgressText, never OutcomeText — that ordering is the whole
            // point of keeping them apart.
            await RefreshAsync();
        }
    }

    [RelayCommand]
    private void CancelDownload() => _downloadCts?.Cancel();

    [RelayCommand]
    private async Task DeleteAsync()
    {
        try
        {
            await _downloadService.DeleteAsync(Descriptor.ToDownloadDescriptor());

            OutcomeIsError = false;
            OutcomeText = $"Deleted {Descriptor.SizeDisplay} from disk.";
            _onStatus?.Invoke($"{Descriptor.DisplayName}: deleted.");
        }
        catch (Exception ex)
        {
            OutcomeIsError = true;
            OutcomeText = $"Delete failed: {ex.Message}";
            _onStatus?.Invoke($"{Descriptor.DisplayName}: delete failed — {ex.Message}");
        }

        if (IsSelected)
        {
            // Clear the selection rather than re-selecting this row. The file is gone, so leaving
            // it selected would point every later run at a path that no longer exists — and the
            // run would fail with "model not found" instead of saying no model is chosen.
            IsSelected = false;
            _onSelected(null);
        }

        await RefreshAsync();
    }

    [RelayCommand]
    private void Select() => _onSelected(this);
}

/// <summary>
/// One path in the list. <see cref="HasDriver"/> is false for engines that are catalogued but not
/// yet wired, which is the honest state for sherpa-onnx and Vosk today.
/// </summary>
public partial class AsrPathRowViewModel : ObservableObject
{
    private readonly Func<string, Task> _run;

    public AsrPathRowViewModel(AsrPathDescriptor descriptor, bool hasDriver, Func<string, Task> run)
    {
        Descriptor = descriptor;
        HasDriver = hasDriver;
        _run = run;
    }

    public AsrPathDescriptor Descriptor { get; }

    public bool HasDriver { get; }

    public string Title => Descriptor.DisplayName;

    public string PlatformText => Descriptor.PlatformText;

    public string StatusText => Descriptor.StatusText;

    public string StreamingText => Descriptor.SupportsStreaming ? "streaming" : "batch";

    public string ModelFormat => Descriptor.ModelFormat;

    public string Notes => Descriptor.Notes;

    public string OutstandingWork => Descriptor.OutstandingWork;

    public bool HasOutstandingWork => Descriptor.OutstandingWork.Length > 0;

    /// <summary>
    /// Only runnable when a driver is registered. The catalogue also marks engines that are
    /// cross-platform in principle but not wired at all.
    /// </summary>
    public bool CanRun => HasDriver;

    [RelayCommand]
    private Task RunAsync() => _run(Descriptor.Id);
}
