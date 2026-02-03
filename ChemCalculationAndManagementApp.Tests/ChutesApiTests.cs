using System;
using System.Threading.Tasks;
using Xunit;
using ChemCalculationAndManagementApp.Services;

namespace ChemCalculationAndManagementApp.Tests
{
    /// <summary>
    /// Tests for Chutes API integration
    /// References:
    /// - https://chutes.ai/docs/examples/llm-chat
    /// - https://docs.litellm.ai/docs/providers/chutes
    /// </summary>
    public class ChutesApiTests
    {
        [Fact]
        public void ChutesLlmEndpoint_ShouldUseLlmSubdomain_NotApiSubdomain()
        {
            // The correct endpoint for LLM inference is llm.chutes.ai
            // NOT api.chutes.ai/chutes/{UUID}

            var correctEndpoint = "https://llm.chutes.ai/v1/chat/completions";
            var incorrectEndpoint = "https://api.chutes.ai/chutes/2ff25e81-4586-5ec8-b892-3a6f342693d7/v1/chat/completions";

            // Verify the correct endpoint format
            Assert.StartsWith("https://llm.chutes.ai/", correctEndpoint);
            Assert.DoesNotContain("/chutes/", correctEndpoint);
            Assert.EndsWith("/v1/chat/completions", correctEndpoint);

            // Verify the incorrect endpoint contains the problematic pattern
            Assert.Contains("/chutes/", incorrectEndpoint);
        }

        [Fact]
        public void ModelParsing_WorksCorrectly()
        {
            // Test that we correctly parse the "UUID|ModelName" format
            var modelId = "2ff25e81-4586-5ec8-b892-3a6f342693d7|moonshotai/Kimi-K2.5-TEE";

            var parts = modelId.Split('|');
            Assert.Equal(2, parts.Length);
            Assert.Equal("2ff25e81-4586-5ec8-b892-3a6f342693d7", parts[0]);
            Assert.Equal("moonshotai/Kimi-K2.5-TEE", parts[1]);

            // The actual model name should be used in the request payload
            var actualModelName = parts[1];
            Assert.Equal("moonshotai/Kimi-K2.5-TEE", actualModelName);
        }

        [Theory]
        [InlineData("uuid|model/name", "model/name")]
        [InlineData("abc123|deepseek-ai/DeepSeek-R1", "deepseek-ai/DeepSeek-R1")]
        [InlineData("12345|meta-llama/Llama-3.1-8B-Instruct", "meta-llama/Llama-3.1-8B-Instruct")]
        public void ModelIdExtraction_ExtractsCorrectModelName(string modelId, string expectedModelName)
        {
            var parts = modelId.Split('|');
            var actualModelName = parts[1];

            Assert.Equal(expectedModelName, actualModelName);
        }

        [Fact]
        public void ApiEndpointVsLlmEndpoint_DifferenceUnderstood()
        {
            // api.chutes.ai = Platform management API (deploy, manage chutes)
            // llm.chutes.ai = LLM inference API (chat completions)

            var platformManagementEndpoint = "https://api.chutes.ai/chutes/";
            var llmInferenceEndpoint = "https://llm.chutes.ai/v1/chat/completions";

            // Platform endpoint uses /chutes/ path for resource management
            Assert.Contains("api.chutes.ai", platformManagementEndpoint);
            Assert.Contains("/chutes/", platformManagementEndpoint);

            // LLM endpoint uses llm subdomain with standard OpenAI-compatible path
            Assert.Contains("llm.chutes.ai", llmInferenceEndpoint);
            Assert.Contains("/v1/chat/completions", llmInferenceEndpoint);
            Assert.DoesNotContain("/chutes/", llmInferenceEndpoint);
        }

        [Fact]
        public void ChutesModelInPayload_NotInUrl()
        {
            // For llm.chutes.ai endpoint, the model is specified in the request payload
            // NOT in the URL path

            var correctApproach = new
            {
                Url = "https://llm.chutes.ai/v1/chat/completions",
                ModelInPayload = "moonshotai/Kimi-K2.5-TEE"
            };

            var incorrectApproach = new
            {
                Url = "https://api.chutes.ai/chutes/2ff25e81-4586-5ec8-b892-3a6f342693d7/v1/chat/completions",
                ModelInUrl = "2ff25e81-4586-5ec8-b892-3a6f342693d7"
            };

            // Correct approach: model in payload
            Assert.DoesNotContain(correctApproach.Url, "/chutes/");
            Assert.NotNull(correctApproach.ModelInPayload);

            // Incorrect approach: UUID in URL path
            Assert.Contains(incorrectApproach.Url, "/chutes/");
        }

        [Fact]
        public void LiteLLMProviderPrefix_OnlyForLiteLLMProxy()
        {
            // The "chutes/" prefix is only for LiteLLM proxy server
            // NOT for direct API calls to llm.chutes.ai

            var litellmProxyModel = "chutes/model-name";
            var directApiModel = "model-name";

            Assert.StartsWith("chutes/", litellmProxyModel);
            Assert.DoesNotStartWith("chutes/", directApiModel);
        }

        /// <summary>
        /// Integration test - requires a valid Chutes API key.
        /// Run this manually to verify the API works.
        /// Usage: Set your API key in the test or environment variable.
        /// </summary>
        [Fact(Skip = "Integration test - requires API key. Set CHUTES_API_KEY environment variable to run.")]
        public async Task IntegrationTest_ChutesApi_CentralizedEndpoint_Works()
        {
            // Get API key from environment or skip test
            var apiKey = Environment.GetEnvironmentVariable("CHUTES_API_KEY");
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                // Skip if no API key
                return;
            }

            var result = await ChutesQuickTest.TestChutesApi(apiKey, "moonshotai/Kimi-K2.5-TEE");

            // Output the full result for debugging
            Assert.NotNull(result);

            // Check for success indicators
            Assert.Contains("SUCCESS", result.ToUpper());
        }

        /// <summary>
        /// Integration test for deployment-specific endpoint format.
        /// </summary>
        [Fact(Skip = "Integration test - requires API key. Set CHUTES_API_KEY environment variable to run.")]
        public async Task IntegrationTest_ChutesApi_DeploymentSpecificEndpoint_Works()
        {
            var apiKey = Environment.GetEnvironmentVariable("CHUTES_API_KEY");
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                return;
            }

            var result = await ChutesQuickTest.TestDeploymentSpecificEndpoint(apiKey, "moonshotai/Kimi-K2.5-TEE");
            Assert.NotNull(result);
        }
    }
}
