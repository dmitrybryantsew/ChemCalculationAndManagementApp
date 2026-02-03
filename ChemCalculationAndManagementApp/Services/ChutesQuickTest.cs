using System;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services
{
    /// <summary>
    /// Quick test to verify Chutes API works with the correct endpoint.
    /// This is a minimal test to debug the 404 error.
    /// </summary>
    public class ChutesQuickTest
    {
        /// <summary>
        /// Test the Chutes API with minimal configuration.
        /// </summary>
        public static async Task<string> TestChutesApi(string apiKey, string modelName = "moonshotai/Kimi-K2.5-TEE")
        {
            var output = new StringBuilder();
            output.AppendLine("=== CHUTES API QUICK TEST ===");
            output.AppendLine($"Timestamp: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
            output.AppendLine();

            // Use the CORRECT endpoint
            string url = "https://llm.chutes.ai/v1/chat/completions";
            output.AppendLine($"URL: {url}");
            output.AppendLine($"Model: {modelName}");
            output.AppendLine($"API Key (first 8): {apiKey.Substring(0, Math.Min(8, apiKey.Length))}...");
            output.AppendLine();

            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.Clear();
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var requestPayload = new
            {
                model = modelName,
                messages = new[]
                {
                    new { role = "user", content = "Say 'API test successful' if you can read this." }
                },
                max_tokens = 50
            };

            var jsonPayload = JsonSerializer.Serialize(requestPayload);
            output.AppendLine($"Request Payload: {jsonPayload}");
            output.AppendLine();

            try
            {
                Debug.WriteLine($"[ChutesQuickTest] POST to {url}");
                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(url, content);

                output.AppendLine($"Response Status: {(int)response.StatusCode} {response.StatusCode}");

                var responseBody = await response.Content.ReadAsStringAsync();
                output.AppendLine($"Response Body (first 500 chars): {responseBody.Substring(0, Math.Min(500, responseBody.Length))}");
                output.AppendLine();

                if (response.IsSuccessStatusCode)
                {
                    // Try to parse the response
                    try
                    {
                        using var jsonDoc = JsonDocument.Parse(responseBody);
                        if (jsonDoc.RootElement.TryGetProperty("choices", out var choices) &&
                            choices.GetArrayLength() > 0)
                        {
                            var message = choices[0].GetProperty("message");
                            var text = message.GetProperty("content").GetString();
                            output.AppendLine($"✓ SUCCESS: {text?.Trim() ?? "Empty response"}");
                            return output.ToString();
                        }
                    }
                    catch (JsonException jex)
                    {
                        output.AppendLine($"✗ JSON Parse Error: {jex.Message}");
                        return output.ToString();
                    }
                }
                else
                {
                    output.AppendLine($"✗ HTTP ERROR: {(int)response.StatusCode}");
                    output.AppendLine($"Full Response: {responseBody}");

                    // Check for specific error messages
                    if (responseBody.Contains("cord"))
                    {
                        output.AppendLine();
                        output.AppendLine("NOTE: Error says 'cord' - this might be a typo in Chutes API");
                        output.AppendLine("      Expected: 'chute'");
                    }
                    if (responseBody.Contains("No matching"))
                    {
                        output.AppendLine();
                        output.AppendLine("NOTE: 'No matching' suggests the model name or API key is incorrect");
                        output.AppendLine($"      Model used: {modelName}");
                    }

                    return output.ToString();
                }
            }
            catch (HttpRequestException httpEx)
            {
                output.AppendLine($"✗ HTTP Exception: {httpEx.Message}");
                output.AppendLine($"  Status Code: {httpEx.StatusCode}");
            }
            catch (TaskCanceledException tcEx)
            {
                output.AppendLine($"✗ Timeout: {tcEx.Message}");
            }
            catch (Exception ex)
            {
                output.AppendLine($"✗ Exception: {ex.GetType().Name} - {ex.Message}");
                output.AppendLine($"  Stack: {ex.StackTrace}");
            }

            return output.ToString();
        }

        /// <summary>
        /// Test with deployment-specific endpoint format (alternative).
        /// Format: https://{model-slug}.chutes.ai/v1/chat/completions
        /// </summary>
        public static async Task<string> TestDeploymentSpecificEndpoint(string apiKey, string modelName = "moonshotai/Kimi-K2.5-TEE")
        {
            var output = new StringBuilder();
            output.AppendLine("=== CHUTES API DEPLOYMENT-SPECIFIC TEST ===");
            output.AppendLine();

            // Convert model name to slug format
            var modelSlug = modelName.Replace("/", "-");
            string url = $"https://{modelSlug}.chutes.ai/v1/chat/completions";

            output.AppendLine($"URL: {url}");
            output.AppendLine($"Model: {modelName}");
            output.AppendLine($"Model Slug: {modelSlug}");
            output.AppendLine($"API Key (first 8): {apiKey.Substring(0, Math.Min(8, apiKey.Length))}...");
            output.AppendLine();

            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.Clear();
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var requestPayload = new
            {
                model = modelName,
                messages = new[]
                {
                    new { role = "user", content = "Say 'API test successful' if you can read this." }
                },
                max_tokens = 50
            };

            var jsonPayload = JsonSerializer.Serialize(requestPayload);
            output.AppendLine($"Request Payload: {jsonPayload}");
            output.AppendLine();

            try
            {
                Debug.WriteLine($"[ChutesQuickTest] POST to {url}");
                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(url, content);

                output.AppendLine($"Response Status: {(int)response.StatusCode} {response.StatusCode}");

                var responseBody = await response.Content.ReadAsStringAsync();
                output.AppendLine($"Response Body (first 500 chars): {responseBody.Substring(0, Math.Min(500, responseBody.Length))}");

                if (response.IsSuccessStatusCode)
                {
                    output.AppendLine("✓ SUCCESS: Deployment-specific endpoint works!");
                }
                else
                {
                    output.AppendLine($"✗ HTTP ERROR: {(int)response.StatusCode}");
                }
            }
            catch (Exception ex)
            {
                output.AppendLine($"✗ Exception: {ex.GetType().Name} - {ex.Message}");
            }

            return output.ToString();
        }
    }
}
