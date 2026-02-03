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
        // Chutes LLM API endpoint (OpenAI-compatible)
        // Reference: https://chutes.ai/docs/examples/llm-chat
        // https://docs.litellm.ai/docs/providers/chutes
        // The correct format is https://llm.chutes.ai/v1/chat/completions
        // NOT https://api.chutes.ai/chutes/{UUID}/v1/chat/completions
        private const string ChutesLlmApiUrl = "https://llm.chutes.ai/v1/chat/completions";

        public OpenRouterService(HttpClient httpClient, SettingsService settings)
        {
            _httpClient = httpClient; // Use the injected client (which has SSL bypass)
            _settingsService = settings;
            // API key and headers are set dynamically in methods (AnalyzeImageAsync/GenerateTextAsync)
        }

        public async Task<string> AnalyzeImageAsync(string provider, string apiKey, string model, string prompt, string imageUrl)
        {
            // 1. Determine URL and Model Name
            string targetUrl = OpenRouterApiUrl; // Default
            string actualModelName = model;      // Default

            if (provider == "ZAI")
            {
                // Switch URL based on Subscription Mode setting
                targetUrl = _settingsService.ZaiSubscriptionMode ? ZaiCodingUrl : ZaiStandardUrl;
            }
            else if (provider == "Chutes")
            {
                // Parse the "UUID|Name" format we created in AiModelService
                // For Chutes, we use the llm.chutes.ai endpoint (not api.chutes.ai/chutes/{UUID})
                // The model is specified in the payload, not the URL path
                if (model.Contains("|"))
                {
                    var parts = model.Split('|');
                    // parts[0] is the UUID (not used in URL anymore)
                    // parts[1] is the actual model name (e.g., "moonshotai/Kimi-K2.5-TEE")
                    // Use the model name directly - NO prefix needed for llm.chutes.ai
                    // The 'chutes/' prefix is only for LiteLLM proxy server, not direct API calls
                    actualModelName = parts[1];
                }

                // Use the LLM API endpoint (OpenAI-compatible)
                targetUrl = ChutesLlmApiUrl;
            }

            // 2. Prepare Headers (Dynamic)
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            // OpenRouter specific headers (ignored by ZAI and Chutes)
            if (provider == "OpenRouter")
            {
                _httpClient.DefaultRequestHeaders.Add("HTTP-Referer", "http://localhost/maui");
            }

            // 3. Prepare Payload (Use actualModelName)
            // Z.AI (GLM-4V) uses the exact same OpenAI Vision format
            var requestPayload = new ChatRequest
            {
                Model = actualModelName,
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
            // 1. Determine URL and Model Name
            string targetUrl = OpenRouterApiUrl;
            string actualModelName = model;

            if (provider == "ZAI")
            {
                // Switch URL based on Subscription Mode setting
                targetUrl = _settingsService.ZaiSubscriptionMode ? ZaiCodingUrl : ZaiStandardUrl;
            }
            else if (provider == "Chutes")
            {
                // Parse the "UUID|Name" format we created in AiModelService
                // For Chutes, we use the llm.chutes.ai endpoint (not api.chutes.ai/chutes/{UUID})
                // The model is specified in the payload, not the URL path
                if (model.Contains("|"))
                {
                    var parts = model.Split('|');
                    // parts[0] is the UUID (not used in URL anymore)
                    // parts[1] is the actual model name (e.g., "moonshotai/Kimi-K2.5-TEE")
                    // Use the model name directly - NO prefix needed for llm.chutes.ai
                    // The 'chutes/' prefix is only for LiteLLM proxy server, not direct API calls
                    actualModelName = parts[1];
                }

                // Use the LLM API endpoint (OpenAI-compatible)
                targetUrl = ChutesLlmApiUrl;
            }

            // 2. Prepare Headers (Dynamic)
            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            // OpenRouter specific headers (ignored by ZAI and Chutes)
            if (provider == "OpenRouter")
            {
                _httpClient.DefaultRequestHeaders.Add("HTTP-Referer", "http://localhost/maui");
            }

            // 3. Prepare Payload (Use actualModelName)
            var requestPayload = new ChatRequest
            {
                Model = actualModelName,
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