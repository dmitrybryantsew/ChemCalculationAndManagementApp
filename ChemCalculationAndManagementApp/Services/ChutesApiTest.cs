using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services
{
    /// <summary>
    /// Simple test class to verify correct Chutes API usage.
    /// Based on research from:
    /// - https://chutes.ai/docs/examples/llm-chat
    /// - https://docs.litellm.ai/docs/providers/chutes
    ///
    /// KEY FINDING: The correct URL is https://llm.chutes.ai/v1/chat/completions
    /// NOT https://api.chutes.ai/chutes/{UUID}/v1/chat/completions
    /// </summary>
    public class ChutesApiTest
    {
        private const string ChutesLlmUrl = "https://llm.chutes.ai/v1/chat/completions";

        /// <summary>
        /// Test the correct Chutes API format.
        /// Usage:
        ///   var test = new ChutesApiTest();
        ///   var result = await test.TestChatCompletionAsync("your-api-key", "Tell me about yourself");
        /// </summary>
        public async Task<string> TestChatCompletionAsync(string apiKey, string prompt, string model = "chutes/moonshotai/Kimi-K2.5-TEE")
        {
            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.Clear();
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var requestPayload = new
            {
                model = model,
                messages = new[]
                {
                    new { role = "user", content = prompt }
                },
                max_tokens = 2000
            };

            var serializerOptions = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            };
            string jsonPayload = JsonSerializer.Serialize(requestPayload, serializerOptions);
            Debug.WriteLine($"[Chutes Test] URL: {ChutesLlmUrl} | Payload: {jsonPayload}");

            var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

            try
            {
                var response = await httpClient.PostAsync(ChutesLlmUrl, content);

                Debug.WriteLine($"[Chutes Test] Status: {response.StatusCode}");

                if (!response.IsSuccessStatusCode)
                {
                    var errorBody = await response.Content.ReadAsStringAsync();
                    Debug.WriteLine($"[Chutes Test] Error: {errorBody}");
                    return $"Error: {response.StatusCode} - {errorBody}";
                }

                var responseJson = await response.Content.ReadAsStringAsync();
                Debug.WriteLine($"[Chutes Test] Response: {responseJson}");

                using var jsonDoc = JsonDocument.Parse(responseJson);
                var choices = jsonDoc.RootElement.GetProperty("choices");
                if (choices.GetArrayLength() > 0)
                {
                    var message = choices[0].GetProperty("message");
                    var text = message.GetProperty("content").GetString();
                    return text?.Trim() ?? "Empty response";
                }

                return "No choices in response";
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Chutes Test] Exception: {ex.Message}");
                return $"Exception: {ex.Message}";
            }
        }

        /// <summary>
        /// Test with different model formats to find what works.
        /// </summary>
        public async Task<string> TestModelFormatsAsync(string apiKey, string prompt)
        {
            var results = new StringBuilder();

            // Test 1: Using model name directly (from AiModelService response)
            results.AppendLine("=== Test 1: Direct model name ===");
            var test1 = await TestChatCompletionAsync(apiKey, prompt, "moonshotai/Kimi-K2.5-TEE");
            results.AppendLine(test1);
            results.AppendLine();

            // Test 2: Using chutes/ prefix
            results.AppendLine("=== Test 2: With chutes/ prefix ===");
            var test2 = await TestChatCompletionAsync(apiKey, prompt, "chutes/moonshotai/Kimi-K2.5-TEE");
            results.AppendLine(test2);
            results.AppendLine();

            // Test 3: Using full provider/model format
            results.AppendLine("=== Test 3: Full provider/model format ===");
            var test3 = await TestChatCompletionAsync(apiKey, prompt, "chutes/moonshotai/Kimi-K2.5-TEE");
            results.AppendLine(test3);

            return results.ToString();
        }
    }
}
