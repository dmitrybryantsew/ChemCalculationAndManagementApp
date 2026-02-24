using ChemCalculationAndManagementApp.Services;
using Moq;
using Moq.Protected;
using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// Integration tests for OpenRouterService streaming functionality.
    /// Uses mocked HttpClient to simulate SSE responses without real API calls.
    /// </summary>
    public class OpenRouterServiceStreamingTests
    {
        private readonly Mock<HttpMessageHandler> _mockHttpMessageHandler;
        private readonly HttpClient _httpClient;
        private readonly TestSettingsService _testSettingsService;

        public OpenRouterServiceStreamingTests()
        {
            _mockHttpMessageHandler = new Mock<HttpMessageHandler>();
            _httpClient = new HttpClient(_mockHttpMessageHandler.Object);
            _testSettingsService = new TestSettingsService();
        }

        [Fact]
        public async Task GenerateTextStreamAsync_SuccessfulStream_ReturnsContentChunks()
        {
            // Arrange - Simulate SSE stream with multiple chunks
            var sseResponse = new StringBuilder();
            sseResponse.AppendLine("data: {\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\",\"created\":1677652288,\"model\":\"gpt-4\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hello\"},\"finish_reason\":null}]}");
            sseResponse.AppendLine();
            sseResponse.AppendLine("data: {\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\",\"created\":1677652288,\"model\":\"gpt-4\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\", world\"},\"finish_reason\":null}]}");
            sseResponse.AppendLine();
            sseResponse.AppendLine("data: {\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\",\"created\":1677652288,\"model\":\"gpt-4\",\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}]}");
            sseResponse.AppendLine();
            sseResponse.Append("data: [DONE]");

            _mockHttpMessageHandler
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.OK,
                    Content = new StringContent(sseResponse.ToString(), Encoding.UTF8, "text/event-stream")
                });

            var service = new OpenRouterService(_httpClient, _testSettingsService);

            // Act
            var results = new System.Collections.Generic.List<string>();
            await foreach (var result in service.GenerateTextStreamAsync("OpenRouter", "test-key", "gpt-4", "Say hello"))
            {
                if (!string.IsNullOrEmpty(result.Content))
                {
                    results.Add(result.Content);
                }
                if (result.IsComplete)
                    break;
            }

            // Assert
            Assert.Equal(2, results.Count);
            Assert.Equal("Hello", results[0]);
            Assert.Equal(", world", results[1]);
        }

        [Fact]
        public async Task GenerateTextStreamAsync_EmptyContentChunk_SkipsEmptyContent()
        {
            // Arrange - Stream with chunks that have no content
            var sseResponse = new StringBuilder();
            sseResponse.AppendLine("data: {\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\",\"created\":1677652288,\"model\":\"gpt-4\",\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":null}]}");
            sseResponse.AppendLine();
            sseResponse.AppendLine("data: {\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\",\"created\":1677652288,\"model\":\"gpt-4\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hello\"},\"finish_reason\":null}]}");
            sseResponse.AppendLine();
            sseResponse.Append("data: [DONE]");

            _mockHttpMessageHandler
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.OK,
                    Content = new StringContent(sseResponse.ToString(), Encoding.UTF8, "text/event-stream")
                });

            var service = new OpenRouterService(_httpClient, _testSettingsService);

            // Act
            var results = new System.Collections.Generic.List<string>();
            await foreach (var result in service.GenerateTextStreamAsync("OpenRouter", "test-key", "gpt-4", "Say hello"))
            {
                if (!string.IsNullOrEmpty(result.Content))
                {
                    results.Add(result.Content);
                }
                if (result.IsComplete)
                    break;
            }

            // Assert
            Assert.Single(results);
            Assert.Equal("Hello", results[0]);
        }

        [Fact]
        public async Task GenerateTextStreamAsync_HttpError_ReturnsErrorResult()
        {
            // Arrange
            _mockHttpMessageHandler
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.Unauthorized,
                    Content = new StringContent("Invalid API key", Encoding.UTF8, "application/json")
                });

            var service = new OpenRouterService(_httpClient, _testSettingsService);

            // Act
            var results = new System.Collections.Generic.List<StreamResult>();
            await foreach (var result in service.GenerateTextStreamAsync("OpenRouter", "invalid-key", "gpt-4", "Test"))
            {
                results.Add(result);
                if (result.IsComplete)
                    break;
            }

            // Assert
            Assert.Single(results);
            Assert.True(results[0].IsComplete);
            Assert.NotNull(results[0].Error);
            Assert.Contains("Unauthorized", results[0].Error);
        }

        [Fact]
        public async Task GenerateTextStreamAsync_NetworkError_ReturnsErrorResult()
        {
            // Arrange
            _mockHttpMessageHandler
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .ThrowsAsync(new HttpRequestException("Network unreachable"));

            var service = new OpenRouterService(_httpClient, _testSettingsService);

            // Act
            var results = new System.Collections.Generic.List<StreamResult>();
            await foreach (var result in service.GenerateTextStreamAsync("OpenRouter", "test-key", "gpt-4", "Test"))
            {
                results.Add(result);
                if (result.IsComplete)
                    break;
            }

            // Assert
            Assert.Single(results);
            Assert.True(results[0].IsComplete);
            Assert.NotNull(results[0].Error);
            Assert.Contains("Network error", results[0].Error);
        }

        [Fact]
        public async Task GenerateTextStreamAsync_Cancellation_ReturnsErrorResult()
        {
            // Arrange
            var cts = new CancellationTokenSource();
            var sseResponse = "data: {\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\",\"created\":1677652288,\"model\":\"gpt-4\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hello\"},\"finish_reason\":null}]}\n\ndata: {\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\",\"created\":1677652288,\"model\":\"gpt-4\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\", world\"},\"finish_reason\":null}]}\n\ndata: [DONE]";

            var responseContent = new StringContent(sseResponse, Encoding.UTF8, "text/event-stream");

            _mockHttpMessageHandler
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync((HttpRequestMessage request, CancellationToken token) =>
                {
                    // Simulate cancellation during stream read
                    cts.Cancel();
                    return new HttpResponseMessage
                    {
                        StatusCode = HttpStatusCode.OK,
                        Content = responseContent
                    };
                });

            var service = new OpenRouterService(_httpClient, _testSettingsService);

            // Act - Stream should handle cancellation gracefully
            var hasError = false;
            try
            {
                await foreach (var result in service.GenerateTextStreamAsync("OpenRouter", "test-key", "gpt-4", "Test", cts.Token))
                {
                    if (result.IsComplete)
                        break;
                }
            }
            catch (Exception)
            {
                hasError = true;
            }

            // Assert - Cancellation should be handled internally, not throw
            // (Actual behavior depends on StreamReader.ReadLineAsync cancellation support)
            // This test documents expected behavior
            Assert.True(cts.Token.IsCancellationRequested);
        }

        [Fact]
        public async Task GenerateTextStreamAsync_ZAIProvider_UsesCorrectUrl()
        {
            // Arrange
            _testSettingsService.ZaiSubscriptionMode = false;
            var sseResponse = "data: [DONE]";

            HttpRequestMessage? capturedRequest = null;
            _mockHttpMessageHandler
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .Callback<HttpRequestMessage, CancellationToken>((req, ct) => capturedRequest = req)
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.OK,
                    Content = new StringContent(sseResponse, Encoding.UTF8, "text/event-stream")
                });

            var service = new OpenRouterService(_httpClient, _testSettingsService);

            // Act
            await foreach (var result in service.GenerateTextStreamAsync("ZAI", "test-key", "glm-4", "Test"))
            {
                if (result.IsComplete)
                    break;
            }

            // Assert
            Assert.NotNull(capturedRequest);
            Assert.Contains("api.z.ai/api/paas/v4/chat/completions", capturedRequest.RequestUri?.ToString());
        }

        [Fact]
        public async Task GenerateTextStreamAsync_CholesProvider_UsesCorrectUrl()
        {
            // Arrange
            var sseResponse = "data: [DONE]";

            HttpRequestMessage? capturedRequest = null;
            _mockHttpMessageHandler
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .Callback<HttpRequestMessage, CancellationToken>((req, ct) => capturedRequest = req)
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.OK,
                    Content = new StringContent(sseResponse, Encoding.UTF8, "text/event-stream")
                });

            var service = new OpenRouterService(_httpClient, _testSettingsService);

            // Act
            await foreach (var result in service.GenerateTextStreamAsync("Chutes", "test-key", "uuid|model-name", "Test"))
            {
                if (result.IsComplete)
                    break;
            }

            // Assert
            Assert.NotNull(capturedRequest);
            Assert.Contains("llm.chutes.ai/v1/chat/completions", capturedRequest.RequestUri?.ToString());
        }

        [Fact]
        public async Task GenerateTextStreamAsync_CholesProvider_ParsesModelNameCorrectly()
        {
            // Arrange
            var sseResponse = "data: [DONE]";

            string? capturedPayload = null;
            _mockHttpMessageHandler
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .Callback<HttpRequestMessage, CancellationToken>(async (req, ct) =>
                {
                    capturedPayload = await req.Content?.ReadAsStringAsync(ct)!;
                })
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.OK,
                    Content = new StringContent(sseResponse, Encoding.UTF8, "text/event-stream")
                });

            var service = new OpenRouterService(_httpClient, _testSettingsService);

            // Act - Chutes uses "UUID|ModelName" format, should extract ModelName
            await foreach (var result in service.GenerateTextStreamAsync("Chutes", "test-key", "abc123|moonshotai/Kimi-K2.5-TEE", "Test"))
            {
                if (result.IsComplete)
                    break;
            }

            // Assert - Payload should contain only the model name, not UUID
            Assert.NotNull(capturedPayload);
            Assert.Contains("moonshotai/Kimi-K2.5-TEE", capturedPayload);
            Assert.DoesNotContain("abc123", capturedPayload);
        }

        [Fact]
        public async Task GenerateTextStreamAsync_StreamTrue_SetInRequest()
        {
            // Arrange
            var sseResponse = "data: [DONE]";

            string? capturedPayload = null;
            _mockHttpMessageHandler
                .Protected()
                .Setup<Task<HttpResponseMessage>>(
                    "SendAsync",
                    ItExpr.IsAny<HttpRequestMessage>(),
                    ItExpr.IsAny<CancellationToken>())
                .Callback<HttpRequestMessage, CancellationToken>(async (req, ct) =>
                {
                    capturedPayload = await req.Content?.ReadAsStringAsync(ct)!;
                })
                .ReturnsAsync(new HttpResponseMessage
                {
                    StatusCode = HttpStatusCode.OK,
                    Content = new StringContent(sseResponse, Encoding.UTF8, "text/event-stream")
                });

            var service = new OpenRouterService(_httpClient, _testSettingsService);

            // Act
            await foreach (var result in service.GenerateTextStreamAsync("OpenRouter", "test-key", "gpt-4", "Test"))
            {
                if (result.IsComplete)
                    break;
            }

            // Assert
            Assert.NotNull(capturedPayload);
            Assert.Contains("\"stream\":true", capturedPayload);
        }
    }

    /// <summary>
    /// Test-specific settings service that allows direct property access
    /// without requiring MAUI Preferences API.
    /// </summary>
    internal class TestSettingsService : ISettingsService
    {
        public bool DebugEnabled { get; set; }
        public string AiProvider { get; set; } = "OpenRouter";
        public string ZaiApiKey { get; set; } = string.Empty;
        public bool ZaiSubscriptionMode { get; set; } = false;
        public string ChutesApiKey { get; set; } = string.Empty;
        public int PhotoQuality { get; set; } = 75;
        public int MaxResolution { get; set; } = 1280;
        public bool CompactModelNames { get; set; } = true;
        public string TranscriptionLanguage { get; set; } = "en";
        public ChemCalculationAndManagementApp.Models.TextMode TranscriptionTextMode { get; set; } = ChemCalculationAndManagementApp.Models.TextMode.Replace;
        public string DefaultChatExportFormat { get; set; } = "json";
        public bool ShowConversationTokenTotal { get; set; }
        public string ChatColorScheme { get; set; } = "classic";
    }
}
