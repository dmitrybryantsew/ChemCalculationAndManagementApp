using System;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services
{
    /// <summary>
    /// Test class to find the working solution for Chutes API.
    ///
    /// PROBLEM: The current code is getting 404 "No matching cord found!"
    ///   URL being used: https://api.chutes.ai/chutes/{UUID}/v1/chat/completions
    ///
    /// SOLUTION TO TEST: Use the centralized LLM endpoint
    ///   Correct URL: https://llm.chutes.ai/v1/chat/completions
    ///   Model format: Just the model name (e.g., "moonshotai/Kimi-K2.5-TEE")
    ///
    /// Reference: https://chutes.ai/docs/examples/llm-chat
    /// </summary>
    public class ChutesApiSolutionTest
    {
        /// <summary>
        /// Test 1: The correct centralized LLM endpoint (llm.chutes.ai)
        /// This is the documented way to call Chutes LLM API.
        /// </summary>
        public async Task<TestResult> TestCentralizedLlmEndpoint(string apiKey, string modelName)
        {
            var result = new TestResult
            {
                TestName = "Centralized LLM Endpoint",
                Url = "https://llm.chutes.ai/v1/chat/completions",
                Model = modelName
            };

            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.Clear();
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var requestPayload = new
            {
                model = modelName,  // Direct model name, NO prefix
                messages = new[]
                {
                    new { role = "user", content = "Hello! Please respond with 'I can hear you.' to confirm." }
                },
                max_tokens = 100
            };

            var serializerOptions = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            };
            string jsonPayload = JsonSerializer.Serialize(requestPayload, serializerOptions);
            result.Payload = jsonPayload;

            try
            {
                Debug.WriteLine($"[Test1] POST to {result.Url}");
                Debug.WriteLine($"[Test1] Payload: {jsonPayload}");

                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(result.Url, content);

                result.StatusCode = (int)response.StatusCode;
                result.StatusDescription = response.StatusCode.ToString();

                var responseBody = await response.Content.ReadAsStringAsync();
                result.ResponseBody = responseBody;

                Debug.WriteLine($"[Test1] Response: {result.StatusCode} {result.StatusDescription}");
                Debug.WriteLine($"[Test1] Body: {responseBody}");

                if (!response.IsSuccessStatusCode)
                {
                    result.Success = false;
                    result.ErrorMessage = $"HTTP {result.StatusCode}: {responseBody}";
                    return result;
                }

                // Parse successful response
                using var jsonDoc = JsonDocument.Parse(responseBody);
                var choices = jsonDoc.RootElement.GetProperty("choices");

                if (choices.GetArrayLength() > 0)
                {
                    var message = choices[0].GetProperty("message");
                    var text = message.GetProperty("content").GetString();
                    result.Success = true;
                    result.ResponseContent = text?.Trim() ?? "Empty response";
                    Debug.WriteLine($"[Test1] SUCCESS: {result.ResponseContent}");
                }
                else
                {
                    result.Success = false;
                    result.ErrorMessage = "No choices in response";
                }
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = $"{ex.GetType().Name}: {ex.Message}";
                Debug.WriteLine($"[Test1] Exception: {ex.Message}");
            }

            return result;
        }

        /// <summary>
        /// Test 2: Using deployment-specific URL format (alternative approach)
        /// Format: https://{model-slug}.chutes.ai/v1/chat/completions
        /// where model-slug replaces "/" with "-"
        /// </summary>
        public async Task<TestResult> TestDeploymentSpecificEndpoint(string apiKey, string modelName)
        {
            // Convert "moonshotai/Kimi-K2.5-TEE" to "moonshotai-Kimi-K2.5-TEE"
            var modelSlug = modelName.Replace("/", "-");
            var url = $"https://{modelSlug}.chutes.ai/v1/chat/completions";

            var result = new TestResult
            {
                TestName = "Deployment-Specific Endpoint",
                Url = url,
                Model = modelName
            };

            using var httpClient = new HttpClient();
            httpClient.DefaultRequestHeaders.Clear();
            httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var requestPayload = new
            {
                model = modelName,
                messages = new[]
                {
                    new { role = "user", content = "Hello! Please respond with 'I can hear you.' to confirm." }
                },
                max_tokens = 100
            };

            var serializerOptions = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            };
            string jsonPayload = JsonSerializer.Serialize(requestPayload, serializerOptions);
            result.Payload = jsonPayload;

            try
            {
                Debug.WriteLine($"[Test2] POST to {url}");
                Debug.WriteLine($"[Test2] Payload: {jsonPayload}");

                var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                var response = await httpClient.PostAsync(url, content);

                result.StatusCode = (int)response.StatusCode;
                result.StatusDescription = response.StatusCode.ToString();

                var responseBody = await response.Content.ReadAsStringAsync();
                result.ResponseBody = responseBody;

                Debug.WriteLine($"[Test2] Response: {result.StatusCode} {result.StatusDescription}");

                if (!response.IsSuccessStatusCode)
                {
                    result.Success = false;
                    result.ErrorMessage = $"HTTP {result.StatusCode}: {responseBody}";
                    return result;
                }

                using var jsonDoc = JsonDocument.Parse(responseBody);
                var choices = jsonDoc.RootElement.GetProperty("choices");

                if (choices.GetArrayLength() > 0)
                {
                    var message = choices[0].GetProperty("message");
                    var text = message.GetProperty("content").GetString();
                    result.Success = true;
                    result.ResponseContent = text?.Trim() ?? "Empty response";
                    Debug.WriteLine($"[Test2] SUCCESS: {result.ResponseContent}");
                }
                else
                {
                    result.Success = false;
                    result.ErrorMessage = "No choices in response";
                }
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = $"{ex.GetType().Name}: {ex.Message}";
                Debug.WriteLine($"[Test2] Exception: {ex.Message}");
            }

            return result;
        }

        /// <summary>
        /// Run all tests and find which one works.
        /// </summary>
        public async Task<string> FindWorkingSolution(string apiKey, string modelName = "moonshotai/Kimi-K2.5-TEE")
        {
            var output = new StringBuilder();
            output.AppendLine("=== CHUTES API SOLUTION FINDER ===");
            output.AppendLine($"Model: {modelName}");
            output.AppendLine($"API Key (first 8): {apiKey.Substring(0, Math.Min(8, apiKey.Length))}...");
            output.AppendLine();

            // Test 1: Centralized endpoint
            output.AppendLine("─────────────────────────────────────────");
            output.AppendLine("TEST 1: Centralized LLM Endpoint");
            output.AppendLine("─────────────────────────────────────────");
            var test1 = await TestCentralizedLlmEndpoint(apiKey, modelName);
            output.AppendLine(FormatResult(test1));
            output.AppendLine();

            // Test 2: Deployment-specific endpoint
            output.AppendLine("─────────────────────────────────────────");
            output.AppendLine("TEST 2: Deployment-Specific Endpoint");
            output.AppendLine("─────────────────────────────────────────");
            var test2 = await TestDeploymentSpecificEndpoint(apiKey, modelName);
            output.AppendLine(FormatResult(test2));
            output.AppendLine();

            // Summary
            output.AppendLine("─────────────────────────────────────────");
            output.AppendLine("SUMMARY");
            output.AppendLine("─────────────────────────────────────────");
            int successCount = 0;
            if (test1.Success) { successCount++; output.AppendLine("✓ Test 1 (Centralized LLM) PASSED"); } else { output.AppendLine("✗ Test 1 (Centralized LLM) FAILED"); }
            if (test2.Success) { successCount++; output.AppendLine("✓ Test 2 (Deployment-Specific) PASSED"); } else { output.AppendLine("✗ Test 2 (Deployment-Specific) FAILED"); }
            output.AppendLine();
            output.AppendLine($"Success: {successCount}/2");

            if (successCount > 0)
            {
                output.AppendLine();
                output.AppendLine("=== RECOMMENDED SOLUTION ===");
                if (test1.Success)
                {
                    output.AppendLine("Use: https://llm.chutes.ai/v1/chat/completions");
                    output.AppendLine($"Model: {modelName} (direct name, no prefix)");
                }
                else if (test2.Success)
                {
                    output.AppendLine($"Use: https://{modelName.Replace("/", "-")}.chutes.ai/v1/chat/completions");
                    output.AppendLine($"Model: {modelName}");
                }
            }

            return output.ToString();
        }

        private string FormatResult(TestResult result)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"URL: {result.Url}");
            sb.AppendLine($"Model: {result.Model}");
            sb.AppendLine($"Status: {result.StatusCode} {result.StatusDescription}");
            sb.AppendLine($"Success: {result.Success}");

            if (result.Success)
            {
                sb.AppendLine($"Response: {result.ResponseContent}");
            }
            else
            {
                sb.AppendLine($"Error: {result.ErrorMessage}");
                if (!string.IsNullOrEmpty(result.ResponseBody) && result.ResponseBody.Length < 500)
                {
                    sb.AppendLine($"Response Body: {result.ResponseBody}");
                }
            }

            return sb.ToString();
        }

        public class TestResult
        {
            public string TestName { get; set; } = string.Empty;
            public string Url { get; set; } = string.Empty;
            public string Model { get; set; } = string.Empty;
            public string Payload { get; set; } = string.Empty;
            public int StatusCode { get; set; }
            public string StatusDescription { get; set; } = string.Empty;
            public bool Success { get; set; }
            public string ResponseContent { get; set; } = string.Empty;
            public string ErrorMessage { get; set; } = string.Empty;
            public string ResponseBody { get; set; } = string.Empty;
        }
    }
}
