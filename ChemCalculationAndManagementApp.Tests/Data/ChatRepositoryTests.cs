using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using FluentAssertions;
using SQLite;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Data
{
    /// <summary>
    /// Tests for the ChatRepository and data layer operations.
    /// Uses an in-memory SQLite database for isolated testing.
    /// </summary>
    public class ChatRepositoryTests : IDisposable
    {
        private readonly ChatRepository _repository;
        private readonly DatabaseService _databaseService;
        private readonly string _testDbPath;

        public ChatRepositoryTests()
        {
            // Create a temporary database file for testing
            _testDbPath = Path.Combine(Path.GetTempPath(), $"test_chat_{Guid.NewGuid()}.db");

            // Initialize database service with test path provider (no MAUI dependency)
            var testPathProvider = new TestDatabasePathProvider(_testDbPath);
            _databaseService = new DatabaseService(testPathProvider);
            _repository = new ChatRepository(_databaseService);
        }

        public void Dispose()
        {
            // Close the database connection before cleanup
            // Use async sync context wrapper since Dispose() is sync
            _ = _databaseService.CloseAsync().ContinueWith(_ => { });

            // Clean up test database
            // Add retry logic for Windows file locking issues
            var maxRetries = 5;
            var retryDelayMs = 50;

            for (int i = 0; i < maxRetries; i++)
            {
                try
                {
                    if (File.Exists(_testDbPath))
                    {
                        File.Delete(_testDbPath);
                        return; // Success, exit
                    }
                }
                catch (IOException)
                {
                    if (i == maxRetries - 1)
                    {
                        // Last retry failed, swallow the exception to avoid test noise
                        // The file will be cleaned up by the OS eventually
                        break;
                    }
                    System.Threading.Thread.Sleep(retryDelayMs);
                }
            }
        }

        [Fact]
        public async Task CreateConversationAsync_Should_Create_New_Conversation()
        {
            // Arrange
            var conversation = new Conversation
            {
                Title = "Test Conversation",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            };

            // Act
            var conversationId = await _repository.CreateConversationAsync(conversation);

            // Assert
            conversationId.Should().BeGreaterThan(0);
            conversation.Id.Should().Be(conversationId);

            // Verify by retrieving the conversation
            var retrieved = await _repository.GetConversationAsync(conversationId);
            retrieved.Should().NotBeNull();
            retrieved!.Title.Should().Be("Test Conversation");
            retrieved.ModelUsed.Should().Be("gpt-4");
        }

        [Fact]
        public async Task GetConversationAsync_Should_Return_Conversation_With_Messages()
        {
            // Arrange
            var conversation = new Conversation
            {
                Title = "Conversation with Messages",
                ModelUsed = "claude-3",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            var conversationId = await _repository.CreateConversationAsync(conversation);

            var userMessage = new ChatMessage
            {
                ConversationId = conversationId,
                Role = MessageRole.User,
                Content = "Hello, how are you?",
                Timestamp = DateTime.UtcNow
            };

            var assistantMessage = new ChatMessage
            {
                ConversationId = conversationId,
                Role = MessageRole.Assistant,
                Content = "I'm doing well, thank you!",
                Timestamp = DateTime.UtcNow.AddSeconds(1)
            };

            await _repository.AddMessageAsync(userMessage);
            await _repository.AddMessageAsync(assistantMessage);

            // Act
            var retrieved = await _repository.GetConversationAsync(conversationId);

            // Assert
            retrieved.Should().NotBeNull();
            retrieved!.Messages.Should().NotBeNull();
            retrieved.Messages.Should().HaveCount(2);
            retrieved.Messages[0].Role.Should().Be(MessageRole.User);
            retrieved.Messages[1].Role.Should().Be(MessageRole.Assistant);
        }

        [Fact]
        public async Task UpdateConversationAsync_Should_Update_Conversation_Details()
        {
            // Arrange
            var conversation = new Conversation
            {
                Title = "Original Title",
                ModelUsed = "gpt-3.5",
                Provider = "ZAI",
                MessageCount = 0
            };
            var conversationId = await _repository.CreateConversationAsync(conversation);

            conversation.Title = "Updated Title";
            conversation.ModelUsed = "gpt-4";

            // Act
            var result = await _repository.UpdateConversationAsync(conversation);

            // Assert
            result.Should().BeTrue();

            var retrieved = await _repository.GetConversationAsync(conversationId);
            retrieved.Should().NotBeNull();
            retrieved!.Title.Should().Be("Updated Title");
            retrieved.ModelUsed.Should().Be("gpt-4");
        }

        [Fact]
        public async Task DeleteConversationAsync_Should_Delete_Conversation_And_Messages()
        {
            // Arrange
            var conversation = new Conversation
            {
                Title = "To Be Deleted",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            var conversationId = await _repository.CreateConversationAsync(conversation);

            var message = new ChatMessage
            {
                ConversationId = conversationId,
                Role = MessageRole.User,
                Content = "This will be deleted",
                Timestamp = DateTime.UtcNow
            };
            await _repository.AddMessageAsync(message);

            // Act
            var result = await _repository.DeleteConversationAsync(conversationId);

            // Assert
            result.Should().BeTrue();

            var retrieved = await _repository.GetConversationAsync(conversationId);
            retrieved.Should().BeNull();

            var messages = await _repository.GetMessagesAsync(conversationId);
            messages.Should().BeEmpty();
        }

        [Fact]
        public async Task AddMessageAsync_Should_Add_Message_And_Update_Conversation()
        {
            // Arrange
            var conversation = new Conversation
            {
                Title = "Test Messages",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            var conversationId = await _repository.CreateConversationAsync(conversation);

            var message = new ChatMessage
            {
                ConversationId = conversationId,
                Role = MessageRole.User,
                Content = "Test message",
                Timestamp = DateTime.UtcNow,
                TokenCount = 10
            };

            // Act
            var messageId = await _repository.AddMessageAsync(message);

            // Assert
            messageId.Should().BeGreaterThan(0);
            message.Id.Should().Be(messageId);

            var messages = await _repository.GetMessagesAsync(conversationId);
            messages.Should().HaveCount(1);
            messages[0].Content.Should().Be("Test message");

            // Verify conversation was updated
            var updatedConversation = await _repository.GetConversationAsync(conversationId);
            updatedConversation.Should().NotBeNull();
            updatedConversation!.MessageCount.Should().Be(1);
        }

        [Fact]
        public async Task UpdateMessageAsync_Should_Update_Message_Content()
        {
            // Arrange
            var conversation = new Conversation
            {
                Title = "Update Test",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            var conversationId = await _repository.CreateConversationAsync(conversation);

            var message = new ChatMessage
            {
                ConversationId = conversationId,
                Role = MessageRole.Assistant,
                Content = "Original content",
                Timestamp = DateTime.UtcNow
            };
            var messageId = await _repository.AddMessageAsync(message);

            message.Content = "Updated content";
            message.ThinkingContent = "Thinking process...";

            // Act
            var result = await _repository.UpdateMessageAsync(message);

            // Assert
            result.Should().BeTrue();

            var messages = await _repository.GetMessagesAsync(conversationId);
            messages.Should().HaveCount(1);
            messages[0].Content.Should().Be("Updated content");
            messages[0].ThinkingContent.Should().Be("Thinking process...");
        }

        [Fact]
        public async Task DeleteMessageAsync_Should_Delete_Message_And_Update_Conversation()
        {
            // Arrange
            var conversation = new Conversation
            {
                Title = "Delete Message Test",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            var conversationId = await _repository.CreateConversationAsync(conversation);

            var message = new ChatMessage
            {
                ConversationId = conversationId,
                Role = MessageRole.User,
                Content = "To be deleted",
                Timestamp = DateTime.UtcNow
            };
            var messageId = await _repository.AddMessageAsync(message);

            // Act
            var result = await _repository.DeleteMessageAsync(messageId);

            // Assert
            result.Should().BeTrue();

            var messages = await _repository.GetMessagesAsync(conversationId);
            messages.Should().BeEmpty();

            // Verify conversation was updated
            var updatedConversation = await _repository.GetConversationAsync(conversationId);
            updatedConversation.Should().NotBeNull();
            updatedConversation!.MessageCount.Should().Be(0);
        }

        [Fact]
        public async Task GetConversationSummariesAsync_Should_Return_All_Conversations_Sorted()
        {
            // Arrange
            var conv1 = new Conversation
            {
                Title = "First",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                CreatedAt = DateTime.UtcNow.AddHours(-2),
                UpdatedAt = DateTime.UtcNow.AddHours(-2),
                MessageCount = 0
            };
            await _repository.CreateConversationAsync(conv1);

            var conv2 = new Conversation
            {
                Title = "Second",
                ModelUsed = "gpt-3.5",
                Provider = "ZAI",
                CreatedAt = DateTime.UtcNow.AddHours(-1),
                UpdatedAt = DateTime.UtcNow.AddHours(-1),
                MessageCount = 0
            };
            await _repository.CreateConversationAsync(conv2);

            var conv3 = new Conversation
            {
                Title = "Third",
                ModelUsed = "claude-3",
                Provider = "Chutes",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
                MessageCount = 0
            };
            await _repository.CreateConversationAsync(conv3);

            // Act
            var summaries = await _repository.GetConversationSummariesAsync();

            // Assert
            summaries.Should().HaveCount(3);
            summaries[0].Title.Should().Be("Third"); // Most recently updated first
            summaries[1].Title.Should().Be("Second");
            summaries[2].Title.Should().Be("First");
        }

        [Fact]
        public async Task SearchConversationsAsync_Should_Find_Matching_Conversations()
        {
            // Arrange
            var conv1 = new Conversation
            {
                Title = "Chemistry Help",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            await _repository.CreateConversationAsync(conv1);

            var conv2 = new Conversation
            {
                Title = "Physics Questions",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            await _repository.CreateConversationAsync(conv2);

            var conv3 = new Conversation
            {
                Title = "Chemistry Lab",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            await _repository.CreateConversationAsync(conv3);

            // Act
            var results = await _repository.SearchConversationsAsync("Chemistry");

            // Assert
            results.Should().HaveCount(2);
            results.All(r => r.Title.Contains("Chemistry")).Should().BeTrue();
        }

        [Fact]
        public async Task GetConversationCountAsync_Should_Return_Correct_Count()
        {
            // Arrange
            var initialCount = await _repository.GetConversationCountAsync();

            await _repository.CreateConversationAsync(new Conversation
            {
                Title = "Conv 1",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            });

            await _repository.CreateConversationAsync(new Conversation
            {
                Title = "Conv 2",
                ModelUsed = "gpt-4",
                Provider = "OpenRouter",
                MessageCount = 0
            });

            // Act
            var finalCount = await _repository.GetConversationCountAsync();

            // Assert
            finalCount.Should().Be(initialCount + 2);
        }

        [Fact]
        public async Task AddMessageAsync_WithImage_Should_Store_ImageDataUrl()
        {
            // Arrange
            var conversation = new Conversation
            {
                Title = "Vision Test",
                ModelUsed = "gpt-4-vision",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            var conversationId = await _repository.CreateConversationAsync(conversation);

            var imageDataUrl = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQEAYABgAAD/2wBD...";

            var message = new ChatMessage
            {
                ConversationId = conversationId,
                Role = MessageRole.User,
                Content = "What's in this image?",
                ImageDataUrl = imageDataUrl,
                IsStreamed = false,
                Timestamp = DateTime.UtcNow
            };

            // Act
            var messageId = await _repository.AddMessageAsync(message);

            // Assert
            var messages = await _repository.GetMessagesAsync(conversationId);
            messages.Should().HaveCount(1);
            messages[0].ImageDataUrl.Should().Be(imageDataUrl);
            messages[0].IsStreamed.Should().BeFalse();
        }

        [Fact]
        public async Task UpdateMessageAsync_WithThinkingContent_Should_Preserve_Thinking()
        {
            // Arrange
            var conversation = new Conversation
            {
                Title = "Thinking Test",
                ModelUsed = "claude-3",
                Provider = "OpenRouter",
                MessageCount = 0
            };
            var conversationId = await _repository.CreateConversationAsync(conversation);

            var message = new ChatMessage
            {
                ConversationId = conversationId,
                Role = MessageRole.Assistant,
                Content = "Final answer",
                ThinkingContent = null,
                Timestamp = DateTime.UtcNow
            };
            var messageId = await _repository.AddMessageAsync(message);

            message.ThinkingContent = "Let me think about this step by step...";

            // Act
            await _repository.UpdateMessageAsync(message);

            // Assert
            var messages = await _repository.GetMessagesAsync(conversationId);
            messages[0].ThinkingContent.Should().Be("Let me think about this step by step...");
        }
    }

    /// <summary>
    /// Test-specific implementation of IDatabasePathProvider that uses a temporary file path.
    /// This avoids the MAUI dependency on Microsoft.Maui.Storage.FileSystem.
    /// </summary>
    internal class TestDatabasePathProvider : IDatabasePathProvider
    {
        private readonly string _testDbPath;

        public TestDatabasePathProvider(string testDbPath)
        {
            _testDbPath = testDbPath;
        }

        public string GetDatabasePath(string databaseName)
        {
            return _testDbPath;
        }
    }
}
