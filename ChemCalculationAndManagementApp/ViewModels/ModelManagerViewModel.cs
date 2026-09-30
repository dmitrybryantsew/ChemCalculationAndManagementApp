using System.Collections.ObjectModel;
using System.Diagnostics;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Llm;
using ChemCalculationAndManagementApp.Services.Llm.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ChemCalculationAndManagementApp.ViewModels;

/// <summary>
/// Drives the on-device model manager: pick a backend, download or remove a GGUF, watch progress.
///
/// The page exists because the download service alone is unreachable. Everything it needs was
/// already built — this is the surface that lets a user actually get a model onto the device.
/// </summary>
public partial class ModelManagerViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly IModelDownloadService _downloadService;

    public ModelManagerViewModel(ISettingsService settingsService, IModelDownloadService downloadService)
    {
        _settingsService = settingsService;
        _downloadService = downloadService;

        foreach (var descriptor in LocalModelCatalog.All)
        {
            Models.Add(new ModelRowViewModel(descriptor, downloadService, settingsService, RefreshSummary));
        }

        llmProvider = string.IsNullOrWhiteSpace(settingsService.LlmProvider)
            ? LlmRouterService.ProviderCloud
            : settingsService.LlmProvider;

        agentLlmProvider = string.IsNullOrWhiteSpace(settingsService.AgentLlmProvider)
            ? LlmRouterService.ProviderSameAsChat
            : settingsService.AgentLlmProvider;

        downloadOverWifiOnly = settingsService.LocalLlmDownloadOverWifiOnly;
        fallbackToCloud = settingsService.LocalLlmFallbackToCloud;
        huggingFaceToken = string.Empty;
    }

    public ObservableCollection<ModelRowViewModel> Models { get; }

    /// <summary>Which backend the chat lane uses. Mirrors <see cref="LlmRouterService"/>'s constants.</summary>
    public IReadOnlyList<string> Providers { get; } = new[]
    {
        LlmRouterService.ProviderCloud,
        LlmRouterService.ProviderLocal,
        LlmRouterService.ProviderLocalWithFallback
    };

    /// <summary>
    /// Which backend the agent lane uses. The same options as <see cref="Providers"/> plus the
    /// default, which defers to whatever chat is set to.
    /// </summary>
    public IReadOnlyList<string> AgentProviders { get; } = new[]
    {
        LlmRouterService.ProviderSameAsChat,
        LlmRouterService.ProviderCloud,
        LlmRouterService.ProviderLocal,
        LlmRouterService.ProviderLocalWithFallback
    };

    [ObservableProperty]
    private string llmProvider;

    [ObservableProperty]
    private string agentLlmProvider;

    [ObservableProperty]
    private bool downloadOverWifiOnly;

    [ObservableProperty]
    private bool fallbackToCloud;

    [ObservableProperty]
    private string huggingFaceToken;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string statusText = "Download a model to enable on-device chat.";

    /// <summary>Free space on the volume that holds app data, or a note that it is unknown.</summary>
    [ObservableProperty]
    private string freeSpaceText = string.Empty;

    /// <summary>
    /// True on targets where no inference engine is compiled in. The page says so plainly rather
    /// than letting the user download 1.6 GB that cannot be loaded.
    /// </summary>
    [ObservableProperty]
    private bool isBackendUnavailable;

    [ObservableProperty]
    private string backendUnavailableText = string.Empty;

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

            await RefreshSummaryAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        _settingsService.LlmProvider = LlmProvider;
        _settingsService.AgentLlmProvider = AgentLlmProvider;
        _settingsService.LocalLlmDownloadOverWifiOnly = DownloadOverWifiOnly;
        _settingsService.LocalLlmFallbackToCloud = FallbackToCloud;

        if (!string.IsNullOrWhiteSpace(HuggingFaceToken))
        {
            await _settingsService.SetHuggingFaceTokenAsync(HuggingFaceToken.Trim());
            HuggingFaceToken = string.Empty;
        }

        StatusText = "Settings saved.";
    }

    [RelayCommand]
    private async Task ClearTokenAsync()
    {
        await _settingsService.SetHuggingFaceTokenAsync(string.Empty);
        HuggingFaceToken = string.Empty;
        StatusText = "Hugging Face token cleared.";
    }

    private async Task RefreshSummaryAsync()
    {
        var free = await _downloadService.GetFreeSpaceBytesAsync();
        FreeSpaceText = free < 0
            ? "Free space: unknown on this platform."
            : $"Free space: {ModelDownloadProgress.FormatBytes(free)}";

        var selected = LocalModelCatalog.FindById(_settingsService.LocalLlmModelId);
        var token = await _settingsService.GetHuggingFaceTokenAsync();

        // A token is only needed for gated repos, so its absence is not an error — but knowing
        // whether one is stored saves a failed 1.6 GB download.
        var tokenNote = string.IsNullOrWhiteSpace(token) ? "no Hugging Face token stored" : "token stored";

        StatusText = selected is null
            ? $"No local model selected ({tokenNote})."
            : $"Selected: {selected.DisplayName} ({selected.ApproxSizeDisplay}, {tokenNote}).";
    }

    /// <summary>
    /// Called by a row after a download, delete or selection so the header and every other row
    /// stay truthful — in particular so the previously selected row loses its highlight.
    /// </summary>
    private void RefreshSummary() => _ = RefreshAsync();

    /// <summary>
    /// Probes whether the local backend is usable at all, so the page can warn before a download.
    /// </summary>
    public void ReportBackendAvailability(string? unavailabilityReason)
    {
        IsBackendUnavailable = unavailabilityReason is not null;
        BackendUnavailableText = unavailabilityReason is null
            ? string.Empty
            : $"On-device inference is unavailable here: {unavailabilityReason} "
              + "Models can still be downloaded, but they cannot be loaded on this target.";
    }
}

