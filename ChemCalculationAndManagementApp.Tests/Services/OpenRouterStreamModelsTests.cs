using ChemCalculationAndManagementApp.Services;
using System;
using System.Text.Json;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    public class OpenRouterStreamModelsTests
    {
        [Fact]
        public void SseParser_ParseSseLine_ValidLine_ReturnsJsonData()
        {
            // Arrange
            var line = "data: {\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\"}";

            // Act
            var result = SseParser.ParseSseLine(line);

            // Assert
            Assert.NotNull(result);
            Assert.Equal("{\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\"}", result);
        }

        [Fact]
        public void SseParser_ParseSseLine_DoneMarker_ReturnsNull()
        {
            // Arrange
            var line = "data: [DONE]";

            // Act
            var result = SseParser.ParseSseLine(line);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void SseParser_ParseSseLine_EmptyLine_ReturnsNull()
        {
            // Arrange
            var line = "";

            // Act
            var result = SseParser.ParseSseLine(line);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void SseParser_ParseSseLine_WhitespaceLine_ReturnsNull()
        {
            // Arrange
            var line = "   ";

            // Act
            var result = SseParser.ParseSseLine(line);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void SseParser_TryParseChunk_ValidChunk_ReturnsStreamChunk()
        {
            // Arrange
            var line = "data: {\"id\":\"chatcmpl-123\",\"object\":\"chat.completion.chunk\",\"created\":1677652288,\"model\":\"gpt-4\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hello\"},\"finish_reason\":null}]}";

            // Act
            var result = SseParser.TryParseChunk(line);

            // Assert
            Assert.NotNull(result);
            Assert.Equal("chatcmpl-123", result.Id);
            Assert.Equal("chat.completion.chunk", result.Object);
            Assert.Equal("gpt-4", result.Model);
            Assert.Single(result.Choices);
            Assert.Equal("Hello", result.Choices[0].Delta.Content);
            Assert.Null(result.Choices[0].FinishReason);
        }

        [Fact]
        public void SseParser_TryParseChunk_DoneMarker_ReturnsNull()
        {
            // Arrange
            var line = "data: [DONE]";

            // Act
            var result = SseParser.TryParseChunk(line);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void SseParser_TryParseChunk_InvalidJson_ReturnsNull()
        {
            // Arrange
            var line = "data: {invalid json}";

            // Act
            var result = SseParser.TryParseChunk(line);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void SseParser_ExtractContent_ContentChunk_ReturnsContent()
        {
            // Arrange
            var chunk = new StreamChunk
            {
                Id = "chatcmpl-123",
                Choices = new System.Collections.Generic.List<StreamChoice>
                {
                    new StreamChoice
                    {
                        Index = 0,
                        Delta = new StreamDelta { Content = "Hello, " },
                        FinishReason = null
                    }
                }
            };

            // Act
            var result = SseParser.ExtractContent(chunk);

            // Assert
            Assert.Equal("Hello, ", result);
        }

        [Fact]
        public void SseParser_ExtractContent_NoContent_ReturnsNull()
        {
            // Arrange
            var chunk = new StreamChunk
            {
                Id = "chatcmpl-123",
                Choices = new System.Collections.Generic.List<StreamChoice>
                {
                    new StreamChoice
                    {
                        Index = 0,
                        Delta = new StreamDelta { Content = null },
                        FinishReason = null
                    }
                }
            };

            // Act
            var result = SseParser.ExtractContent(chunk);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void SseParser_ExtractFinishReason_FinalChunk_ReturnsFinishReason()
        {
            // Arrange
            var chunk = new StreamChunk
            {
                Id = "chatcmpl-123",
                Choices = new System.Collections.Generic.List<StreamChoice>
                {
                    new StreamChoice
                    {
                        Index = 0,
                        Delta = new StreamDelta { Content = null },
                        FinishReason = "stop"
                    }
                }
            };

            // Act
            var result = SseParser.ExtractFinishReason(chunk);

            // Assert
            Assert.Equal("stop", result);
        }

        [Fact]
        public void SseParser_ExtractFinishReason_NotFinal_ReturnsNull()
        {
            // Arrange
            var chunk = new StreamChunk
            {
                Id = "chatcmpl-123",
                Choices = new System.Collections.Generic.List<StreamChoice>
                {
                    new StreamChoice
                    {
                        Index = 0,
                        Delta = new StreamDelta { Content = "Hello" },
                        FinishReason = null
                    }
                }
            };

            // Act
            var result = SseParser.ExtractFinishReason(chunk);

            // Assert
            Assert.Null(result);
        }

        [Fact]
        public void SseParser_IsDoneMarker_DoneWithPrefix_ReturnsTrue()
        {
            // Arrange
            var line = "data: [DONE]";

            // Act
            var result = SseParser.IsDoneMarker(line);

            // Assert
            Assert.True(result);
        }

        [Fact]
        public void SseParser_IsDoneMarker_DoneWithoutPrefix_ReturnsTrue()
        {
            // Arrange
            var line = "[DONE]";

            // Act
            var result = SseParser.IsDoneMarker(line);

            // Assert
            Assert.True(result);
        }

        [Fact]
        public void SseParser_IsDoneMarker_RegularChunk_ReturnsFalse()
        {
            // Arrange
            var line = "data: {\"id\":\"chatcmpl-123\"}";

            // Act
            var result = SseParser.IsDoneMarker(line);

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void StreamResult_ContentChunk_CreatesCorrectResult()
        {
            // Arrange
            var content = "Hello, world!";

            // Act
            var result = StreamResult.ContentChunk(content);

            // Assert
            Assert.Equal(content, result.Content);
            Assert.False(result.IsComplete);
            Assert.Null(result.FinishReason);
            Assert.Null(result.Error);
        }

        [Fact]
        public void StreamResult_Complete_CreatesCorrectResult()
        {
            // Arrange & Act
            var result = StreamResult.Complete("stop");

            // Assert
            Assert.Null(result.Content);
            Assert.True(result.IsComplete);
            Assert.Equal("stop", result.FinishReason);
            Assert.Null(result.Error);
        }

        [Fact]
        public void StreamResult_CreateError_CreatesCorrectResult()
        {
            // Arrange
            var error = "Connection failed";

            // Act
            var result = StreamResult.CreateError(error);

            // Assert
            Assert.Null(result.Content);
            Assert.True(result.IsComplete);
            Assert.Null(result.FinishReason);
            Assert.Equal(error, result.Error);
        }

        [Fact]
        public void StreamChoice_HasContent_WithContent_ReturnsTrue()
        {
            // Arrange
            var choice = new StreamChoice
            {
                Delta = new StreamDelta { Content = "Hello" }
            };

            // Act
            var result = choice.HasContent;

            // Assert
            Assert.True(result);
        }

        [Fact]
        public void StreamChoice_HasContent_WithoutContent_ReturnsFalse()
        {
            // Arrange
            var choice = new StreamChoice
            {
                Delta = new StreamDelta { Content = null }
            };

            // Act
            var result = choice.HasContent;

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void StreamDelta_HasContent_WithContent_ReturnsTrue()
        {
            // Arrange
            var delta = new StreamDelta { Content = "Hello" };

            // Act
            var result = delta.HasContent;

            // Assert
            Assert.True(result);
        }

        [Fact]
        public void StreamDelta_HasContent_EmptyContent_ReturnsFalse()
        {
            // Arrange
            var delta = new StreamDelta { Content = "" };

            // Act
            var result = delta.HasContent;

            // Assert
            Assert.False(result);
        }

        [Fact]
        public void StreamChunk_IsDone_FinalChunk_ReturnsTrue()
        {
            // Arrange
            var chunk = new StreamChunk
            {
                Choices = new System.Collections.Generic.List<StreamChoice>
                {
                    new StreamChoice { FinishReason = "stop" }
                }
            };

            // Act
            var result = chunk.IsDone;

            // Assert
            Assert.True(result);
        }

        [Fact]
        public void StreamChunk_IsDone_NotFinal_ReturnsFalse()
        {
            // Arrange
            var chunk = new StreamChunk
            {
                Choices = new System.Collections.Generic.List<StreamChoice>
                {
                    new StreamChoice { FinishReason = null }
                }
            };

            // Act
            var result = chunk.IsDone;

            // Assert
            Assert.False(result);
        }
    }
}
