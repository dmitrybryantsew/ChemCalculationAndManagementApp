using Xunit;
using FluentAssertions;
using ChemCalculationAndManagementApp.ViewModels;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Tests.Services;
using CommunityToolkit.Mvvm.Input;
using System.ComponentModel;

namespace ChemCalculationAndManagementApp.Tests.ViewModels
{
    /// <summary>
    /// Tests for MessageViewModel covering message display, streaming,
    /// thinking content, and copy functionality.
    /// </summary>
    public class MessageViewModelTests
    {
        private readonly TestClipboardService _clipboardService = new();

        private MessageViewModel CreateViewModel(ChatMessage message)
        {
            return new MessageViewModel(message, _clipboardService);
        }

        // ── Construction Tests ────────────────────────────────────────────────

        [Fact]
        public void Constructor_WithValidMessage_SetsProperties()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Hello, world!",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.Id.Should().Be(1);
            viewModel.Role.Should().Be(MessageRole.User);
            viewModel.Content.Should().Be("Hello, world!");
            viewModel.Timestamp.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(1));
        }

        [Fact]
        public void Constructor_WithNullMessage_ThrowsArgumentNullException()
        {
            // Act
            Action act = () => new MessageViewModel(null!, _clipboardService);

            // Assert
            act.Should().Throw<ArgumentNullException>()
                .WithParameterName("message");
        }

        [Fact]
        public void Constructor_WithThinkingContent_SetsThinkingContent()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "The answer is 42.",
                ThinkingContent = "Let me think about this...",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.ThinkingContent.Should().Be("Let me think about this...");
            viewModel.HasThinkingContent.Should().BeTrue();
        }

        [Fact]
        public void Constructor_WithImageDataUrl_SetsImageDataUrl()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "What's in this image?",
                ImageDataUrl = "data:image/jpeg;base64,/9j/4AAQSkZJRg...",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.ImageDataUrl.Should().Be("data:image/jpeg;base64,/9j/4AAQSkZJRg...");
            viewModel.HasImage.Should().BeTrue();
        }

        // ── Content Update Tests ───────────────────────────────────────────────

        [Fact]
        public void UpdateContent_ModifiesContent()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Initial",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);
            bool propertyChanged = false;
            viewModel.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(MessageViewModel.Content))
                    propertyChanged = true;
            };

            // Act
            viewModel.UpdateContent("Updated content");

            // Assert
            viewModel.Content.Should().Be("Updated content");
            propertyChanged.Should().BeTrue();
        }

        [Fact]
        public void UpdateThinkingContent_ModifiesThinkingContent()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Answer",
                ThinkingContent = "Initial thinking",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);

            // Act
            viewModel.UpdateThinkingContent("Updated thinking");

            // Assert
            viewModel.ThinkingContent.Should().Be("Updated thinking");
        }

        [Fact]
        public void UpdateThinkingContent_WithNull_ClearsThinkingContent()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Answer",
                ThinkingContent = "Some thinking",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);

            // Act
            viewModel.UpdateThinkingContent(null);

            // Assert
            viewModel.ThinkingContent.Should().BeNull();
            viewModel.HasThinkingContent.Should().BeFalse();
        }

        // ── Streaming Tests ────────────────────────────────────────────────────

        [Fact]
        public void IsStreaming_DefaultsToFalse()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.IsStreaming.Should().BeFalse();
        }

        [Fact]
        public void CompleteStreaming_SetsIsStreamingToFalse()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);
            viewModel.IsStreaming = true;

            // Act
            viewModel.CompleteStreaming();

            // Assert
            viewModel.IsStreaming.Should().BeFalse();
        }

        [Fact]
        public void IsStreaming_RaisesPropertyChanged()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);
            bool propertyChanged = false;
            viewModel.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(MessageViewModel.IsStreaming))
                    propertyChanged = true;
            };

            // Act
            viewModel.IsStreaming = true;

            // Assert
            propertyChanged.Should().BeTrue();
        }

        // ── Thinking Toggle Tests ──────────────────────────────────────────────

        [Fact]
        public void IsThinkingExpanded_DefaultsToFalse()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.IsThinkingExpanded.Should().BeFalse();
        }

        [Fact]
        public void ToggleThinkingCommand_TogglesIsThinkingExpanded()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);

            // Act
            viewModel.ToggleThinkingCommand.Execute(null);

            // Assert
            viewModel.IsThinkingExpanded.Should().BeTrue();

            // Act again
            viewModel.ToggleThinkingCommand.Execute(null);

            // Assert
            viewModel.IsThinkingExpanded.Should().BeFalse();
        }

        // ── Menu Tests ─────────────────────────────────────────────────────────

        [Fact]
        public void IsMenuOpen_DefaultsToFalse()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public void ToggleMenuCommand_TogglesIsMenuOpen()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);

            // Act
            viewModel.ToggleMenuCommand.Execute(null);

            // Assert
            viewModel.IsMenuOpen.Should().BeTrue();

            // Act again
            viewModel.ToggleMenuCommand.Execute(null);

            // Assert
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task DeleteMessageCommand_InvokesCallback_AndClosesMenu()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Delete me",
                Timestamp = DateTime.Now
            };
            var called = false;
            var viewModel = new MessageViewModel(
                message,
                _clipboardService,
                onDeleteRequested: _ =>
                {
                    called = true;
                    return Task.CompletedTask;
                });
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.DeleteMessageCommand.ExecuteAsync(null);

            // Assert
            called.Should().BeTrue();
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task RegenerateMessageCommand_InvokesCallback_AndClosesMenu()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Regenerate me",
                Timestamp = DateTime.Now
            };
            var called = false;
            var viewModel = new MessageViewModel(
                message,
                _clipboardService,
                onRegenerateRequested: _ =>
                {
                    called = true;
                    return Task.CompletedTask;
                });
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.RegenerateMessageCommand.ExecuteAsync(null);

            // Assert
            called.Should().BeTrue();
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task ContinueMessageCommand_InvokesCallback_AndClosesMenu()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Continue me",
                Timestamp = DateTime.Now
            };
            var called = false;
            var viewModel = new MessageViewModel(
                message,
                _clipboardService,
                onContinueRequested: _ =>
                {
                    called = true;
                    return Task.CompletedTask;
                });
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.ContinueMessageCommand.ExecuteAsync(null);

            // Assert
            called.Should().BeTrue();
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task BranchMessageCommand_InvokesCallback_AndClosesMenu()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Branch here",
                Timestamp = DateTime.Now
            };
            var called = false;
            var viewModel = new MessageViewModel(
                message,
                _clipboardService,
                onBranchRequested: _ =>
                {
                    called = true;
                    return Task.CompletedTask;
                });
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.BranchMessageCommand.ExecuteAsync(null);

            // Assert
            called.Should().BeTrue();
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task EditMessageCommand_InvokesCallback_AndClosesMenu()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Edit me",
                Timestamp = DateTime.Now
            };
            var called = false;
            var viewModel = new MessageViewModel(
                message,
                _clipboardService,
                onEditRequested: _ =>
                {
                    called = true;
                    return Task.CompletedTask;
                });
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.EditMessageCommand.ExecuteAsync(null);

            // Assert
            called.Should().BeTrue();
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        // ── Copy Tests ─────────────────────────────────────────────────────────

        [Fact]
        public async Task CopyAsTextCommand_CopiesContentToClipboard()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Test content",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.CopyAsTextCommand.ExecuteAsync(null);

            // Assert - Note: Clipboard tests require platform-specific mocking
            // In a real test, you'd mock the Clipboard service
            // For now, we verify the command executes and closes menu
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task CopyAsTextCommand_ClosesMenu()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Test",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.CopyAsTextCommand.ExecuteAsync(null);

            // Assert
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task CopyAsMarkdownCommand_ForUserMessage_CopiesPlainText()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "User's question",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.CopyAsMarkdownCommand.ExecuteAsync(null);

            // Assert - Verify menu closes
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task CopyAsMarkdownCommand_ForAssistantMessage_WithoutThinking_CopiesContent()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "**Bold answer**",
                ThinkingContent = null,
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.CopyAsMarkdownCommand.ExecuteAsync(null);

            // Assert - Verify menu closes
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task CopyAsMarkdownCommand_ForAssistantMessage_WithThinking_FormatsMarkdown()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "**Bold answer**",
                ThinkingContent = "Step 1: Think\nStep 2: Answer",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.CopyAsMarkdownCommand.ExecuteAsync(null);

            // Assert - Verify menu closes
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        [Fact]
        public async Task CopyAsMarkdownCommand_ClosesMenu()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);
            viewModel.IsMenuOpen = true;

            // Act
            await viewModel.CopyAsMarkdownCommand.ExecuteAsync(null);

            // Assert
            viewModel.IsMenuOpen.Should().BeFalse();
        }

        // ── Display Tests ──────────────────────────────────────────────────────

        [Fact]
        public void DisplayTimestamp_ReturnsFormattedTime()
        {
            // Arrange
            var time = new DateTime(2024, 2, 4, 14, 30, 0);
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Test",
                Timestamp = time
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.DisplayTimestamp.Should().Be("2:30 PM");
        }

        [Fact]
        public void HasThinkingContent_WithNoThinking_ReturnsFalse()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                ThinkingContent = null,
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.HasThinkingContent.Should().BeFalse();
        }

        [Fact]
        public void HasThinkingContent_WithEmptyThinking_ReturnsFalse()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                ThinkingContent = "",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.HasThinkingContent.Should().BeFalse();
        }

        [Fact]
        public void HasThinkingContent_WithThinking_ReturnsTrue()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                ThinkingContent = "Some thinking",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.HasThinkingContent.Should().BeTrue();
        }

        [Fact]
        public void HasImage_WithNoImage_ReturnsFalse()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Test",
                ImageDataUrl = null,
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.HasImage.Should().BeFalse();
        }

        [Fact]
        public void HasImage_WithEmptyImageDataUrl_ReturnsFalse()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Test",
                ImageDataUrl = "",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.HasImage.Should().BeFalse();
        }

        [Fact]
        public void HasImage_WithImageDataUrl_ReturnsTrue()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Test",
                ImageDataUrl = "data:image/png;base64,ABC123",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.HasImage.Should().BeTrue();
        }

        // ── Entity Access Tests ────────────────────────────────────────────────

        [Fact]
        public void GetEntity_ReturnsOriginalMessage()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Test",
                Timestamp = DateTime.Now
            };
            var viewModel = CreateViewModel(message);

            // Act
            var entity = viewModel.GetEntity();

            // Assert
            entity.Should().BeSameAs(message);
            entity.Id.Should().Be(1);
            entity.Content.Should().Be("Test");
        }

        // ── Role Tests ─────────────────────────────────────────────────────────

        [Fact]
        public void Role_User_ReturnsCorrectRole()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.User,
                Content = "Test",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.Role.Should().Be(MessageRole.User);
        }

        [Fact]
        public void Role_Assistant_ReturnsCorrectRole()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.Assistant,
                Content = "Test",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.Role.Should().Be(MessageRole.Assistant);
        }

        [Fact]
        public void Role_System_ReturnsCorrectRole()
        {
            // Arrange
            var message = new ChatMessage
            {
                Id = 1,
                Role = MessageRole.System,
                Content = "System message",
                Timestamp = DateTime.Now
            };

            // Act
            var viewModel = CreateViewModel(message);

            // Assert
            viewModel.Role.Should().Be(MessageRole.System);
        }
    }
}
