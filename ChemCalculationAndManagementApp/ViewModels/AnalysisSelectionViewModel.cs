using ChemCalculationAndManagementApp.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Diagnostics;
using ChemCalculationAndManagementApp.Permissions; // Your custom permission class
using MauiPermissions = Microsoft.Maui.ApplicationModel.Permissions; // Alias to avoid conflicts

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class AnalysisSelectionViewModel : ObservableObject
    {
        // --- Service ---
        private readonly BatchAnalysisService _batchAnalysisService;
        private readonly SettingsService _settingsService;

        // --- UI-Bound Properties ---
        [ObservableProperty] private string selectedWorkshop = string.Empty;
        [ObservableProperty] private string selectedDate = string.Empty;
        [ObservableProperty] private string selectedMachineOrContainer = string.Empty;
        [ObservableProperty] private string selectedParameter = string.Empty;

        // --- State Properties for the UI ---
        [ObservableProperty] private bool isAnalyzing;
        [ObservableProperty] private string analysisProgress = string.Empty;
        [ObservableProperty] private string statusMessage = string.Empty;

        public ObservableCollection<string> Workshops { get; } = new();
        public ObservableCollection<string> Dates { get; } = new();
        public ObservableCollection<string> MachinesOrContainers { get; } = new();
        public ObservableCollection<string> Parameters { get; } = new();

        private readonly string _baseStoragePath;

        public AnalysisSelectionViewModel(BatchAnalysisService batchAnalysisService, SettingsService settingsService)
        {
            _batchAnalysisService = batchAnalysisService;
            _settingsService = settingsService;
            _baseStoragePath = Path.Combine(GetPublicRootPath(), "TOFData");
        }

        public void LoadWorkshops()
        {
            try
            {
                if (!Directory.Exists(_baseStoragePath)) return;
                var workshopDirs = Directory.GetDirectories(_baseStoragePath);
                Workshops.Clear();
                foreach (var dir in workshopDirs)
                {
                    Workshops.Add(Path.GetFileName(dir));
                }
            }
            catch (Exception ex) { Debug.WriteLine($"Failed to load workshops: {ex.Message}"); }
        }

        // --- Cascading Logic (no changes here) ---
        partial void OnSelectedWorkshopChanged(string value)
        {
            Dates.Clear();
            MachinesOrContainers.Clear();
            Parameters.Clear();
            SelectedDate = string.Empty;
            if (string.IsNullOrEmpty(value)) return;

            var workshopPath = Path.Combine(_baseStoragePath, value);
            if (!Directory.Exists(workshopPath)) return;
            foreach (var dir in Directory.GetDirectories(workshopPath))
            {
                Dates.Add(Path.GetFileName(dir));
            }
        }

        partial void OnSelectedDateChanged(string value)
        {
            MachinesOrContainers.Clear();
            Parameters.Clear();
            SelectedMachineOrContainer = string.Empty;
            if (string.IsNullOrEmpty(SelectedWorkshop) || string.IsNullOrEmpty(value)) return;

            var datePath = Path.Combine(_baseStoragePath, SelectedWorkshop, value);
            if (!Directory.Exists(datePath)) return;
            foreach (var dir in Directory.GetDirectories(datePath))
            {
                MachinesOrContainers.Add(Path.GetFileName(dir));
            }
        }

        partial void OnSelectedMachineOrContainerChanged(string value)
        {
            Parameters.Clear();
            SelectedParameter = string.Empty;
            if (string.IsNullOrEmpty(SelectedWorkshop) || string.IsNullOrEmpty(SelectedDate) || string.IsNullOrEmpty(value)) return;

            if (value == "ContainersData")
            {
                Parameters.Add("ContainersData");
                SelectedParameter = "ContainersData";
                return;
            }

            var machinePath = Path.Combine(_baseStoragePath, SelectedWorkshop, SelectedDate, value);
            if (!Directory.Exists(machinePath)) return;
            foreach (var materialDir in Directory.GetDirectories(machinePath))
            {
                foreach (var paramDir in Directory.GetDirectories(materialDir))
                {
                    Parameters.Add($"{Path.GetFileName(materialDir)}_{Path.GetFileName(paramDir)}");
                }
            }
        }

        [RelayCommand(CanExecute = nameof(CanAnalyze))]
        private async Task StartAnalysis()
        {
            IsAnalyzing = true;
            StatusMessage = "";
            AnalysisProgress = "Checking permissions...";

            // --- USE THE NEW, ROBUST PERMISSION CHECKER ---
            bool hasPermission = await CheckAndRequestStoragePermissionAsync();
            if (!hasPermission)
            {
                StatusMessage = "File access permission is required for analysis. Please grant it and try again.";
                IsAnalyzing = false;
                return;
            }

            AnalysisProgress = "Starting analysis...";

            try
            {
                string finalFolderPath;
                if (SelectedMachineOrContainer == "ContainersData")
                {
                    finalFolderPath = Path.Combine(_baseStoragePath, SelectedWorkshop, SelectedDate, "ContainersData");
                }
                else
                {
                    var parts = SelectedParameter.Split('_');
                    if (parts.Length < 2)
                    {
                        StatusMessage = "Error: Invalid parameter format.";
                        IsAnalyzing = false;
                        return;
                    }
                    finalFolderPath = Path.Combine(_baseStoragePath, SelectedWorkshop, SelectedDate, SelectedMachineOrContainer, parts[0], parts[1]);
                }

                if (!Directory.Exists(finalFolderPath))
                {
                    StatusMessage = $"Error: The folder does not exist. Path: {finalFolderPath}";
                    IsAnalyzing = false;
                    return;
                }

                // Pass the Machine Name (e.g., "Desma3") and the Parameter (e.g., "pu_legs")
                var prompt = ChemCalculationAndManagementApp.Services.AnalysisPrompts.GetPromptFor(SelectedMachineOrContainer, SelectedParameter);
                string spreadsheetId = "1wuFRW6nl5TUFKOtBGUOdyKL-LT528yhYbmVyCsZqAmU";
                string range = "Sheet1!A1";
                var progressReporter = new Progress<string>(message => AnalysisProgress = message);

                bool success = await _batchAnalysisService.RunAnalysisAndUploadAsync(
                    finalFolderPath,
                    prompt,
                    spreadsheetId,
                    range,
                    progressReporter,
                    _settingsService.DebugEnabled  // Pass debug setting from SettingsService
                );

                StatusMessage = success ? "Batch process completed successfully!" : "Batch process failed or was incomplete.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"A critical error occurred: {ex.Message}";
                Debug.WriteLine($"CRITICAL ERROR in StartAnalysis: {ex}");
            }
            finally
            {
                IsAnalyzing = false;
            }
        }

        private bool CanAnalyze()
        {
            return !string.IsNullOrEmpty(SelectedParameter) && !IsAnalyzing;
        }

        partial void OnSelectedParameterChanged(string value) => StartAnalysisCommand.NotifyCanExecuteChanged();
        partial void OnIsAnalyzingChanged(bool value) => StartAnalysisCommand.NotifyCanExecuteChanged();

        // --- NEW NATIVE PERMISSION CHECKER METHOD ---
        private async Task<bool> CheckAndRequestStoragePermissionAsync()
        {
#if ANDROID
            // On Android 11 (API 30) and above, we need MANAGE_EXTERNAL_STORAGE permission
            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.R)
            {
                // The NATIVE Android check is the source of truth
                if (Android.OS.Environment.IsExternalStorageManager)
                {
                    return true;
                }
                else
                {
                    // Launch intent to open "All Files Access" settings
                    var intent = new Android.Content.Intent();
                    intent.SetAction(Android.Provider.Settings.ActionManageAppAllFilesAccessPermission);
                    var uri = Android.Net.Uri.FromParts("package", Microsoft.Maui.ApplicationModel.Platform.CurrentActivity.PackageName, null);
                    intent.SetData(uri);
                    intent.SetFlags(Android.Content.ActivityFlags.NewTask);

                    // Launch it
                    Microsoft.Maui.ApplicationModel.Platform.CurrentActivity.StartActivity(intent);

                    StatusMessage = "Please grant 'All Files Access' in the settings screen that just opened, then try again.";

                    // Return false since user needs to grant permission manually
                    return false;
                }
            }
            else
            {
                // On older versions (Android 10 and below), request the custom permission
                var status = await MauiPermissions.CheckStatusAsync<ManageExternalStoragePermission>();
                if (status != PermissionStatus.Granted)
                {
                    status = await MauiPermissions.RequestAsync<ManageExternalStoragePermission>();
                }
                return status == PermissionStatus.Granted;
            }
#else
            // For non-Android platforms, this permission is not needed
            await Task.CompletedTask;
            return true;
#endif
        }

        private string GetPublicRootPath()
        {
#if ANDROID
            return Android.OS.Environment.GetExternalStoragePublicDirectory(Android.OS.Environment.DirectoryDocuments).AbsolutePath;
#elif WINDOWS
            return @"G:\cumpromat\";
#else
            return FileSystem.AppDataDirectory;
#endif
        }
    }
}
