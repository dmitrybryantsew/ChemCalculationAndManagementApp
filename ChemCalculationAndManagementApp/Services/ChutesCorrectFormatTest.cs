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
    /// Test class to verify the correct Chutes API format.
    ///
    /// KEY FINDING: When using the centralized llm.chutes.ai endpoint,
    /// the model name should be used DIRECTLY without the 'chutes/' prefix.
    ///
    /// The 'chutes/' prefix is only for LiteLLM proxy server usage.
    ///
    /// Reference: https://docs.litellm.ai/docs/providers/chutes
    /// </summary>
    public class ChutesCorrectFormatTest
    {
        private const string ChutesLlmBaseUrl = "https://llm.chutes.ai/v1/chat/completions";

        public async Task<string> TestDirectModelName(string apiKey, string modelName)
        {
            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.Clear();
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            // Test with direct model name (no chutes/ prefix)
            var requestPayload = new
            {
                model = modelName,  // Direct name, e.g. "meta-llama/Llama-3.1-70B-Instruct"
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

            var output = new StringBuilder();
            output.AppendLine("=== Chutes LLM API Test (Direct Model Name) ===");
            output.AppendLine($"URL: {ChutesLlmBaseUrl}");
            output.AppendLine($"Model: {modelName}");
            output.AppendLine($"Payload: {jsonPayload}");
            output.AppendLine();

            try
            {
                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(ChutesLlmBaseUrl, content);

                output.AppendLine($"Status: {(int)response.StatusCode} {response.StatusCode}");

                var responseBody = await response.Content.ReadAsStringAsync();
                output.AppendLine($"Response Body: {responseBody}");

                if (!response.IsSuccessStatusCode)
                {
                    output.AppendLine();
                    output.AppendLine("TEST FAILED!");
                    return output.ToString();
                }

                using var jsonDoc = JsonDocument.Parse(responseBody);
                var choices = jsonDoc.RootElement.GetProperty("choices");
                if (choices.GetArrayLength() > 0)
                {
                    var message = choices[0].GetProperty("message");
                    var text = message.GetProperty("content").GetString();
                    output.AppendLine();
                    output.AppendLine("=== SUCCESS ===");
                    output.AppendLine($"Response: {text?.Trim()}");
                    output.AppendLine();
                    output.AppendLine("The correct format is:");
                    output.AppendLine($"  URL: {ChutesLlmBaseUrl}");
                    output.AppendLine($"  Model: {modelName} (NO 'chutes/' prefix!)");
                }
            }
            catch (Exception ex)
            {
                output.AppendLine();
                output.AppendLine($"EXCEPTION: {ex.GetType().Name} - {ex.Message}");
                output.AppendLine($"Stack: {ex.StackTrace}");
            }

            return output.ToString();
        }

        /// <summary>
        /// Test the incorrect format (with chutes/ prefix) to confirm it fails.
        /// </summary>
        public async Task<string> TestWithChutesPrefix(string apiKey, string modelName)
        {
            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.Clear();
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            // Test with chutes/ prefix (INCORRECT for direct API calls)
            var requestPayload = new
            {
                model = $"chutes/{modelName}",
                messages = new[]
                {
                    new { role = "user", content = "Hello!" }
                },
                max_tokens = 100
            };

            var serializerOptions = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            };
            string jsonPayload = JsonSerializer.Serialize(requestPayload, serializerOptions);

            var output = new StringBuilder();
            output.AppendLine("=== Chutes LLM API Test (With chutes/ prefix) ===");
            output.AppendLine($"URL: {ChutesLlmBaseUrl}");
            output.AppendLine($"Model: chutes/{modelName}");
            output.AppendLine();

            try
            {
                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(ChutesLlmBaseUrl, content);

                output.AppendLine($"Status: {(int)response.StatusCode} {response.StatusCode}");

                var responseBody = await response.Content.ReadAsStringAsync();
                output.AppendLine($"Response Body: {responseBody}");

                if (!response.IsSuccessStatusCode)
                {
                    output.AppendLine();
                    output.AppendLine("As expected, using 'chutes/' prefix causes an error.");
                }
            }
            catch (Exception ex)
            {
                output.AppendLine($"EXCEPTION: {ex.GetType().Name} - {ex.Message}");
            }

            return output.ToString();
        }

        /// <summary>
        /// Run both tests and compare results.
        /// </summary>
        public async Task<string> RunComparisonTestAsync(string apiKey, string modelName)
        {
            var results = new StringBuilder();
            results.AppendLine("========================================================");
            results.AppendLine("CHUTES API FORMAT COMPARISON TEST");
            results.AppendLine("========================================================");
            results.AppendLine();

            results.AppendLine("TEST 1: Direct model name (NO prefix)");
            results.AppendLine("--------------------------------------");
            var test1 = await TestDirectModelName(apiKey, modelName);
            results.AppendLine(test1);
            results.AppendLine();

            results.AppendLine();
            results.AppendLine("TEST 2: With 'chutes/' prefix");
            results.AppendLine("-----------------------------");
            var test2 = await TestWithChutesPrefix(apiKey, modelName);
            results.AppendLine(test2);
            results.AppendLine();

            results.AppendLine("========================================================");
            results.AppendLine("CONCLUSION");
            results.AppendLine("========================================================");
            results.AppendLine();
            results.AppendLine("If TEST 1 succeeds and TEST 2 fails, the correct format");
            results.AppendLine("is to use the model name DIRECTLY without 'chutes/' prefix");
            results.AppendLine("when calling the llm.chutes.ai endpoint.");
            results.AppendLine();

            return results.ToString();
        }
    }
}
