using System;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services
{
    /// <summary>
    /// Working test class to verify correct Chutes LLM API usage.
    /// This demonstrates the correct way to call the Chutes API.
    ///
    /// CORRECT FORMAT:
    /// - URL: https://llm.chutes.ai/v1/chat/completions
    /// - Model: Direct model name (e.g., "moonshotai/Kimi-K2.5-TEE")
    /// - Authorization: Bearer {api_key}
    ///
    /// Reference: https://chutes.ai/docs/examples/llm-chat
    /// </summary>
    public class ChutesWorkingTest
    {
        private const string ChutesLlmUrl = "https://llm.chutes.ai/v1/chat/completions";

        /// <summary>
        /// Test the Chutes API with the correct format.
        /// </summary>
        /// <param name="apiKey">Your Chutes API key</param>
        /// <param name="modelName">Model name, e.g., "moonshotai/Kimi-K2.5-TEE"</param>
        /// <returns>Test result message</returns>
        public async Task<string> TestChutesApiAsync(string apiKey, string modelName = "moonshotai/Kimi-K2.5-TEE")
        {
            var output = new StringBuilder();
            output.AppendLine("=== CHUTES LLM API TEST ===");
            output.AppendLine();
            output.AppendLine($"URL: {ChutesLlmUrl}");
            output.AppendLine($"Model: {modelName}");
            output.AppendLine($"API Key (first 8): {apiKey.Substring(0, Math.Min(8, apiKey.Length))}...");
            output.AppendLine();

            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.Clear();
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var requestPayload = new
            {
                model = modelName,  // IMPORTANT: Direct model name, no prefix
                messages = new[]
                {
                    new { role = "user", content = "Hello! Please respond with 'I can hear you.' to confirm you're working." }
                },
                max_tokens = 100
            };

            var serializerOptions = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            };
            string jsonPayload = JsonSerializer.Serialize(requestPayload, serializerOptions);

            output.AppendLine("Request Payload:");
            output.AppendLine(jsonPayload);
            output.AppendLine();

            Debug.WriteLine($"[ChutesWorkingTest] Sending request to {ChutesLlmUrl}");

            try
            {
                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(ChutesLlmUrl, content);

                output.AppendLine($"Response Status: {(int)response.StatusCode} {response.StatusCode}");
                output.AppendLine();

                var responseBody = await response.Content.ReadAsStringAsync();
                output.AppendLine("Response Body:");
                output.AppendLine(responseBody);
                output.AppendLine();

                Debug.WriteLine($"[ChutesWorkingTest] Response status: {response.StatusCode}");

                if (!response.IsSuccessStatusCode)
                {
                    output.AppendLine("TEST FAILED!");
                    output.AppendLine($"Error: {responseBody}");
                    return output.ToString();
                }

                // Parse successful response
                using var jsonDoc = JsonDocument.Parse(responseBody);
                var choices = jsonDoc.RootElement.GetProperty("choices");

                if (choices.GetArrayLength() > 0)
                {
                    var message = choices[0].GetProperty("message");
                    var text = message.GetProperty("content").GetString();

                    output.AppendLine("=== SUCCESS ===");
                    output.AppendLine($"AI Response: {text?.Trim()}");
                    output.AppendLine();
                    output.AppendLine("The correct format for Chutes API is:");
                    output.AppendLine("  1. URL: https://llm.chutes.ai/v1/chat/completions");
                    output.AppendLine($"  2. Model: {modelName} (direct name, NO 'chutes/' prefix)");
                    output.AppendLine("  3. Authorization: Bearer YOUR_API_KEY");

                    Debug.WriteLine("[ChutesWorkingTest] Test successful!");
                    return output.ToString();
                }

                output.AppendLine("TEST FAILED: No choices in response");
                return output.ToString();
            }
            catch (HttpRequestException httpEx)
            {
                output.AppendLine($"HTTP ERROR: {httpEx.Message}");
                output.AppendLine($"Status: {httpEx.StatusCode}");
                Debug.WriteLine($"[ChutesWorkingTest] HTTP Error: {httpEx}");
                return output.ToString();
            }
            catch (Exception ex)
            {
                output.AppendLine($"EXCEPTION: {ex.GetType().Name} - {ex.Message}");
                output.AppendLine($"Stack: {ex.StackTrace}");
                Debug.WriteLine($"[ChutesWorkingTest] Exception: {ex}");
                return output.ToString();
            }
        }

        /// <summary>
        /// Test with the model format returned by AiModelService (UUID|Name format).
        /// This simulates what the actual app does.
        /// </summary>
        public async Task<string> TestWithAppModelFormatAsync(string apiKey, string appModelFormat)
        {
            var output = new StringBuilder();
            output.AppendLine("=== CHUTES API TEST (App Model Format) ===");
            output.AppendLine();
            output.AppendLine($"App Model Format: {appModelFormat}");
            output.AppendLine();

            // Parse the "UUID|Name" format
            if (!appModelFormat.Contains("|"))
            {
                output.AppendLine("ERROR: Model format should be 'UUID|ModelName'");
                return output.ToString();
            }

            var parts = appModelFormat.Split('|');
            var uuid = parts[0];
            var modelName = parts[1];

            output.AppendLine($"Parsed UUID: {uuid}");
            output.AppendLine($"Parsed Model Name: {modelName}");
            output.AppendLine();
            output.AppendLine("Note: The UUID is NOT used in the URL for llm.chutes.ai endpoint.");
            output.AppendLine("Only the model name is used in the request payload.");
            output.AppendLine();

            // Now test with just the model name
            return await TestChutesApiAsync(apiKey, modelName);
        }
    }
}
