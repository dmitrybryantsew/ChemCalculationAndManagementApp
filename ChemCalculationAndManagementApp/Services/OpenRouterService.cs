using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text; // Required for StringContent
using System.Text.Json;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services
{
    public class OpenRouterService
    {
        private readonly HttpClient _httpClient;
        private readonly SettingsService _settingsService;
        private const string OpenRouterApiUrl = "https://openrouter.ai/api/v1/chat/completions";
        // Z.AI Endpoints - Standard (Pay-As-You-Go) and Coding (Subscription)
        private const string ZaiStandardUrl = "https://api.z.ai/api/paas/v4/chat/completions";
        private const string ZaiCodingUrl = "https://api.z.ai/api/coding/paas/v4/chat/completions";
        private const string ChutesBaseUrlTemplate = "https://{0}.chutes.ai/v1/chat/completions";

        public OpenRouterService(string apiKey, SettingsService settings, string refererUrl = "http://localhost/maui")
        {
            _httpClient = new HttpClient();
            _settingsService = settings;
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            _httpClient.DefaultRequestHeaders.Add("HTTP-Referer", refererUrl);
        }

        public async Task<string> AnalyzeImageAsync(string provider, string apiKey, string model, string prompt, string imageUrl)
        {
            // 1. Determine URL based on Provider and Subscription Mode
            string targetUrl = OpenRouterApiUrl; // Default

            if (provider == "ZAI")
            {
                // Switch URL based on Subscription Mode setting
                targetUrl = _settingsService.ZaiSubscriptionMode ? ZaiCodingUrl : ZaiStandardUrl;
            }
            else if (provider == "Chutes")
            {
                // Chutes uses model-specific subdomains: https://{model-slug}.chutes.ai
                // Convert model ID to URL-friendly format
                string modelSlug = model.Replace("/", "-");
                targetUrl = string.Format(ChutesBaseUrlTemplate, modelSlug);
            }

            // 2. Prepare Headers (Dynamic)
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            // OpenRouter specific headers (ignored by ZAI and Chutes)
            if (provider == "OpenRouter")
            {
                _httpClient.DefaultRequestHeaders.Add("HTTP-Referer", "http://localhost/maui");
            }

            // 3. Prepare Payload
            // Z.AI (GLM-4V) uses the exact same OpenAI Vision format
            var requestPayload = new ChatRequest
            {
                Model = model,
                Messages = new List<ChatMessage>
                {
                    new ChatMessage
                    {
                        Content = new List<VisionContentPart>
                        {
                            new TextContentPart(prompt),
                            new ImageUrlContentPart(imageUrl)
                        }
                    }
                },
                MaxTokens = 2000
            };

            return await SendRequestAsync(targetUrl, requestPayload);
        }

        // Legacy method for backward compatibility (uses OpenRouter default)
        public async Task<string> AnalyzeImageAsync(string model, string prompt, string imageUrl)
        {
            return await AnalyzeImageAsync("OpenRouter", "OPENROUTER_API_KEY_REMOVED", model, prompt, imageUrl);
        }

        private async Task<string> SendRequestAsync(string url, ChatRequest requestPayload)
        {
            HttpResponseMessage response = null; // Declare response outside the try block
            try
            {
                var serializerOptions = new JsonSerializerOptions
                {
                    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
                };
                string jsonPayload = JsonSerializer.Serialize(requestPayload, serializerOptions);
                Debug.WriteLine($"[AI Request] URL: {url} | Payload: {jsonPayload}");

                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                response = await _httpClient.PostAsync(url, content); // Assign to the outer response

                // --- THIS IS THE FIX ---
                // We check for success *after* the request, but if it fails, the catch block will handle it.
                if (!response.IsSuccessStatusCode)
                {
                    // This will throw an exception that the catch block below will handle.
                    // This makes our logging logic cleaner.
                    response.EnsureSuccessStatusCode();
                }
                // --- END OF FIX ---

                ChatResponse chatResponse = await response.Content.ReadFromJsonAsync<ChatResponse>();

                if (chatResponse?.Choices?.Count > 0)
                {
                    return chatResponse.Choices[0].Message.Content.Trim();
                }

                return "Error: Received an empty response from the API.";
            }
            catch (HttpRequestException httpEx)
            {
                // Now, if an exception occurs, we can safely check if the 'response' object exists
                string errorContent = response != null ? await response.Content.ReadAsStringAsync() : "No response body.";
                Debug.WriteLine($"[HTTP Error] {httpEx.StatusCode}: {httpEx.Message}\nResponse Body: {errorContent}");
                return $"Error: Could not connect to the API. {httpEx.Message}";
            }
            catch (JsonException jsonEx)
            {
                Debug.WriteLine($"[JSON Error] {jsonEx.Message}");
                return $"Error: Could not parse the API response. {jsonEx.Message}";
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Generic Error] {ex.Message}");
                return $"An unexpected error occurred: {ex.Message}";
            }
        }

        public async Task<string> GenerateTextAsync(string provider, string apiKey, string model, string prompt)
        {
            // 1. Determine URL based on Provider and Subscription Mode
            string targetUrl = OpenRouterApiUrl; // Default

            if (provider == "ZAI")
            {
                // Switch URL based on Subscription Mode setting
                targetUrl = _settingsService.ZaiSubscriptionMode ? ZaiCodingUrl : ZaiStandardUrl;
            }
            else if (provider == "Chutes")
            {
                // Chutes uses model-specific subdomains: https://{model-slug}.chutes.ai
                // Convert model ID to URL-friendly format
                string modelSlug = model.Replace("/", "-");
                targetUrl = string.Format(ChutesBaseUrlTemplate, modelSlug);
            }

            // 2. Prepare Headers (Dynamic)
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            // OpenRouter specific headers (ignored by ZAI and Chutes)
            if (provider == "OpenRouter")
            {
                _httpClient.DefaultRequestHeaders.Add("HTTP-Referer", "http://localhost/maui");
            }

            // 3. Prepare Payload for text-only request
            var requestPayload = new ChatRequest
            {
                Model = model,
                Messages = new List<ChatMessage>
                {
                    new ChatMessage { Content = prompt }
                },
                MaxTokens = 2000
            };

            return await SendRequestAsync(targetUrl, requestPayload);
        }

        // Legacy method for backward compatibility (text-only with OpenRouter default)
        public async Task<string> GenerateTextAsync(string model, string prompt)
        {
            return await GenerateTextAsync("OpenRouter", "OPENROUTER_API_KEY_REMOVED", model, prompt);
        }
    }
}