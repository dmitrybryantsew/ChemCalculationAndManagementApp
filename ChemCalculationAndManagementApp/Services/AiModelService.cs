using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace ChemCalculationAndManagementApp.Services
{
    public class AiModel
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        // Display property that falls back to Id if Name is null/empty
        public string DisplayName => string.IsNullOrEmpty(Name) ? Id : Name;
    }

    // Helper wrapper for OpenAI-style responses
    public class ModelListResponse
    {
        [JsonPropertyName("data")]
        public List<AiModel> Data { get; set; }
    }

    // Helper class for Chutes.ai JSON deserialization
    public class ChuteItem
    {
        [JsonPropertyName("name")]
        public string name { get; set; }

        [JsonPropertyName("slug")]
        public string slug { get; set; }
    }

    public class AiModelService
    {
        private readonly HttpClient _httpClient;
        private readonly SettingsService _settingsService;

        // Updated International Model IDs for Z.AI
        private readonly List<AiModel> _fallbackZaiModels = new()
        {
            new AiModel { Id = "glm-4.7", Name = "GLM-4.7 (Latest Flagship)" },
            new AiModel { Id = "glm-4.6v", Name = "GLM-4.6V (Vision SOTA)" }, // Use 4.6V, not 4V
            new AiModel { Id = "glm-4-plus", Name = "GLM-4 Plus" },
            new AiModel { Id = "glm-4-flash", Name = "GLM-4 Flash (Fast/Cheap)" },
            new AiModel { Id = "glm-4-air", Name = "GLM-4 Air" }
        };

        private readonly List<AiModel> _fallbackOpenRouterModels = new()
        {
            new AiModel { Id = "google/gemini-2.0-flash-lite-preview-02-05:free", Name = "Gemini 2.0 Flash Lite (Free)" },
            new AiModel { Id = "google/gemini-2.0-pro-exp-02-05:free", Name = "Gemini 2.0 Pro (Free)" },
            new AiModel { Id = "qwen/qwen2.5-vl-32b-instruct:free", Name = "Qwen 2.5 VL (Free)" },
            new AiModel { Id = "deepseek/deepseek-r1:free", Name = "DeepSeek R1 (Free)" }
        };

        // Fallback models for Chutes.ai (decentralized models)
        private readonly List<AiModel> _fallbackChutesModels = new()
        {
            new AiModel { Id = "unsloth/Llama-3.2-11B-Vision-Instruct", Name = "Llama 3.2 11B Vision (Chemical/Vision)" },
            new AiModel { Id = "Qwen/Qwen2-VL-72B-Instruct", Name = "Qwen 2 VL 72B (Vision SOTA)" },
            new AiModel { Id = "meta-llama/Meta-Llama-3.1-70B-Instruct", Name = "Llama 3.1 70B (Text Only)" }
        };

        public AiModelService(SettingsService settingsService)
        {
            _httpClient = new HttpClient();
            _settingsService = settingsService;
        }

        public async Task<List<AiModel>> GetModelsAsync()
        {
            string provider = _settingsService.AiProvider; // "OpenRouter", "ZAI", or "Chutes"

            try
            {
                if (provider == "ZAI")
                {
                    return await FetchZaiModels() ?? _fallbackZaiModels;
                }
                else if (provider == "Chutes")
                {
                    return await FetchChutesModels() ?? _fallbackChutesModels;
                }
                else
                {
                    return await FetchOpenRouterModels() ?? _fallbackOpenRouterModels;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error fetching models: {ex.Message}");
                // Return appropriate fallback on error
                if (provider == "ZAI")
                {
                    return _fallbackZaiModels;
                }
                else if (provider == "Chutes")
                {
                    return _fallbackChutesModels;
                }
                else
                {
                    return _fallbackOpenRouterModels;
                }
            }
        }

        private async Task<List<AiModel>> FetchZaiModels()
        {
            var apiKey = _settingsService.ZaiApiKey;
            if (string.IsNullOrEmpty(apiKey)) return null;

            // Determine URL based on mode
            string baseUrl = _settingsService.ZaiSubscriptionMode
                ? "https://api.z.ai/api/coding/paas/v4/models"
                : "https://api.z.ai/api/paas/v4/models";

            var request = new HttpRequestMessage(HttpMethod.Get, baseUrl);
            request.Headers.Add("Authorization", $"Bearer {apiKey}");

            var response = await _httpClient.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<ModelListResponse>();
                return result?.Data;
            }
            return null;
        }

        private async Task<List<AiModel>> FetchOpenRouterModels()
        {
            var response = await _httpClient.GetAsync("https://openrouter.ai/api/v1/models");
            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<ModelListResponse>();
                // Filter OpenRouter list to prevent 1000+ items (optional logic here)
                // For now, return the top 20 or specific ones, or just all of them.
                // Let's just return the result if it's reasonable, or stick to fallback for safety
                // because OpenRouter returns HUNDREDS of models which might lag the UI.

                // Let's return the API list but maybe we want to sort/filter it later.
                // For simplicity now, let's return the API data.
                return result?.Data;
            }
            return null;
        }

        private async Task<List<AiModel>> FetchChutesModels()
        {
            var apiKey = _settingsService.ChutesApiKey;
            if (string.IsNullOrEmpty(apiKey))
            {
                System.Diagnostics.Debug.WriteLine("[Chutes] No API key provided, using fallback models");
                return null;
            }

            try
            {
                // Chutes uses a specific /chutes/ endpoint to list deployments (not /v1/models)
                var request = new HttpRequestMessage(HttpMethod.Get, "https://api.chutes.ai/chutes/?include_public=true&limit=100");
                request.Headers.Add("Authorization", $"Bearer {apiKey}");

                var response = await _httpClient.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    // Parse the specific Chutes response structure (array of ChuteItem objects)
                    var rawData = await response.Content.ReadFromJsonAsync<List<ChuteItem>>();
                    if (rawData != null && rawData.Count > 0)
                    {
                        System.Diagnostics.Debug.WriteLine($"[Chutes] Successfully fetched {rawData.Count} models");

                        // Map ChuteItem objects to AiModel objects
                        return rawData.Select(c => new AiModel
                        {
                            Id = c.slug, // e.g., "unsloth/Llama-3.2-11B-Vision-Instruct"
                            Name = c.name // Display name from Chutes API
                        }).ToList();
                    }
                }

                System.Diagnostics.Debug.WriteLine($"[Chutes] API returned {response.StatusCode}, using fallback models");
                return null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Chutes] Error fetching models: {ex.Message}, using fallback models");
                return null;
            }
        }
    }
}
