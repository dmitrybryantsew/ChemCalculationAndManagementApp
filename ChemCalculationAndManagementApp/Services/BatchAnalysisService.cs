// Services/BatchAnalysisService.cs
using ChemCalculationAndManagementApp.Models;
using System.Diagnostics;
using System.IO;

namespace ChemCalculationAndManagementApp.Services
{
    public class BatchAnalysisService
    {
        private readonly OpenRouterService _aiService;
        private readonly SettingsService _settingsService;
        private readonly GoogleSheetsService _googleSheetsService;

        public BatchAnalysisService(OpenRouterService aiService, GoogleSheetsService googleSheetsService, SettingsService settingsService)
        {
            _aiService = aiService;
            _googleSheetsService = googleSheetsService;
            _settingsService = settingsService;
        }

        public async Task<bool> RunAnalysisAndUploadAsync(
            string imageFolderPath,
            string analysisPrompt,
            string spreadsheetId,
            string sheetRange,
            IProgress<string> progress,
            bool debugEnabled = false)
        {
            var startTime = DateTime.Now;
            try
            {
                if (debugEnabled)
                {
                    progress?.Report($"=== DEBUG MODE ENABLED ===");
                    progress?.Report($"Start Time: {startTime:yyyy-MM-dd HH:mm:ss.fff}");
                    progress?.Report($"Image Folder: {imageFolderPath}");
                    progress?.Report($"Spreadsheet ID: {spreadsheetId}");
                    progress?.Report($"Sheet Range: {sheetRange}");
                    progress?.Report($"Folder Exists: {Directory.Exists(imageFolderPath)}");
                }

                // 1. Authenticate with Google
                var authStartTime = DateTime.Now;
                progress?.Report("Authenticating with Google...");

                bool authSuccess;
                try
                {
                    authSuccess = await _googleSheetsService.AuthenticateAsync();
                }
                catch (Exception ex)
                {
                    if (debugEnabled)
                    {
                        progress?.Report($"[AUTH ERROR] Exception during authentication:");
                        progress?.Report($"  Type: {ex.GetType().Name}");
                        progress?.Report($"  Message: {ex.Message}");
                        if (ex.InnerException != null)
                            progress?.Report($"  Inner: {ex.InnerException.Message}");
                    }
                    progress?.Report("Google Authentication Failed.");
                    return false;
                }

                if (debugEnabled)
                {
                    var authElapsed = DateTime.Now - authStartTime;
                    progress?.Report($"[AUTH] Success (took {authElapsed.TotalSeconds:F2}s)");
                }

                if (!authSuccess)
                {
                    progress?.Report("Google Authentication Failed.");
                    return false;
                }

                // 2. Find all image files in the selected folder
                progress?.Report("Finding images...");
                var imageFiles = Directory.GetFiles(imageFolderPath, "*.jpg");
                if (imageFiles.Length == 0)
                {
                    // Let's also check for other common extensions just in case
                    var allImageFiles = Directory.EnumerateFiles(imageFolderPath)
                                                 .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                                                             f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                                                             f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                                                 .ToArray();
                    if (allImageFiles.Length == 0)
                    {
                        progress?.Report("No images (.jpg, .jpeg, .png) found in the selected folder.");
                        return false;
                    }
                    imageFiles = allImageFiles;
                }

                if (debugEnabled)
                {
                    progress?.Report($"[FILE DISCOVERY] Found {imageFiles.Length} images:");
                    foreach (var file in imageFiles)
                    {
                        var fi = new FileInfo(file);
                        progress?.Report($"  - {fi.Name} ({fi.Length:N0} bytes, modified: {fi.LastWriteTime:yyyy-MM-dd HH:mm:ss})");
                    }
                }

                var resultsForSheet = new List<IList<object>>();
                resultsForSheet.Add(new List<object> { "Timestamp", "FolderPath", "FileName", "AnalysisResult" });

                // 3. Loop through each image, analyze it, and collect results
                int successCount = 0;
                int failureCount = 0;

                for (int i = 0; i < imageFiles.Length; i++)
                {
                    var filePath = imageFiles[i];
                    string fileName = Path.GetFileName(filePath);
                    var fileStartTime = DateTime.Now;

                    progress?.Report($"[{i + 1}/{imageFiles.Length}] Analyzing: {fileName}");
                    Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Processing: {filePath}");

                    if (debugEnabled)
                    {
                        progress?.Report($"  [{i + 1}/{imageFiles.Length}] {fileName}");
                        progress?.Report($"    Path: {filePath}");
                        progress?.Report($"    Size: {new FileInfo(filePath).Length:N0} bytes");
                    }

                    try
                    {
                        // Convert image to Base64 data URI
                        var convertStartTime = DateTime.Now;
                        byte[] imageBytes = await File.ReadAllBytesAsync(filePath);
                        string base64Image = Convert.ToBase64String(imageBytes);
                        string extension = Path.GetExtension(filePath).ToLowerInvariant();
                        string mimeType = extension switch
                        {
                            ".png" => "image/png",
                            _ => "image/jpeg"
                        };
                        string imageDataUrl = $"data:{mimeType};base64,{base64Image}";

                        var convertElapsed = DateTime.Now - convertStartTime;
                        Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Image converted to base64, size: {imageBytes.Length} bytes");

                        if (debugEnabled)
                        {
                            progress?.Report($"    Base64 conversion: {convertElapsed.TotalSeconds:F2}s");
                            progress?.Report($"    MIME type: {mimeType}");
                        }

                        // DETERMINE CONFIGURATION
                        string currentProvider = _settingsService.AiProvider; // "OpenRouter" or "ZAI"
                        string currentApiKey = "";
                        string currentModel = "";

                        if (currentProvider == "ZAI")
                        {
                            currentApiKey = _settingsService.ZaiApiKey;
                            currentModel = "glm-4v"; // The model name for GLM 4.6V Vision
                        }
                        else
                        {
                            // OpenRouter Fallback
                            currentApiKey = "OPENROUTER_API_KEY_REMOVED";
                            currentModel = "google/gemma-3-27b-it:free";
                        }

                        // Call AI Service with dynamic provider configuration
                        var apiStartTime = DateTime.Now;
                        string analysisResult = await _aiService.AnalyzeImageAsync(
                            provider: currentProvider,
                            apiKey: currentApiKey,
                            model: currentModel,
                            prompt: analysisPrompt,
                            imageUrl: imageDataUrl
                        );
                        var apiElapsed = DateTime.Now - apiStartTime;

                        if (debugEnabled)
                        {
                            progress?.Report($"    API call: {apiElapsed.TotalSeconds:F2}s");
                        }

                        if (analysisResult == null)
                        {
                            Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] WARNING: Null response for {fileName}");
                            if (debugEnabled)
                            {
                                progress?.Report($"    Status: FAILED (null response from AI)");
                            }
                            resultsForSheet.Add(new List<object>
                            {
                                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                                imageFolderPath,
                                fileName,
                                "Error: Null response from AI."
                            });
                            failureCount++;
                        }
                        else
                        {
                            var fileElapsed = DateTime.Now - fileStartTime;
                            Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Successfully analyzed: {fileName}");
                            if (debugEnabled)
                            {
                                progress?.Report($"    Status: SUCCESS");
                                progress?.Report($"    Result length: {analysisResult.Length} chars");
                                progress?.Report($"    Total file time: {fileElapsed.TotalSeconds:F2}s");
                            }
                            resultsForSheet.Add(new List<object>
                            {
                                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                                imageFolderPath,
                                fileName,
                                analysisResult
                            });
                            successCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        var fileElapsed = DateTime.Now - fileStartTime;
                        Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] ERROR processing {fileName}: {ex.GetType().Name} - {ex.Message}");
                        if (debugEnabled)
                        {
                            progress?.Report($"    Status: EXCEPTION");
                            progress?.Report($"    Type: {ex.GetType().Name}");
                            progress?.Report($"    Message: {ex.Message}");
                            progress?.Report($"    Time before error: {fileElapsed.TotalSeconds:F2}s");
                        }
                        resultsForSheet.Add(new List<object>
                        {
                            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                            imageFolderPath,
                            fileName,
                            $"Error: {ex.GetType().Name} - {ex.Message}"
                        });
                        failureCount++;
                    }
                }

                var totalElapsed = DateTime.Now - startTime;
                Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Processing complete: {successCount} succeeded, {failureCount} failed");

                if (debugEnabled)
                {
                    progress?.Report($"\n=== PROCESSING SUMMARY ===");
                    progress?.Report($"Total files: {imageFiles.Length}");
                    progress?.Report($"Success: {successCount}");
                    progress?.Report($"Failed: {failureCount}");
                    progress?.Report($"Total time: {totalElapsed.TotalSeconds:F2}s");
                    progress?.Report($"Avg time per file: {totalElapsed.TotalMilliseconds / imageFiles.Length:F2}ms");
                }

                // 4. Upload all collected data to Google Sheets
                var uploadStartTime = DateTime.Now;
                progress?.Report($"Uploading {resultsForSheet.Count - 1} results to Google Sheets...");
                Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Starting Google Sheets upload...");

                if (debugEnabled)
                {
                    progress?.Report($"[GOOGLE SHEETS] Starting upload...");
                    progress?.Report($"  Rows to upload: {resultsForSheet.Count - 1}");
                    progress?.Report($"  Spreadsheet: {spreadsheetId}");
                    progress?.Report($"  Range: {sheetRange}");
                }

                bool uploadSuccess;
                try
                {
                    uploadSuccess = await _googleSheetsService.AppendDataAsync(spreadsheetId, sheetRange, resultsForSheet);
                }
                catch (Exception ex)
                {
                    var uploadElapsed = DateTime.Now - uploadStartTime;
                    if (debugEnabled)
                    {
                        progress?.Report($"[UPLOAD ERROR] Exception during upload:");
                        progress?.Report($"  Time elapsed: {uploadElapsed.TotalSeconds:F2}s");
                        progress?.Report($"  Type: {ex.GetType().Name}");
                        progress?.Report($"  Message: {ex.Message}");
                        if (ex.InnerException != null)
                            progress?.Report($"  Inner: {ex.InnerException.Message}");
                    }
                    progress?.Report("Upload to Google Sheets failed, but analysis results are available locally.");
                    Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Google Sheets upload FAILED");
                    return false;
                }

                var uploadElapsedTotal = DateTime.Now - uploadStartTime;
                var totalElapsedFinal = DateTime.Now - startTime;

                if (uploadSuccess)
                {
                    string resultMsg = $"Success! Processed {imageFiles.Length} images: {successCount} succeeded, {failureCount} failed.";
                    progress?.Report(resultMsg);
                    Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {resultMsg}");

                    if (debugEnabled)
                    {
                        progress?.Report($"[GOOGLE SHEETS] Upload successful!");
                        progress?.Report($"  Upload time: {uploadElapsedTotal.TotalSeconds:F2}s");
                        progress?.Report($"=== FINAL SUMMARY ===");
                        progress?.Report($"Total time (including upload): {totalElapsedFinal.TotalSeconds:F2}s");
                    }
                }
                else
                {
                    progress?.Report("Upload to Google Sheets failed, but analysis results are available locally.");
                    Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Google Sheets upload FAILED");
                }

                return uploadSuccess;
            }
            catch (Exception ex)
            {
                var totalElapsed = DateTime.Now - startTime;
                Debug.WriteLine($"Batch analysis failed: {ex}");
                if (debugEnabled)
                {
                    progress?.Report($"\n=== FATAL ERROR ===");
                    progress?.Report($"Time before error: {totalElapsed.TotalSeconds:F2}s");
                    progress?.Report($"Type: {ex.GetType().Name}");
                    progress?.Report($"Message: {ex.Message}");
                    progress?.Report($"Stack Trace:\n{ex.StackTrace}");
                    if (ex.InnerException != null)
                    {
                        progress?.Report($"Inner Exception: {ex.InnerException.Message}");
                    }
                }
                progress?.Report($"An error occurred: {ex.Message}");
                return false;
            }
        }
    }
}