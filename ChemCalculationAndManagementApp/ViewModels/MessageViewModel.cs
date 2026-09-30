using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Graphics;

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
        private readonly Func<MessageViewModel, Task>? _onDeleteRequested;
        private readonly Func<MessageViewModel, Task>? _onRegenerateRequested;
        private readonly Func<MessageViewModel, Task>? _onContinueRequested;
        private readonly Func<MessageViewModel, Task>? _onBranchRequested;
        private readonly Func<MessageViewModel, Task>? _onEditRequested;
        private readonly Func<MessageViewModel, Task>? _onSpeakRequested;

        public MessageViewModel(
            ChatMessage message,
            IClipboardService clipboardService,
            Func<MessageViewModel, Task>? onDeleteRequested = null,
            Func<MessageViewModel, Task>? onRegenerateRequested = null,
            Func<MessageViewModel, Task>? onContinueRequested = null,
            Func<MessageViewModel, Task>? onBranchRequested = null,
            Func<MessageViewModel, Task>? onEditRequested = null,
            Func<MessageViewModel, Task>? onSpeakRequested = null)
        {
            _message = message ?? throw new ArgumentNullException(nameof(message));
            _clipboardService = clipboardService ?? throw new ArgumentNullException(nameof(clipboardService));
            _onDeleteRequested = onDeleteRequested;
            _onRegenerateRequested = onRegenerateRequested;
            _onContinueRequested = onContinueRequested;
            _onBranchRequested = onBranchRequested;
            _onEditRequested = onEditRequested;
            _onSpeakRequested = onSpeakRequested;

            RebuildFormattedContent();
            RebuildFormattedThinkingContent();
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

        [ObservableProperty]
        private string _searchTerm = string.Empty;

        [ObservableProperty]
        private string _activeSearchSource = string.Empty;

        [ObservableProperty]
        private int _activeSearchCharIndex = -1;

        [ObservableProperty]
        private FormattedString _formattedContent = new();

        [ObservableProperty]
        private FormattedString _formattedThinkingContent = new();

        [ObservableProperty]
        private Color _bubbleBackgroundColor = Colors.LightGray;

        [ObservableProperty]
        private Color _messageTextColor = Colors.Black;

        [ObservableProperty]
        private Color _headerTextColor = Colors.Black;

        [ObservableProperty]
        private Color _timestampTextColor = Colors.Gray;

        [ObservableProperty]
        private Color _thinkingBackgroundColor = Color.FromArgb("#FFF9C4");

        /// <summary>
        /// Updates the content of the message (used during streaming)
        /// </summary>
        public void UpdateContent(string newContent)
        {
            // Fix: Append the new chunk to the existing content
            _message.Content += newContent;
            OnPropertyChanged(nameof(Content));
            RebuildFormattedContent();
        }

        public void ReplaceContent(string newContent)
        {
            _message.Content = newContent ?? string.Empty;
            OnPropertyChanged(nameof(Content));
            RebuildFormattedContent();
        }

        /// <summary>
        /// Updates the thinking content (used during streaming when model shows reasoning)
        /// </summary>
        public void UpdateThinkingContent(string? thinkingContent)
        {
            _message.ThinkingContent = thinkingContent;
            OnPropertyChanged(nameof(ThinkingContent));
            // HasThinkingContent gates the collapsible section, so a change that leaves it
            // un-notified shows or hides the section only on the next unrelated refresh.
            OnPropertyChanged(nameof(HasThinkingContent));
            RebuildFormattedThinkingContent();
        }

        /// <summary>
        /// Appends to the thinking content, for deltas arriving while the model reasons.
        ///
        /// A separate method rather than a flag on <see cref="UpdateThinkingContent"/> because the
        /// two callers are genuinely different: streaming appends every delta, while the finished
        /// turn replaces whatever the stream accumulated with the authoritative text.
        /// </summary>
        public void AppendThinkingContent(string thinkingDelta)
        {
            if (string.IsNullOrEmpty(thinkingDelta))
            {
                return;
            }

            _message.ThinkingContent = (_message.ThinkingContent ?? string.Empty) + thinkingDelta;
            OnPropertyChanged(nameof(ThinkingContent));
            OnPropertyChanged(nameof(HasThinkingContent));
            RebuildFormattedThinkingContent();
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
        private async Task CopyAsText()
        {
            System.Diagnostics.Debug.WriteLine($"[CopyAsText] ===== BUTTON CLICKED =====");
            System.Diagnostics.Debug.WriteLine($"[CopyAsText] Role={Role}, ContentLength={Content?.Length ?? 0}, MessageId={Id}");
            System.Diagnostics.Debug.WriteLine($"[CopyAsText] Thread: {Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}, IsMainThread={MainThread.IsMainThread}");

            var text = Content ?? string.Empty;

            if (string.IsNullOrEmpty(text))
            {
                System.Diagnostics.Debug.WriteLine($"[CopyAsText] WARNING: Content is empty, nothing to copy");
            }

            try
            {
                // Ensure clipboard operation runs on main thread
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    System.Diagnostics.Debug.WriteLine($"[CopyAsText] Calling clipboard service with {text.Length} chars...");
                    await _clipboardService.SetTextAsync(text);
                    System.Diagnostics.Debug.WriteLine($"[CopyAsText] ClipboardService.SetTextAsync returned successfully");
                });

                // Verify clipboard content
                var verification = await _clipboardService.GetTextAsync();
                System.Diagnostics.Debug.WriteLine($"[CopyAsText] VERIFICATION: Clipboard now has {verification?.Length ?? 0} chars");
                if (verification != null && verification.Length > 0)
                {
                    System.Diagnostics.Debug.WriteLine($"[CopyAsText] VERIFICATION: First 50 chars: '{verification.Substring(0, Math.Min(50, verification.Length))}...'");
                }

                // Close menu and show success
                IsMenuOpen = false;
                System.Diagnostics.Debug.WriteLine($"[CopyAsText] ===== SUCCESS - Menu closed =====");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CopyAsText] ===== ERROR =====");
                System.Diagnostics.Debug.WriteLine($"[CopyAsText] {ex.GetType().Name}: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[CopyAsText] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[CopyAsText] InnerException: {ex.InnerException.Message}");
                }
            }
        }

        /// <summary>
        /// Copies the message content as markdown to the clipboard
        /// For user messages, wraps in plain text format
        /// For assistant messages, preserves as-is (already markdown-like)
        /// </summary>
        [RelayCommand]
        private async Task CopyAsMarkdown()
        {
            System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] ===== BUTTON CLICKED =====");
            System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] Role={Role}, ContentLength={Content?.Length ?? 0}, HasThinking={HasThinkingContent}, MessageId={Id}");
            System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] Thread: {Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}, IsMainThread={MainThread.IsMainThread}");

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

            if (string.IsNullOrEmpty(markdown))
            {
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] WARNING: Content is empty, nothing to copy");
            }

            try
            {
                // Ensure clipboard operation runs on main thread
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] Calling clipboard service with {markdown.Length} chars...");
                    await _clipboardService.SetTextAsync(markdown);
                    System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] ClipboardService.SetTextAsync returned successfully");
                });

                // Verify clipboard content
                var verification = await _clipboardService.GetTextAsync();
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] VERIFICATION: Clipboard now has {verification?.Length ?? 0} chars");
                if (verification != null && verification.Length > 0)
                {
                    System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] VERIFICATION: First 50 chars: '{verification.Substring(0, Math.Min(50, verification.Length))}...'");
                }

                // Close menu and show success
                IsMenuOpen = false;
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] ===== SUCCESS - Menu closed =====");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] ===== ERROR =====");
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] {ex.GetType().Name}: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[CopyAsMarkdown] InnerException: {ex.InnerException.Message}");
                }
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
            bool newState = !IsMenuOpen;
            IsMenuOpen = newState;
            System.Diagnostics.Debug.WriteLine($"[ToggleMenu] ===== MENU TOGGLED =====");
            System.Diagnostics.Debug.WriteLine($"[ToggleMenu] MessageId={Id}, Role={Role}, NEW IsMenuOpen={newState}");
            System.Diagnostics.Debug.WriteLine($"[ToggleMenu] Thread={Thread.CurrentThread.ManagedThreadId}, IsMainThread={MainThread.IsMainThread}");
        }

        partial void OnSearchTermChanged(string value)
        {
            RebuildFormattedContent();
            RebuildFormattedThinkingContent();
        }

        partial void OnActiveSearchSourceChanged(string value)
        {
            RebuildFormattedContent();
            RebuildFormattedThinkingContent();
        }

        partial void OnActiveSearchCharIndexChanged(int value)
        {
            RebuildFormattedContent();
            RebuildFormattedThinkingContent();
        }

        partial void OnMessageTextColorChanged(Color value)
        {
            RebuildFormattedContent();
            RebuildFormattedThinkingContent();
        }

        private void RebuildFormattedContent()
        {
            FormattedContent = BuildHighlightedFormattedString(
                _message.Content ?? string.Empty,
                SearchTerm,
                MessageTextColor,
                ActiveSearchSource == "content",
                ActiveSearchCharIndex);
        }

        private void RebuildFormattedThinkingContent()
        {
            FormattedThinkingContent = BuildHighlightedFormattedString(
                _message.ThinkingContent ?? string.Empty,
                SearchTerm,
                MessageTextColor,
                ActiveSearchSource == "thinking",
                ActiveSearchCharIndex);
        }

        private static FormattedString BuildHighlightedFormattedString(
            string text,
            string? searchTerm,
            Color normalTextColor,
            bool hasActiveHit,
            int activeHitCharIndex)
        {
            var formatted = new FormattedString();
            if (string.IsNullOrEmpty(text))
            {
                return formatted;
            }

            if (string.IsNullOrWhiteSpace(searchTerm))
            {
                formatted.Spans.Add(new Span { Text = text, TextColor = normalTextColor });
                return formatted;
            }

            int cursor = 0;
            while (cursor < text.Length)
            {
                int hit = text.IndexOf(searchTerm, cursor, StringComparison.OrdinalIgnoreCase);
                if (hit < 0)
                {
                    formatted.Spans.Add(new Span { Text = text[cursor..], TextColor = normalTextColor });
                    break;
                }

                if (hit > cursor)
                {
                    formatted.Spans.Add(new Span { Text = text[cursor..hit], TextColor = normalTextColor });
                }

                formatted.Spans.Add(new Span
                {
                    Text = text.Substring(hit, searchTerm.Length),
                    BackgroundColor = hasActiveHit && activeHitCharIndex == hit
                        ? Color.FromArgb("#FFC107")
                        : Colors.Yellow,
                    TextColor = Colors.Black
                });
                cursor = hit + Math.Max(1, searchTerm.Length);
            }

            return formatted;
        }

        [RelayCommand]
        private async Task DeleteMessage()
        {
            if (_onDeleteRequested == null)
            {
                IsMenuOpen = false;
                return;
            }

            await _onDeleteRequested(this);
            IsMenuOpen = false;
        }

        [RelayCommand]
        private async Task RegenerateMessage()
        {
            if (_onRegenerateRequested == null)
            {
                IsMenuOpen = false;
                return;
            }

            await _onRegenerateRequested(this);
            IsMenuOpen = false;
        }

        [RelayCommand]
        private async Task ContinueMessage()
        {
            if (_onContinueRequested == null)
            {
                IsMenuOpen = false;
                return;
            }

            await _onContinueRequested(this);
            IsMenuOpen = false;
        }

        [RelayCommand]
        private async Task BranchMessage()
        {
            if (_onBranchRequested == null)
            {
                IsMenuOpen = false;
                return;
            }

            await _onBranchRequested(this);
            IsMenuOpen = false;
        }

        [RelayCommand]
        private async Task EditMessage()
        {
            if (_onEditRequested == null)
            {
                IsMenuOpen = false;
                return;
            }

            await _onEditRequested(this);
            IsMenuOpen = false;
        }

        /// <summary>
        /// Reads this message aloud.
        ///
        /// Like the other menu actions, the work itself lives on the chat ViewModel and arrives here
        /// as a callback — the message does not own a speech engine, and giving every message one
        /// would mean a device voice per row.
        /// </summary>
        [RelayCommand]
        private async Task SpeakMessage()
        {
            if (_onSpeakRequested == null)
            {
                IsMenuOpen = false;
                return;
            }

            await _onSpeakRequested(this);
            IsMenuOpen = false;
        }

        /// <summary>
        /// Gets whether the message has thinking content to display
        /// </summary>
        public bool HasThinkingContent => !string.IsNullOrEmpty(ThinkingContent);

        /// <summary>
        /// Gets whether the message has an image
        /// </summary>
        public bool HasImage => !string.IsNullOrEmpty(ImageDataUrl);

        public bool CanDelete => Role != MessageRole.System;

        public bool CanRegenerate => Role == MessageRole.User || Role == MessageRole.Assistant;

        public bool CanContinue => Role == MessageRole.Assistant;

        public bool CanBranch => Role == MessageRole.User || Role == MessageRole.Assistant;

        public bool CanEdit => Role == MessageRole.User || Role == MessageRole.Assistant;

        /// <summary>
        /// Speaking a system message makes no sense, and neither does speaking an empty one — which
        /// is what a failed or still-streaming answer looks like.
        /// </summary>
        public bool CanSpeak =>
            Role != MessageRole.System && !string.IsNullOrWhiteSpace(Content);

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
