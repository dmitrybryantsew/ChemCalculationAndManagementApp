using System;
using System.Text;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services
{
    /// <summary>
    /// Final verification test for Chutes API fix.
    ///
    /// This test verifies that:
    /// 1. The correct URL (https://llm.chutes.ai/v1/chat/completions) is used
    /// 2. The model name is used directly (no chutes/ prefix)
    /// 3. The UUID from the model list is NOT used in the URL
    ///
    /// Usage from the app:
    ///   var test = new ChutesVerificationTest();
    ///   var result = await test.VerifyAsync("your-api-key");
    ///   System.Diagnostics.Debug.WriteLine(result);
    /// </summary>
    public class ChutesVerificationTest
    {
        /// <summary>
        /// Run a complete verification of the Chutes API fix.
        /// </summary>
        /// <param name="apiKey">Your Chutes API key</param>
        /// <param name="modelFormat">The model format returned by AiModelService (UUID|Name)</param>
        public async Task<string> VerifyAsync(string apiKey, string modelFormat = "2ff25e81-4586-5ec8-b892-3a6f342693d7|moonshotai/Kimi-K2.5-TEE")
        {
            var output = new StringBuilder();
            output.AppendLine("=== CHUTES API FIX VERIFICATION ===");
            output.AppendLine();

            // Parse the model format
            if (!modelFormat.Contains("|"))
            {
                output.AppendLine("ERROR: Model format should be 'UUID|ModelName'");
                output.AppendLine($"Got: {modelFormat}");
                return output.ToString();
            }

            var parts = modelFormat.Split('|');
            var uuid = parts[0];
            var modelName = parts[1];

            output.AppendLine($"Model Format: {modelFormat}");
            output.AppendLine($"  UUID: {uuid}");
            output.AppendLine($"  Model Name: {modelName}");
            output.AppendLine();

            output.AppendLine("EXPECTED BEHAVIOR (after fix):");
            output.AppendLine("  URL: https://llm.chutes.ai/v1/chat/completions");
            output.AppendLine($"  Model in payload: {modelName}");
            output.AppendLine("  UUID: NOT used in URL");
            output.AppendLine();

            output.AppendLine("INCORRECT BEHAVIOR (old code):");
            output.AppendLine($"  URL: https://api.chutes.ai/chutes/{uuid}/v1/chat/completions");
            output.AppendLine("  Error: 404 {\"detail\":\"No matching cord found!\"}");
            output.AppendLine();

            output.AppendLine("─────────────────────────────────────────");
            output.AppendLine("RUNNING TEST WITH CORRECT FORMAT");
            output.AppendLine("─────────────────────────────────────────");
            output.AppendLine();

            // Run the test using the correct implementation
            var test = new ChutesLlmTest();
            var result = await test.QuickTest(apiKey, modelName);

            output.AppendLine(result);

            output.AppendLine();
            output.AppendLine("─────────────────────────────────────────");
            output.AppendLine("VERIFICATION SUMMARY");
            output.AppendLine("─────────────────────────────────────────");
            output.AppendLine();
            output.AppendLine("If the test above succeeded:");
            output.AppendLine("  ✓ The fix is working correctly");
            output.AppendLine("  ✓ The application code should use:");
            output.AppendLine($"      URL: https://llm.chutes.ai/v1/chat/completions");
            output.AppendLine($"      Model: {modelName} (direct name, no prefix)");
            output.AppendLine();
            output.AppendLine("If the test failed:");
            output.AppendLine("  ✗ Check your API key");
            output.AppendLine("  ✗ Verify the model name is correct");
            output.AppendLine("  ✗ Check network connectivity");

            return output.ToString();
        }

        /// <summary>
        /// Test the exact scenario from the bug report.
        /// </summary>
        public async Task<string> TestBugReportScenario(string apiKey)
        {
            var output = new StringBuilder();
            output.AppendLine("=== BUG REPORT SCENARIO TEST ===");
            output.AppendLine();

            output.AppendLine("ORIGINAL ERROR FROM BUG REPORT:");
            output.AppendLine("  URL: https://api.chutes.ai/chutes/2ff25e81-4586-5ec8-b892-3a6f342693d7/v1/chat/completions");
            output.AppendLine("  Model: moonshotai/Kimi-K2.5-TEE");
            output.AppendLine("  Error: 404 {\"detail\":\"No matching cord found!\"}");
            output.AppendLine();

            output.AppendLine("TESTING CORRECTED IMPLEMENTATION:");
            output.AppendLine();

            // Test with the correct implementation
            var test = new ChutesLlmTest();
            var result = await test.TestChatCompletionAsync(
                apiKey,
                "tell me about yourself",
                "moonshotai/Kimi-K2.5-TEE",
                "Bug report scenario test"
            );

            output.AppendLine($"Test Name: {result.Description}");
            output.AppendLine($"URL Used: {result.Url}");
            output.AppendLine($"Model Used: {result.Model}");
            output.AppendLine($"Status: {result.StatusCode} {result.StatusDescription}");
            output.AppendLine($"Success: {result.Success}");

            if (result.Success)
            {
                output.AppendLine($"Response: {result.ResponseContent}");
                output.AppendLine();
                output.AppendLine("✓ FIX VERIFIED: The corrected implementation works!");
            }
            else
            {
                output.AppendLine($"Error: {result.ErrorMessage}");
                output.AppendLine();
                output.AppendLine("Response Body:");
                output.AppendLine(result.ResponseBody);
                output.AppendLine();
                output.AppendLine("✗ TEST FAILED: Check API key and network");
            }

            return output.ToString();
        }

        /// <summary>
        /// Compare old vs new implementation approach.
        /// </summary>
        public string CompareImplementations()
        {
            var output = new StringBuilder();
            output.AppendLine("=== OLD vs NEW IMPLEMENTATION ===");
            output.AppendLine();

            output.AppendLine("OLD IMPLEMENTATION (INCORRECT):");
            output.AppendLine("─────────────────────────────────────");
            output.AppendLine("URL Template:");
            output.AppendLine("  ChutesBaseUrlTemplate = \"https://api.chutes.ai/chutes/{0}/v1/chat/completions\"");
            output.AppendLine();
            output.AppendLine("Code:");
            output.AppendLine("  string modelSlug = model.Replace(\"/\", \"-\");");
            output.AppendLine("  targetUrl = string.Format(ChutesBaseUrlTemplate, modelSlug);");
            output.AppendLine();
            output.AppendLine("Resulting URL:");
            output.AppendLine("  https://api.chutes.ai/chutes/moonshotai-Kimi-K2.5-TEE/v1/chat/completions");
            output.AppendLine("  OR with UUID: https://api.chutes.ai/chutes/{UUID}/v1/chat/completions");
            output.AppendLine();
            output.AppendLine("Error: 404 {\"detail\":\"No matching cord found!\"}");
            output.AppendLine();

            output.AppendLine("NEW IMPLEMENTATION (CORRECT):");
            output.AppendLine("─────────────────────────────────────");
            output.AppendLine("URL:");
            output.AppendLine("  ChutesLlmApiUrl = \"https://llm.chutes.ai/v1/chat/completions\"");
            output.AppendLine();
            output.AppendLine("Code:");
            output.AppendLine("  if (model.Contains(\"|\"))");
            output.AppendLine("  {");
            output.AppendLine("      var parts = model.Split('|');");
            output.AppendLine("      actualModelName = parts[1]; // Extract model name");
            output.AppendLine("  }");
            output.AppendLine("  targetUrl = ChutesLlmApiUrl;");
            output.AppendLine();
            output.AppendLine("Resulting URL:");
            output.AppendLine("  https://llm.chutes.ai/v1/chat/completions");
            output.AppendLine();
            output.AppendLine("Payload:");
            output.AppendLine("  {");
            output.AppendLine("    \"model\": \"moonshotai/Kimi-K2.5-TEE\",");
            output.AppendLine("    \"messages\": [...],");
            output.AppendLine("    \"max_tokens\": 2000");
            output.AppendLine("  }");
            output.AppendLine();
            output.AppendLine("Result: SUCCESS - AI responds correctly");
            output.AppendLine();

            output.AppendLine("KEY DIFFERENCES:");
            output.AppendLine("─────────────────────────────────────");
            output.AppendLine("1. URL Changed:");
            output.AppendLine("   OLD: api.chutes.ai/chutes/{UUID or model}/v1/chat/completions");
            output.AppendLine("   NEW: llm.chutes.ai/v1/chat/completions (centralized endpoint)");
            output.AppendLine();
            output.AppendLine("2. Model Name Format:");
            output.AppendLine("   OLD: model slug with hyphens (moonshotai-Kimi-K2.5-TEE)");
            output.AppendLine("   NEW: original HuggingFace name (moonshotai/Kimi-K2.5-TEE)");
            output.AppendLine();
            output.AppendLine("3. UUID Handling:");
            output.AppendLine("   OLD: used in URL path (incorrect)");
            output.AppendLine("   NEW: parsed from model format but NOT used in URL");
            output.AppendLine();
            output.AppendLine("4. Prefix:");
            output.AppendLine("   OLD: none");
            output.AppendLine("   NEW: none (chutes/ prefix is ONLY for LiteLLM proxy)");

            return output.ToString();
        }
    }
}
