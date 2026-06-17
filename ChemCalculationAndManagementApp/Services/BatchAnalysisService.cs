// Services/BatchAnalysisService.cs
using ChemCalculationAndManagementApp.Models;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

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
            string _unusedSpreadsheetId, // We ignore the passed ID now
            string _unusedRange,         // We ignore the passed range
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

                // --- NEW DRIVE LOGIC ---
                progress?.Report("Checking Google Drive structure...");

                // 2. Get 'readings' folder
                string readingsFolderId = await _googleSheetsService.GetOrCreateFolderAsync("readings");

                // 3. Get 'reading_YYYY-MM-DD' spreadsheet
                string dateString = DateTime.Now.ToString("yyyy-MM-dd");
                string spreadsheetName = $"reading_{dateString}";
                string spreadsheetId = await _googleSheetsService.GetOrCreateSpreadsheetInFolderAsync(spreadsheetName, readingsFolderId);

                // 4. Determine Machine Name from folder path
                // Path structure: .../TOFData/Workshop7/2025-09-09/Stemma/pu/legs
                // We want "Stemma" (3 levels up from images)
                string machineName = "UnknownMachine";
                try
                {
                    var dirInfo = new DirectoryInfo(imageFolderPath);
                    // imageFolderPath = 'legs', Parent = 'pu', Parent.Parent = 'Stemma'
                    if (dirInfo.Parent?.Parent != null)
                    {
                        machineName = dirInfo.Parent.Parent.Name;
                    }
                }
                catch { /* fallback to default */ }

                if (debugEnabled)
                {
                    progress?.Report($"[DRIVE] Folder ID: {readingsFolderId}");
                    progress?.Report($"[DRIVE] Spreadsheet: {spreadsheetName} ({spreadsheetId})");
                    progress?.Report($"[DRIVE] Machine name: {machineName}");
                }

                // 5. Ensure tab for this machine exists
                progress?.Report($"Ensuring sheet '{machineName}' exists...");
                await _googleSheetsService.EnsureSheetExistsAsync(spreadsheetId, machineName);

                // 6. Find all image files in the selected folder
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

                // 7. Loop through each image, analyze it, and collect results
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
                        string currentProvider = _settingsService.AiProvider; // "OpenRouter", "OpenAIProxy", "ZAI", or "Chutes"
                        string currentApiKey = "";
                        string currentModel = "";

                        if (currentProvider == "ZAI")
                        {
                            currentApiKey = _settingsService.ZaiApiKey;
                            currentModel = "glm-4.6v"; // FIX: Use valid International ID
                        }
                        else if (currentProvider == "OpenAIProxy")
                        {
                            currentApiKey = _settingsService.OpenAiProxyApiKey?.Trim() ?? string.Empty;
                            currentModel = "nim:nvidia/nemotron-3-nano-omni-30b-a3b-reasoning";
                        }
                        else if (currentProvider == "Chutes")
                        {
                            currentApiKey = _settingsService.ChutesApiKey;
                            currentModel = "unsloth/Llama-3.2-11B-Vision-Instruct"; // Default Chutes vision model
                        }
                        else
                        {
                            // OpenRouter Fallback
                            currentApiKey = _settingsService.OpenRouterApiKey?.Trim() ?? string.Empty;
                            currentModel = "google/gemma-3-27b-it:free";
                        }

                        if (string.IsNullOrWhiteSpace(currentApiKey))
                        {
                            progress?.Report($"Please enter your {currentProvider} API key in Settings.");
                            return false;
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

                // ---------------------------------------------------------
                // DATA AGGREGATION LOGIC (New)
                // ---------------------------------------------------------
                if (analysisPrompt.Contains("JSON")) // Only run this if we asked for JSON
                {
                    progress?.Report("Processing JSON data and merging by station...");

                    // Dictionary to hold merged rows: Key = StationID, Value = [PU, TPU]
                    var stationData = new Dictionary<int, (string pu, string tpu)>();
                    var miscData = new List<IList<object>>(); // For Params

                    foreach (var resultRow in resultsForSheet)
                    {
                        // resultRow[3] is the AI analysis text
                        if (resultRow.Count < 4) continue;
                        string aiJson = resultRow[3]?.ToString() ?? string.Empty;

                        // Clean markdown code blocks if present (```json ... ```)
                        aiJson = aiJson.Replace("```json", "").Replace("```", "").Trim();

                        try
                        {
                            // CASE 1: Processing Legs (Array of stations)
                            if (aiJson.StartsWith("["))
                            {
                                var items = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(aiJson);
                                if (items == null) continue;
                                foreach (var item in items)
                                {
                                    // Try to get Station
                                    if (item.TryGetValue("station", out var sVal) && int.TryParse(sVal.ToString(), out int stationId))
                                    {
                                        if (!stationData.ContainsKey(stationId)) stationData[stationId] = ("", "");

                                        var current = stationData[stationId];

                                        if (item.TryGetValue("pu_val", out var puVal))
                                            stationData[stationId] = (puVal?.ToString() ?? string.Empty, current.tpu);

                                        if (item.TryGetValue("tpu_val", out var tpuVal))
                                            stationData[stationId] = (current.pu, tpuVal?.ToString() ?? string.Empty);
                                    }
                                }
                            }
                            // CASE 2: Processing Params (Single Object)
                            else if (aiJson.StartsWith("{"))
                            {
                                // Just add raw JSON as a row for now, or parse specific fields
                                miscData.Add(new List<object> { "Param Data", aiJson });
                            }
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"JSON Parse Error: {ex.Message}");
                        }
                    }

                    // ---------------------------------------------------------
                    // CONSTRUCT FINAL SHEET DATA
                    // ---------------------------------------------------------

                    // Clear the raw log list, we will build a pretty table
                    resultsForSheet.Clear();

                    // 1. Table Header
                    resultsForSheet.Add(new List<object> { "Station", "PU Weight", "TPU Weight" });

                    // 2. Table Rows (Sorted by Station)
                    var sortedStations = stationData.Keys.OrderBy(k => k).ToList();
                    foreach (var station in sortedStations)
                    {
                        var val = stationData[station];
                        resultsForSheet.Add(new List<object> { station, val.pu, val.tpu });
                    }

                    // 3. Spacing
                    resultsForSheet.Add(new List<object> { "", "", "" }); // Empty row
                    resultsForSheet.Add(new List<object> { "--- PARAMETERS ---", "", "" });

                    // 4. Params
                    resultsForSheet.AddRange(miscData);

                    progress?.Report($"Merged {stationData.Count} stations with PU/TPU data.");
                }

                // 7. Upload all collected data to the specific Machine Tab
                var uploadStartTime = DateTime.Now;
                progress?.Report($"Uploading results to sheet '{machineName}'...");
                Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Starting Google Sheets upload...");

                if (debugEnabled)
                {
                    progress?.Report($"[GOOGLE SHEETS] Starting upload...");
                    progress?.Report($"  Rows to upload: {resultsForSheet.Count - 1}");
                    progress?.Report($"  Spreadsheet: {spreadsheetName} ({spreadsheetId})");
                    progress?.Report($"  Sheet tab: {machineName}");
                }

                bool uploadSuccess;
                try
                {
                    // Remove header row from local list before uploading
                    // (Header is added by EnsureSheetExistsAsync when creating new sheet)
                    if (resultsForSheet.Count > 1)
                    {
                        resultsForSheet.RemoveAt(0); // Remove header row
                        uploadSuccess = await _googleSheetsService.AppendDataAsync(spreadsheetId, $"{machineName}!A1", resultsForSheet);
                    }
                    else
                    {
                        progress?.Report("No results to upload.");
                        uploadSuccess = false;
                    }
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
                    string resultMsg = $"Success! Processed {imageFiles.Length} images: {successCount} succeeded, {failureCount} failed. Uploaded to '{machineName}' tab in '{spreadsheetName}'.";
                    progress?.Report(resultMsg);
                    Debug.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {resultMsg}");

                    if (debugEnabled)
                    {
                        progress?.Report($"[GOOGLE SHEETS] Upload successful!");
                        progress?.Report($"  Upload time: {uploadElapsedTotal.TotalSeconds:F2}s");
                        progress?.Report($"  Folder: readings/");
                        progress?.Report($"  Spreadsheet: {spreadsheetName}");
                        progress?.Report($"  Tab: {machineName}");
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
