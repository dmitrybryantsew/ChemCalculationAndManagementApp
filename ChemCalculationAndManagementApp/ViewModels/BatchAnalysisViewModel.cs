using ChemCalculationAndManagementApp.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Diagnostics;
using System.Text;
using System.Web;

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class BatchAnalysisViewModel : ObservableObject, IQueryAttributable
    {
        private readonly ApiService _apiService;
        private readonly SettingsService _settingsService;
        private string _targetFolderPath = string.Empty;
        private string _analysisPrompt = string.Empty;

        [ObservableProperty][NotifyPropertyChangedFor(nameof(IsNotBusy))] private bool isBusy;
        public bool IsNotBusy => !IsBusy;

        [ObservableProperty] private string pageTitle = string.Empty;
        [ObservableProperty] private string statusText = string.Empty;
        [ObservableProperty] private string resultsText = string.Empty;
        [ObservableProperty] private double progress;

        // DebugEnabled now uses the global settings
        public bool DebugEnabled => _settingsService.DebugEnabled;

        public BatchAnalysisViewModel(ApiService apiService, SettingsService settingsService)
        {
            _apiService = apiService;
            _settingsService = settingsService;
            // Subscribe to property changed events from settings service
            _settingsService.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(SettingsService.DebugEnabled))
                {
                    OnPropertyChanged(nameof(DebugEnabled));
                }
            };
        }

        // Method called on navigation: receives the folder path and prompt
        public void ApplyQueryAttributes(IDictionary<string, object> query)
        {
            _targetFolderPath = HttpUtility.UrlDecode(query["folderPath"] as string) ?? string.Empty;
            _analysisPrompt = HttpUtility.UrlDecode(query["prompt"] as string) ?? string.Empty;

            PageTitle = $"Analyzing: {Path.GetFileName(_targetFolderPath)}";
            StatusText = "Ready to start analysis.";
        }

        [RelayCommand]
        private async Task StartAnalysis()
        {
            if (IsBusy || string.IsNullOrEmpty(_targetFolderPath)) return;

            IsBusy = true;
            ResultsText = string.Empty;
            Progress = 0;
            var resultsBuilder = new StringBuilder();
            var debugLog = new StringBuilder();
            int successCount = 0;
            int failureCount = 0;
            var startTime = DateTime.Now;

            try
            {
                if (DebugEnabled)
                {
                    debugLog.AppendLine($"=== DEBUG LOG STARTED AT {startTime:yyyy-MM-dd HH:mm:ss.fff} ===");
                    debugLog.AppendLine($"Target Folder: {_targetFolderPath}");
                    debugLog.AppendLine($"Prompt: {_analysisPrompt}");
                    debugLog.AppendLine($"Folder Exists: {Directory.Exists(_targetFolderPath)}");
                }

                if (!Directory.Exists(_targetFolderPath))
                {
                    StatusText = "Error: Target directory not found.";
                    debugLog.AppendLine("ERROR: Directory does not exist!");
                    ResultsText = debugLog.ToString();
                    return;
                }

                var imageFiles = Directory.GetFiles(_targetFolderPath)
                    .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                                f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                                f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (DebugEnabled)
                {
                    debugLog.AppendLine($"Found {imageFiles.Count} image files");
                    foreach (var file in imageFiles)
                    {
                        var fileInfo = new FileInfo(file);
                        debugLog.AppendLine($"  - {Path.GetFileName(file)} ({fileInfo.Length} bytes, {fileInfo.LastWriteTime:yyyy-MM-dd HH:mm:ss})");
                    }
                }

                if (imageFiles.Count == 0)
                {
                    StatusText = "No images found in the selected directory.";
                    debugLog.AppendLine("ERROR: No images found!");
                    ResultsText = debugLog.ToString();
                    return;
                }

                for (int i = 0; i < imageFiles.Count; i++)
                {
                    string currentFile = imageFiles[i];
                    var fileStartTime = DateTime.Now;
                    StatusText = $"Processing {i + 1}/{imageFiles.Count}: {Path.GetFileName(currentFile)}";

                    if (DebugEnabled)
                    {
                        debugLog.AppendLine($"\n[{i + 1}/{imageFiles.Count}] Processing: {Path.GetFileName(currentFile)}");
                        debugLog.AppendLine($"  Full Path: {currentFile}");
                        debugLog.AppendLine($"  File Size: {new FileInfo(currentFile).Length} bytes");
                    }

                    try
                    {
                        var response = await _apiService.AnalyzeImageAsync(currentFile, _analysisPrompt);
                        var elapsed = DateTime.Now - fileStartTime;

                        if (DebugEnabled)
                        {
                            debugLog.AppendLine($"  Request Time: {elapsed.TotalSeconds:F2} seconds");
                            debugLog.AppendLine($"  Response Null: {response == null}");
                            if (response != null)
                            {
                                debugLog.AppendLine($"  Analysis Length: {response.analysis?.Length ?? 0} chars");
                                debugLog.AppendLine($"  Analysis Preview: {(response.analysis?.Length > 100 ? response.analysis.Substring(0, 100) + "..." : response.analysis)}");
                            }
                        }

                        if (response != null && !string.IsNullOrEmpty(response.analysis))
                        {
                            resultsBuilder.AppendLine($"--- {Path.GetFileName(currentFile)} ---");
                            resultsBuilder.AppendLine(response.analysis.Trim());
                            resultsBuilder.AppendLine();
                            successCount++;
                            if (DebugEnabled) debugLog.AppendLine($"  Status: SUCCESS");
                        }
                        else
                        {
                            resultsBuilder.AppendLine($"--- FAILED: {Path.GetFileName(currentFile)} ---");
                            resultsBuilder.AppendLine("  No response or empty analysis returned");
                            if (DebugEnabled) debugLog.AppendLine($"  Status: FAILED (null or empty response)");
                            failureCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        var elapsed = DateTime.Now - fileStartTime;
                        resultsBuilder.AppendLine($"--- FAILED: {Path.GetFileName(currentFile)} ---");
                        resultsBuilder.AppendLine($"  Exception: {ex.GetType().Name} - {ex.Message}");
                        if (DebugEnabled)
                        {
                            debugLog.AppendLine($"  Request Time: {elapsed.TotalSeconds:F2} seconds");
                            debugLog.AppendLine($"  Status: EXCEPTION");
                            debugLog.AppendLine($"  Exception Type: {ex.GetType().Name}");
                            debugLog.AppendLine($"  Exception Message: {ex.Message}");
                            debugLog.AppendLine($"  Stack Trace: {ex.StackTrace}");
                        }
                        failureCount++;
                    }

                    ResultsText = resultsBuilder.ToString();
                    Progress = (double)(i + 1) / imageFiles.Count;
                }

                var totalElapsed = DateTime.Now - startTime;
                StatusText = $"Analysis complete! {successCount} succeeded, {failureCount} failed.";

                if (DebugEnabled)
                {
                    debugLog.AppendLine($"\n=== SUMMARY ===");
                    debugLog.AppendLine($"Total Time: {totalElapsed.TotalSeconds:F2} seconds");
                    debugLog.AppendLine($"Total Files: {imageFiles.Count}");
                    debugLog.AppendLine($"Success: {successCount}");
                    debugLog.AppendLine($"Failed: {failureCount}");
                    debugLog.AppendLine($"=== DEBUG LOG ENDED ===");
                    ResultsText = debugLog.ToString() + "\n\n" + resultsBuilder.ToString();
                }
            }
            catch (Exception ex)
            {
                StatusText = $"An error occurred: {ex.Message}";
                if (DebugEnabled)
                {
                    debugLog.AppendLine($"\n=== FATAL ERROR ===");
                    debugLog.AppendLine($"Exception Type: {ex.GetType().Name}");
                    debugLog.AppendLine($"Message: {ex.Message}");
                    debugLog.AppendLine($"Stack Trace:\n{ex.StackTrace}");
                    if (ex.InnerException != null)
                    {
                        debugLog.AppendLine($"Inner Exception: {ex.InnerException.Message}");
                    }
                    ResultsText = debugLog.ToString();
                }
                Debug.WriteLine(ex);
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
