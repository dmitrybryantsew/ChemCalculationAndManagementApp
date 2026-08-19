using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace ChemCalculationAndManagementApp.ViewModels;

public partial class PersonalOrganizerViewModel : ObservableObject
{
    private const string AllFilter = "All";
    private const string NeedsReviewFilter = "Needs Review";

    private readonly PersonalOrganizerRepository _repository;
    private readonly PersonalOrganizerImportService _importService;
    private readonly PersonalOrganizerGoogleExportService _exportService;
    private readonly GitHubProjectImportService _gitHubImportService;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool isBusy;

    [ObservableProperty]
    private string statusText = "Import a sanitized XLSX or CSV to start organizing.";

    [ObservableProperty]
    private string selectedKind = AllFilter;

    [ObservableProperty]
    private string selectedArea = AllFilter;

    [ObservableProperty]
    private bool showHidden;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditorVisible))]
    private PersonalOrganizerRecord? selectedRecord;

    public bool IsNotBusy => !IsBusy;

    public bool IsEditorVisible => SelectedRecord != null;

    public ObservableCollection<string> KindFilters { get; } =
    [
        AllFilter,
        NeedsReviewFilter,
        PersonalOrganizerKinds.Project,
        PersonalOrganizerKinds.Task,
        PersonalOrganizerKinds.Plan,
        PersonalOrganizerKinds.Idea,
        PersonalOrganizerKinds.Resource,
        PersonalOrganizerKinds.Learning,
        PersonalOrganizerKinds.Media,
        PersonalOrganizerKinds.Link,
        PersonalOrganizerKinds.Note,
        PersonalOrganizerKinds.Account,
        PersonalOrganizerKinds.Finance,
        PersonalOrganizerKinds.Document,
        PersonalOrganizerKinds.Unknown
    ];

    public ObservableCollection<string> AreaFilters { get; } =
    [
        AllFilter,
        PersonalOrganizerAreas.Programming,
        PersonalOrganizerAreas.Work,
        PersonalOrganizerAreas.IRL,
        PersonalOrganizerAreas.Study,
        PersonalOrganizerAreas.Finance,
        PersonalOrganizerAreas.Health,
        PersonalOrganizerAreas.Home,
        PersonalOrganizerAreas.Admin,
        PersonalOrganizerAreas.Other
    ];

    public ObservableCollection<string> EditableKinds { get; } =
    [
        PersonalOrganizerKinds.Project,
        PersonalOrganizerKinds.Task,
        PersonalOrganizerKinds.Plan,
        PersonalOrganizerKinds.Idea,
        PersonalOrganizerKinds.Resource,
        PersonalOrganizerKinds.Learning,
        PersonalOrganizerKinds.Media,
        PersonalOrganizerKinds.Link,
        PersonalOrganizerKinds.Note,
        PersonalOrganizerKinds.Account,
        PersonalOrganizerKinds.Contact,
        PersonalOrganizerKinds.Finance,
        PersonalOrganizerKinds.Document,
        PersonalOrganizerKinds.Unknown
    ];

    public ObservableCollection<string> EditableAreas { get; } =
    [
        PersonalOrganizerAreas.Programming,
        PersonalOrganizerAreas.Work,
        PersonalOrganizerAreas.IRL,
        PersonalOrganizerAreas.Study,
        PersonalOrganizerAreas.Finance,
        PersonalOrganizerAreas.Health,
        PersonalOrganizerAreas.Home,
        PersonalOrganizerAreas.Admin,
        PersonalOrganizerAreas.Other
    ];

    public ObservableCollection<string> StatusOptions { get; } =
    [
        "",
        "Idea",
        "Active",
        "Paused",
        "Done",
        "Abandoned",
        NeedsReviewFilter
    ];

    public ObservableCollection<PersonalOrganizerRecord> Records { get; } = [];

    public PersonalOrganizerViewModel(
        PersonalOrganizerRepository repository,
        PersonalOrganizerImportService importService,
        PersonalOrganizerGoogleExportService exportService,
        GitHubProjectImportService gitHubImportService)
    {
        _repository = repository;
        _importService = importService;
        _exportService = exportService;
        _gitHubImportService = gitHubImportService;
    }

    partial void OnSelectedKindChanged(string value)
    {
        _ = LoadRecordsAsync();
    }

    partial void OnSelectedAreaChanged(string value)
    {
        _ = LoadRecordsAsync();
    }

    partial void OnShowHiddenChanged(bool value)
    {
        _ = LoadRecordsAsync();
    }

    [RelayCommand]
    public async Task LoadRecordsAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var records = await GetSelectedRecordsAsync();

            Records.Clear();
            foreach (var record in records)
            {
                Records.Add(record);
            }

            StatusText = $"Loaded {Records.Count} organizer records.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ImportFile()
    {
        if (IsBusy)
        {
            return;
        }

        var fileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            { DevicePlatform.WinUI, [".xlsx", ".csv"] },
            { DevicePlatform.Android, ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "text/csv", "text/comma-separated-values"] },
            { DevicePlatform.iOS, ["org.openxmlformats.spreadsheetml.sheet", "public.comma-separated-values-text"] },
            { DevicePlatform.MacCatalyst, ["org.openxmlformats.spreadsheetml.sheet", "public.comma-separated-values-text"] }
        });

        var results = await FilePicker.PickMultipleAsync(new PickOptions
        {
            PickerTitle = "Select sanitized organizer sheet or curated CSV files",
            FileTypes = fileTypes
        });

        var pickedFiles = results?.ToList() ?? [];
        if (pickedFiles.Count == 0)
        {
            return;
        }

        var paths = new List<string>();
        foreach (var result in pickedFiles)
        {
            var path = result.FullPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                var tempPath = Path.Combine(FileSystem.CacheDirectory, result.FileName);
                await using var source = await result.OpenReadAsync();
                await using var destination = File.Create(tempPath);
                await source.CopyToAsync(destination);
                path = tempPath;
            }

            paths.Add(path);
        }

        IsBusy = true;
        try
        {
            var importResult = await _importService.ImportManyAsync(paths, replaceExisting: true);
            SelectedKind = AllFilter;
            SelectedArea = AllFilter;
            await LoadRecordsIgnoringBusyAsync();
            StatusText = $"Imported {importResult.ImportedCount} rows from {pickedFiles.Count} file(s). Sensitive-looking rows are marked Account and excluded from export.";
        }
        catch (Exception ex)
        {
            StatusText = $"Import failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ClearAll()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var count = await _repository.DeleteAllAsync();
            Records.Clear();
            StatusText = $"Cleared {count} organizer records.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ImportGitHub()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var imported = await _gitHubImportService.ImportRepositoriesAsync();
            SelectedArea = PersonalOrganizerAreas.Programming;
            SelectedKind = PersonalOrganizerKinds.Project;
            await LoadRecordsIgnoringBusyAsync();
            StatusText = $"Imported or updated {imported} GitHub repositories.";
        }
        catch (Exception ex)
        {
            StatusText = $"GitHub import failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExportToGoogleSheets()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var spreadsheetId = await _exportService.ExportAsync();
            StatusText = $"Exported non-sensitive organizer records to Google Sheets. Spreadsheet ID: {spreadsheetId}";
        }
        catch (Exception ex)
        {
            StatusText = $"Google export failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task HideSelected()
    {
        return SetSelectedHiddenAsync(true);
    }

    [RelayCommand]
    private Task ShowSelected()
    {
        return SetSelectedHiddenAsync(false);
    }

    private async Task SetSelectedHiddenAsync(bool hidden)
    {
        if (IsBusy || SelectedRecord == null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            SelectedRecord.IsHidden = hidden;
            var savedId = SelectedRecord.Id;
            await _repository.SaveAsync(SelectedRecord);
            await LoadRecordsIgnoringBusyAsync();
            SelectedRecord = hidden && !ShowHidden ? null : Records.FirstOrDefault(r => r.Id == savedId);
            StatusText = hidden ? "Project hidden from normal organizer views." : "Project is visible in organizer views.";
        }
        catch (Exception ex)
        {
            StatusText = $"Visibility update failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveSelected()
    {
        if (IsBusy || SelectedRecord == null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var savedId = SelectedRecord.Id;
            await _repository.SaveAsync(SelectedRecord);
            await LoadRecordsIgnoringBusyAsync();
            SelectedRecord = Records.FirstOrDefault(r => r.Id == savedId);
            StatusText = "Saved organizer record.";
        }
        catch (Exception ex)
        {
            StatusText = $"Save failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task MarkReviewed()
    {
        if (SelectedRecord == null)
        {
            return;
        }

        SelectedRecord.LastReviewedAt = DateTime.UtcNow;
        SelectedRecord.ReviewReason = string.Empty;
        if (SelectedRecord.Status.Equals(NeedsReviewFilter, StringComparison.OrdinalIgnoreCase))
        {
            SelectedRecord.Status = string.Empty;
        }

        await SaveSelected();
        StatusText = "Marked record as reviewed.";
    }

    [RelayCommand]
    private async Task DeleteSelected()
    {
        if (IsBusy || SelectedRecord == null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var deleted = await _repository.DeleteAsync(SelectedRecord);
            Records.Remove(SelectedRecord);
            SelectedRecord = null;
            StatusText = deleted > 0 ? "Deleted organizer record." : "Record was already gone.";
        }
        catch (Exception ex)
        {
            StatusText = $"Delete failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadRecordsIgnoringBusyAsync()
    {
        var records = await GetSelectedRecordsAsync();

        Records.Clear();
        foreach (var record in records)
        {
            Records.Add(record);
        }
    }

    private async Task<List<PersonalOrganizerRecord>> GetSelectedRecordsAsync()
    {
        var area = SelectedArea == AllFilter ? null : SelectedArea;
        var records = SelectedKind switch
        {
            AllFilter => await _repository.GetFilteredAsync(null, area, ShowHidden),
            NeedsReviewFilter => await _repository.GetNeedsReviewAsync(ShowHidden),
            _ => await _repository.GetFilteredAsync(SelectedKind, area, ShowHidden)
        };

        if (SelectedKind == NeedsReviewFilter && !string.IsNullOrWhiteSpace(area))
        {
            records = records
                .Where(r => (r.Area ?? string.Empty).Equals(area, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return records;
    }
}
