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
    /// Comprehensive test class to verify correct Chutes LLM API usage.
    /// Tests different model formats to find the correct one.
    ///
    /// Based on documentation:
    /// - https://chutes.ai/docs/examples/llm-chat
    /// - https://docs.litellm.ai/docs/providers/chutes
    ///
    /// KEY FINDINGS:
    /// 1. Base URL: https://llm.chutes.ai/v1/chat/completions (centralized gateway)
    /// 2. Alternative: https://{username}-{chute-name}.chutes.ai/v1/chat/completions (deployment-specific)
    /// 3. Model format: Just the model name (e.g., "moonshotai/Kimi-K2.5-TEE")
    ///    OR with "chutes/" prefix for LiteLLM compatibility
    /// </summary>
    public class ChutesLlmTest
    {
        private const string ChutesLlmBaseUrl = "https://llm.chutes.ai/v1/chat/completions";

        /// <summary>
        /// Test chat completion with a specific model format.
        /// </summary>
        public async Task<TestResult> TestChatCompletionAsync(string apiKey, string prompt, string model, string? testDescription = null)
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

            var result = new TestResult
            {
                Description = testDescription ?? model,
                Model = model,
                Url = ChutesLlmBaseUrl,
                Payload = jsonPayload
            };

            try
            {
                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(ChutesLlmBaseUrl, content);

                result.StatusCode = (int)response.StatusCode;
                result.StatusDescription = response.StatusCode.ToString();

                var responseBody = await response.Content.ReadAsStringAsync();
                result.ResponseBody = responseBody;

                if (!response.IsSuccessStatusCode)
                {
                    result.Success = false;
                    result.ErrorMessage = $"HTTP {response.StatusCode}: {responseBody}";
                }
                else
                {
                    using var jsonDoc = JsonDocument.Parse(responseBody);
                    var choices = jsonDoc.RootElement.GetProperty("choices");
                    if (choices.GetArrayLength() > 0)
                    {
                        var message = choices[0].GetProperty("message");
                        var text = message.GetProperty("content").GetString();
                        result.Success = true;
                        result.ResponseContent = text?.Trim() ?? "Empty response";
                    }
                    else
                    {
                        result.Success = false;
                        result.ErrorMessage = "No choices in response";
                    }
                }
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = $"Exception: {ex.GetType().Name} - {ex.Message}";
            }

            return result;
        }

        /// <summary>
        /// Test multiple model formats to find which one works.
        /// </summary>
        public async Task<string> TestAllModelFormatsAsync(string apiKey, string modelName, string prompt = "Tell me about yourself")
        {
            var results = new StringBuilder();
            results.AppendLine("=== Chutes LLM API Model Format Tests ===");
            results.AppendLine($"Base Model: {modelName}");
            results.AppendLine($"API Key (first 8 chars): {apiKey[..Math.Min(8, apiKey.Length)]}...");
            results.AppendLine();

            // Test 1: Direct model name (no prefix)
            results.AppendLine("--- Test 1: Direct model name ---");
            var test1 = await TestChatCompletionAsync(apiKey, prompt, modelName, "Direct model name (no prefix)");
            results.AppendLine(FormatTestResult(test1));
            results.AppendLine();

            // Test 2: With chutes/ prefix
            results.AppendLine("--- Test 2: With 'chutes/' prefix ---");
            var test2 = await TestChatCompletionAsync(apiKey, prompt, $"chutes/{modelName}", "With chutes/ prefix");
            results.AppendLine(FormatTestResult(test2));
            results.AppendLine();

            // Test 3: Using just the model part (after last slash)
            results.AppendLine("--- Test 3: Just model name (after slash) ---");
            var lastSlashIndex = modelName.LastIndexOf('/');
            var shortModelName = lastSlashIndex > 0 ? modelName.Substring(lastSlashIndex + 1) : modelName;
            var test3 = await TestChatCompletionAsync(apiKey, prompt, shortModelName, "Just model name (no provider)");
            results.AppendLine(FormatTestResult(test3));
            results.AppendLine();

            // Summary
            results.AppendLine("=== SUMMARY ===");
            int successCount = 0;
            if (test1.Success) { successCount++; results.AppendLine("✓ Test 1 PASSED"); } else { results.AppendLine("✗ Test 1 FAILED"); }
            if (test2.Success) { successCount++; results.AppendLine("✓ Test 2 PASSED"); } else { results.AppendLine("✗ Test 2 FAILED"); }
            if (test3.Success) { successCount++; results.AppendLine("✓ Test 3 PASSED"); } else { results.AppendLine("✗ Test 3 FAILED"); }
            results.AppendLine();
            results.AppendLine($"Success: {successCount}/3");

            return results.ToString();
        }

        /// <summary>
        /// Format a test result for display.
        /// </summary>
        private string FormatTestResult(TestResult result)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Description: {result.Description}");
            sb.AppendLine($"Model: {result.Model}");
            sb.AppendLine($"URL: {result.Url}");
            sb.AppendLine($"Status: {result.StatusCode} {result.StatusDescription}");
            sb.AppendLine($"Success: {(result.Success ? "YES" : "NO")}");

            if (result.Success)
            {
                sb.AppendLine($"Response: {result.ResponseContent}");
            }
            else
            {
                sb.AppendLine($"Error: {result.ErrorMessage}");
                sb.AppendLine($"Response Body: {result.ResponseBody}");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Test result container.
        /// </summary>
        public class TestResult
        {
            public string Description { get; set; } = string.Empty;
            public string Model { get; set; } = string.Empty;
            public string Url { get; set; } = string.Empty;
            public string Payload { get; set; } = string.Empty;
            public int StatusCode { get; set; }
            public string StatusDescription { get; set; } = string.Empty;
            public bool Success { get; set; }
            public string? ResponseContent { get; set; }
            public string? ErrorMessage { get; set; }
            public string? ResponseBody { get; set; }
        }

        /// <summary>
        /// Quick test method for debugging.
        /// Usage:
        ///   var test = new ChutesLlmTest();
        ///   var result = await test.QuickTest("your-api-key", "moonshotai/Kimi-K2.5-TEE");
        ///   Console.WriteLine(result);
        /// </summary>
        public async Task<string> QuickTest(string apiKey, string model)
        {
            Debug.WriteLine($"[ChutesLlmTest] Starting quick test for model: {model}");

            var result = await TestChatCompletionAsync(
                apiKey,
                "Hello, can you hear me? Please respond with 'Yes, I can hear you.'",
                model,
                "Quick connection test"
            );

            var output = new StringBuilder();
            output.AppendLine("=== Chutes LLM Quick Test ===");
            output.AppendLine($"Model: {model}");
            output.AppendLine($"URL: {result.Url}");
            output.AppendLine($"Status: {result.StatusCode} {result.StatusDescription}");
            output.AppendLine($"Success: {result.Success}");

            if (result.Success)
            {
                output.AppendLine($"Response: {result.ResponseContent}");
            }
            else
            {
                output.AppendLine($"Error: {result.ErrorMessage}");
                output.AppendLine();
                output.AppendLine("Request Payload:");
                output.AppendLine(result.Payload);
                output.AppendLine();
                output.AppendLine("Response Body:");
                output.AppendLine(result.ResponseBody);
            }

            return output.ToString();
        }
    }
}
