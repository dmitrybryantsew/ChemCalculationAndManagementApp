using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services;

namespace ChemCalculationAndManagementApp.ViewModels
{
    /// <summary>
    /// ViewModel for individual chat messages with support for streaming,
    /// thinking display, and copy functionality.
    /// </summary>
    public partial class MessageViewModel : ObservableObject
    {
        private readonly ChatMessage _message;
        private readonly IClipboardService _clipboardService;

        public MessageViewModel(ChatMessage message, IClipboardService clipboardService)
        {
            _message = message ?? throw new ArgumentNullException(nameof(message));
            _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
        }

        /// <summary>
        /// Unique identifier for the message
        /// </summary>
        public int Id => _message.Id;

        /// <summary>
        /// The role of the message sender (User, Assistant, System)
        /// </summary>
        public MessageRole Role => _message.Role;

        /// <summary>
        /// The main content of the message
        /// </summary>
        public string Content => _message.Content;

        /// <summary>
        /// Image data URL for vision messages (optional)
        /// </summary>
        public string? ImageDataUrl => _message.ImageDataUrl;

        /// <summary>
        /// Thinking/reasoning content from models that support it (optional)
        /// </summary>
        public string? ThinkingContent => _message.ThinkingContent;

        /// <summary>
        /// When the message was created
        /// </summary>
        public DateTime Timestamp => _message.Timestamp;

        /// <summary>
        /// Whether this message is currently being streamed
        /// </summary>
        [ObservableProperty]
        private bool _isStreaming;

        /// <summary>
        /// Whether the thinking section is expanded
        /// </summary>
        [ObservableProperty]
        private bool _isThinkingExpanded;

        /// <summary>
        /// Whether the message menu is open
        /// </summary>
        [ObservableProperty]
        private bool _isMenuOpen;

        /// <summary>
        /// Updates the content of the message (used during streaming)
        /// </summary>
        public void UpdateContent(string newContent)
        {
            // Fix: Append the new chunk to the existing content
            _message.Content += newContent;
            OnPropertyChanged(nameof(Content));
        }

        /// <summary>
        /// Updates the thinking content (used during streaming when model shows reasoning)
        /// </summary>
        public void UpdateThinkingContent(string? thinkingContent)
        {
            _message.ThinkingContent = thinkingContent;
            OnPropertyChanged(nameof(ThinkingContent));
        }

        /// <summary>
        /// Marks streaming as complete
        /// </summary>
        public void CompleteStreaming()
        {
            IsStreaming = false;
        }

        /// <summary>
        /// Copies the message content as plain text to the clipboard
        /// </summary>
        [RelayCommand]
        private async Task CopyAsTextAsync()
        {
            System.Diagnostics.Debug.WriteLine($"[CopyAsTextAsync] START: Role={Role}, ContentLength={Content?.Length ?? 0}, MessageId={Id}");
            System.Diagnostics.Debug.WriteLine($"[CopyAsTextAsync] Thread: {Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
            var text = Content ?? string.Empty;
            try
            {
                System.Diagnostics.Debug.WriteLine($"[CopyAsTextAsync] Calling clipboard service...");
                await _clipboardService.SetTextAsync(text);
                System.Diagnostics.Debug.WriteLine($"[CopyAsTextAsync] SUCCESS: Copied {text.Length} chars to clipboard");

                // Verify clipboard content
                var verification = await _clipboardService.GetTextAsync();
                System.Diagnostics.Debug.WriteLine($"[CopyAsTextAsync] VERIFICATION: Clipboard has {verification?.Length ?? 0} chars");

                IsMenuOpen = false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CopyAsTextAsync] ERROR: {ex.GetType().Name} - {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[CopyAsTextAsync] StackTrace: {ex.StackTrace}");
            }
        }

        /// <summary>
        /// Copies the message content as markdown to the clipboard
        /// For user messages, wraps in plain text format
        /// For assistant messages, preserves as-is (already markdown-like)
        /// </summary>
        [RelayCommand]
        private async Task CopyAsMarkdownAsync()
        {
            System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdownAsync] START: Role={Role}, ContentLength={Content?.Length ?? 0}, HasThinking={HasThinkingContent}, MessageId={Id}");
            System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdownAsync] Thread: {Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
            string markdown;

            if (Role == MessageRole.User)
            {
                // User message: plain text
                markdown = Content ?? string.Empty;
            }
            else if (Role == MessageRole.Assistant)
            {
                // Assistant message: format as markdown with code block if it contains thinking
                if (!string.IsNullOrEmpty(ThinkingContent))
                {
                    markdown = $"```thinking\n{ThinkingContent}\n```\n\n{Content}";
                }
                else
                {
                    markdown = Content ?? string.Empty;
                }
            }
            else // System
            {
                markdown = Content ?? string.Empty;
            }

            try
            {
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdownAsync] Calling clipboard service...");
                await _clipboardService.SetTextAsync(markdown);
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdownAsync] SUCCESS: Copied {markdown.Length} chars to clipboard");

                // Verify clipboard content
                var verification = await _clipboardService.GetTextAsync();
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdownAsync] VERIFICATION: Clipboard has {verification?.Length ?? 0} chars");

                IsMenuOpen = false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdownAsync] ERROR: {ex.GetType().Name} - {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdownAsync] StackTrace: {ex.StackTrace}");
            }
        }

        /// <summary>
        /// Toggles the thinking section visibility
        /// </summary>
        [RelayCommand]
        private void ToggleThinking()
        {
            IsThinkingExpanded = !IsThinkingExpanded;
            System.Diagnostics.Debug.WriteLine($"[ToggleThinking] MessageId={Id}, IsThinkingExpanded={IsThinkingExpanded}");
        }

        /// <summary>
        /// Toggles the message menu
        /// </summary>
        [RelayCommand]
        private void ToggleMenu()
        {
            IsMenuOpen = !IsMenuOpen;
            System.Diagnostics.Debug.WriteLine($"[ToggleMenu] MessageId={Id}, Role={Role}, IsMenuOpen={IsMenuOpen}");
        }

        /// <summary>
        /// Gets whether the message has thinking content to display
        /// </summary>
        public bool HasThinkingContent => !string.IsNullOrEmpty(ThinkingContent);

        /// <summary>
        /// Gets whether the message has an image
        /// </summary>
        public bool HasImage => !string.IsNullOrEmpty(ImageDataUrl);

        /// <summary>
        /// Gets a display-friendly timestamp string
        /// </summary>
        public string DisplayTimestamp => Timestamp.ToString("h:mm tt");

        /// <summary>
        /// Gets the underlying ChatMessage entity for persistence operations
        /// </summary>
        public ChatMessage GetEntity() => _message;
    }
}