/// <summary>
/// One row in the model list: a catalogue entry plus its on-disk state and its own commands.
/// </summary>
public partial class ModelRowViewModel : ObservableObject
{
    private readonly IModelDownloadService _downloadService;
    private readonly ISettingsService _settingsService;
    private readonly Action _onChanged;

    private CancellationTokenSource? _downloadCts;

    public ModelRowViewModel(
        LocalModelDescriptor descriptor,
        IModelDownloadService downloadService,
        ISettingsService settingsService,
        Action onChanged)
    {
        Descriptor = descriptor;
        _downloadService = downloadService;
        _settingsService = settingsService;
        _onChanged = onChanged;
    }

    public LocalModelDescriptor Descriptor { get; }

    public string Title => Descriptor.DisplayName;

    public string SizeText => Descriptor.ApproxSizeDisplay;

    /// <summary>
    /// The tier, and for chat-only models a warning.
    ///
    /// Worth surfacing in the UI: quantization costs tool calling far more than it costs chat, so
    /// the smallest models are the wrong choice for the agent even though they look like the best
    /// value. See doc/local-llm-android-options.md §5.1.
    /// </summary>
    public string TierText => Descriptor.Tier switch
    {
        LocalModelTier.Fastest => "Fastest · chat only",
        LocalModelTier.Chat => "Chat",
        LocalModelTier.ToolCalling => "Tool calling",
        _ => Descriptor.Tier.ToString()
    };

    public string Notes => Descriptor.Notes;

    public string SizeWarning => Descriptor.Tier == LocalModelTier.ToolCalling
        ? string.Empty
        : "Not recommended for voice commands — quantization damages tool calling most.";

    public bool HasSizeWarning => SizeWarning.Length > 0;

    [ObservableProperty]
    private string stateText = "Checking…";

    [ObservableProperty]
    private string progressText = string.Empty;

    [ObservableProperty]
    private double progressFraction;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    private bool isDownloading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    private bool isInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelect))]
    private bool isSelected;

    /// <summary>
    /// Exposed as a property rather than done with a value converter in XAML: it keeps the
    /// button-visibility rules in one testable place instead of spread across bindings.
    /// </summary>
    public bool CanDownload => !IsDownloading && !IsInstalled;

    public bool CanSelect => IsInstalled && !IsSelected;

    public async Task RefreshAsync()
    {
        var state = await _downloadService.GetStateAsync(Descriptor);

        IsInstalled = state.IsUsable;
        IsSelected = string.Equals(
            _settingsService.LocalLlmModelId, Descriptor.Id, StringComparison.OrdinalIgnoreCase);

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
        ProgressFraction = 0;
        ProgressText = "starting…";

        _downloadCts = new CancellationTokenSource();

        var progress = new Progress<ModelDownloadProgress>(p =>
        {
            ProgressFraction = p.Fraction ?? 0;
            ProgressText = p.Display;
        });

        try
        {
            await _downloadService.DownloadAsync(Descriptor, progress, _downloadCts.Token);
            ProgressText = "installed";
        }
        catch (OperationCanceledException)
        {
            // A cancelled download keeps its .part file, so this is a pause, not a loss.
            ProgressText = "cancelled — the partial file was kept and will resume";
        }
        catch (Exception ex)
        {
            ProgressText = ex.Message;
            Debug.WriteLine($"[ModelManager] Download of {Descriptor.Id} failed: {ex}");
        }
        finally
        {
            IsDownloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;

            await RefreshAsync();
            _onChanged();
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        _downloadCts?.Cancel();
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        await _downloadService.DeleteAsync(Descriptor);

        if (string.Equals(_settingsService.LocalLlmModelId, Descriptor.Id, StringComparison.OrdinalIgnoreCase))
        {
            // Leaving the id pointing at a file that no longer exists would make every local
            // request fail with "not downloaded" instead of falling back cleanly.
            _settingsService.LocalLlmModelId = string.Empty;
        }

        await RefreshAsync();
        _onChanged();
    }

    [RelayCommand]
    private void Select()
    {
        _settingsService.LocalLlmModelId = Descriptor.Id;
        _onChanged();
        _ = RefreshAsync();
    }
}
