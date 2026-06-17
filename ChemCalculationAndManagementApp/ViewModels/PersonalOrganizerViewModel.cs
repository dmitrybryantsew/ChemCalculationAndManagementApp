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

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    private bool isBusy;

    [ObservableProperty]
    private string statusText = "Import a sanitized XLSX or CSV to start organizing.";

    [ObservableProperty]
    private string selectedKind = AllFilter;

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
        PersonalOrganizerGoogleExportService exportService)
    {
        _repository = repository;
        _importService = importService;
        _exportService = exportService;
    }

    partial void OnSelectedKindChanged(string value)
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

    private Task<List<PersonalOrganizerRecord>> GetSelectedRecordsAsync()
    {
        return SelectedKind switch
        {
            AllFilter => _repository.GetAllAsync(),
            NeedsReviewFilter => _repository.GetNeedsReviewAsync(),
            _ => _repository.GetByKindAsync(SelectedKind)
        };
    }
}
