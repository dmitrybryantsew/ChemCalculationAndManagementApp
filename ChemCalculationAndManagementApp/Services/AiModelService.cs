using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace ChemCalculationAndManagementApp.Services
{
    public class AiModel
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } // Some APIs might not return this, we fallback to Id
    }

    // Helper wrapper for OpenAI-style responses
    public class ModelListResponse
    {
        [JsonPropertyName("data")]
        public List<AiModel> Data { get; set; }
    }

    public class AiModelService
    {
        private readonly HttpClient _httpClient;
        private readonly SettingsService _settingsService;

        // Hardcoded fallbacks in case APIs fail
        private readonly List<AiModel> _fallbackZaiModels = new()
        {
            new AiModel { Id = "glm-4-plus", Name = "GLM-4 Plus (Flagship)" },
            new AiModel { Id = "glm-4-0520", Name = "GLM-4 (High Performance)" },
            new AiModel { Id = "glm-4-air", Name = "GLM-4 Air (Fast)" },
            new AiModel { Id = "glm-4-flash", Name = "GLM-4 Flash (Free/Cheap)" },
            new AiModel { Id = "glm-4v", Name = "GLM-4V (Vision)" },
            new AiModel { Id = "glm-4v-plus", Name = "GLM-4V Plus (Vision Flagship)" }
        };

        private readonly List<AiModel> _fallbackOpenRouterModels = new()
        {
            new AiModel { Id = "google/gemini-2.0-flash-lite-preview-02-05:free", Name = "Gemini 2.0 Flash Lite (Free)" },
            new AiModel { Id = "google/gemini-2.0-pro-exp-02-05:free", Name = "Gemini 2.0 Pro (Free)" },
            new AiModel { Id = "qwen/qwen2.5-vl-32b-instruct:free", Name = "Qwen 2.5 VL (Free)" },
            new AiModel { Id = "deepseek/deepseek-r1:free", Name = "DeepSeek R1 (Free)" }
        };

        public AiModelService(SettingsService settingsService)
        {
            _httpClient = new HttpClient();
            _settingsService = settingsService;
        }

        public async Task<List<AiModel>> GetModelsAsync()
        {
            string provider = _settingsService.AiProvider; // "OpenRouter" or "ZAI"

            try
            {
                if (provider == "ZAI")
                {
                    return await FetchZaiModels() ?? _fallbackZaiModels;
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
                return provider == "ZAI" ? _fallbackZaiModels : _fallbackOpenRouterModels;
            }
        }

        private async Task<List<AiModel>> FetchZaiModels()
        {
            var apiKey = _settingsService.ZaiApiKey;
            if (string.IsNullOrEmpty(apiKey)) return null;

            // Use the International Endpoint for Model List
            var request = new HttpRequestMessage(HttpMethod.Get, "https://api.z.ai/api/paas/v4/models");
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
    }
}
