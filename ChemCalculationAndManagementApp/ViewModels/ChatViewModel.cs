using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Data;
using Microsoft.Maui.ApplicationModel;

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class ChatViewModel : ObservableObject
    {
        private readonly OpenRouterService _aiService;
        private readonly AiModelService _modelService;
        private readonly SettingsService _settingsService;
        private readonly IChatRepository _chatRepository;
        private readonly IClipboardService _clipboardService;

        [ObservableProperty] private string userMessage;
        [ObservableProperty] private bool isBusy;
        [ObservableProperty] private Services.AiModel selectedModel;
        [ObservableProperty] private string providerName;
        [ObservableProperty] private Conversation currentConversation;

        // Keep strong references to prevent GC from clearing the image preview
        private ImageSource _selectedImage;
        private string _selectedImagePath = string.Empty;
        // Cached FileImageSource that persists better than recreated ImageSource
        private FileImageSource _cachedFileImageSource;

        public ImageSource SelectedImage
        {
            get
            {
                // If we have a cached source but _selectedImage is null, recreate it
                if (_selectedImage == null && _cachedFileImageSource != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Getter: Recreating ImageSource from cached FileImageSource");
                    _selectedImage = _cachedFileImageSource;
                }

                if (_selectedImage == null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Getter: returning null, _selectedImagePath is {(!string.IsNullOrEmpty(_selectedImagePath) ? $"SET ({_selectedImagePath})" : "EMPTY")}");
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Getter: returning ImageSource, Type={_selectedImage.GetType().Name}");
                }

                return _selectedImage;
            }
            set
            {
                System.Diagnostics.Debug.WriteLine($"[SelectedImage] Setter: NewValue={(value == null ? "null" : value.GetType().Name)}, OldValue={(_selectedImage == null ? "null" : "set")}, Thread={Thread.CurrentThread.ManagedThreadId}, IsMainThread={MainThread.IsMainThread}");

                _selectedImage = value;

                // Cache FileImageSource for persistence
                if (value is FileImageSource fileImageSource)
                {
                    _cachedFileImageSource = fileImageSource;
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Cached FileImageSource for persistence");
                }
                else if (value == null)
                {
                    _cachedFileImageSource = null;
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Cleared cached FileImageSource");
                }

                OnPropertyChanged(nameof(SelectedImage));
                OnPropertyChanged(nameof(HasImage));

                System.Diagnostics.Debug.WriteLine($"[SelectedImage] Property change notifications sent, HasImage={HasImage}");
            }
        }

        /// <summary>
        /// Helper property to bind to for image visibility
        /// </summary>
        public bool HasImage => _selectedImage != null || !string.IsNullOrEmpty(_selectedImagePath);

        public ObservableCollection<Services.AiModel> AvailableModels { get; } = new();
        public ObservableCollection<MessageViewModel> Messages { get; } = new();

        public ChatViewModel(
            OpenRouterService aiService,
            AiModelService modelService,
            SettingsService settingsService,
            IChatRepository chatRepository,
            IClipboardService clipboardService)
        {
            _aiService = aiService;
            _modelService = modelService;
            _settingsService = settingsService;
            _chatRepository = chatRepository;
            _clipboardService = clipboardService;

            ProviderName = _settingsService.AiProvider;
        }

        // ── Load Models ─────────────────────────────────────────────────────────
        // When DebugEnabled is on, any diagnostic text produced by the service
        // (e.g. the raw Chutes response body) is surfaced here in ResponseText
        // so the tester can see it without opening the Output window.

        [RelayCommand]
        public async Task LoadModels()
        {
            MainThread.BeginInvokeOnMainThread(() => IsBusy = true);
            try
            {
                ProviderName = _settingsService.AiProvider;
                var models = await _modelService.GetModelsAsync();

                // FIX: Update UI Collection on Main Thread
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    AvailableModels.Clear();
                    if (models != null)
                    {
                        foreach (var m in models) AvailableModels.Add(m);

                        // Auto-select first item
                        if (AvailableModels.Count > 0) SelectedModel = AvailableModels[0];
                    }

                    // ── Surface debug output ──────────────────────────────────
                    if (_settingsService.DebugEnabled && !string.IsNullOrEmpty(_modelService.LastDebugOutput))
                    {
                        AddSystemMessage(_modelService.LastDebugOutput);
                    }
                    else if (models == null || models.Count == 0)
                    {
                        AddSystemMessage("No models loaded — check your API key in Settings.");
                    }
                    else
                    {
                        AddSystemMessage($"Loaded {models.Count} models for {ProviderName}.");
                    }
                });
            }
            finally { MainThread.BeginInvokeOnMainThread(() => IsBusy = false); }
        }

        [RelayCommand]
        public async Task PickImage()
        {
            System.Diagnostics.Debug.WriteLine("[PickImage] ===== START =====");
            System.Diagnostics.Debug.WriteLine("[PickImage] Opening file picker");
            var result = await FilePicker.PickAsync(new PickOptions { FileTypes = FilePickerFileType.Images });
            if (result != null)
            {
                _selectedImagePath = result.FullPath;
                System.Diagnostics.Debug.WriteLine($"[PickImage] File picked: {_selectedImagePath}");

                // Use FileImageSource for better persistence
                var fileImageSource = new FileImageSource { File = _selectedImagePath };
                _cachedFileImageSource = fileImageSource;
                SelectedImage = fileImageSource;

                System.Diagnostics.Debug.WriteLine($"[PickImage] Image selected: {_selectedImagePath}, FileImageSource created, Type={SelectedImage?.GetType().Name}");
                System.Diagnostics.Debug.WriteLine($"[PickImage] File exists: {File.Exists(_selectedImagePath)}");
                System.Diagnostics.Debug.WriteLine($"[PickImage] HasImage={HasImage}");
            }
            else
            {
                System.Diagnostics.Debug.WriteLine("[PickImage] No image selected (user cancelled)");
            }
            System.Diagnostics.Debug.WriteLine("[PickImage] ===== END =====");
        }

        [RelayCommand]
        public void ClearImage()
        {
            System.Diagnostics.Debug.WriteLine("[ClearImage] ===== START =====");
            System.Diagnostics.Debug.WriteLine($"[ClearImage] Current state before clear: Path='{_selectedImagePath}', SelectedImage={(SelectedImage == null ? "null" : "set")}, Cached={(_cachedFileImageSource == null ? "null" : "set")}, HasImage={HasImage}");
            System.Diagnostics.Debug.WriteLine("[ClearImage] Clearing selected image");
            _selectedImagePath = null;
            _cachedFileImageSource = null;
            SelectedImage = null;
            System.Diagnostics.Debug.WriteLine($"[ClearImage] Image cleared: Path is null={_selectedImagePath == null}, ImageSource is null={SelectedImage == null}, Cached is null={_cachedFileImageSource == null}, HasImage={HasImage}");
            System.Diagnostics.Debug.WriteLine("[ClearImage] ===== END =====");
        }

        /// <summary>
        /// Refreshes the selected image from the stored path.
        /// Call this if the image preview disappears (e.g., after cache clearing).
        /// </summary>
        [RelayCommand]
        public void RefreshImage()
        {
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] ===== START =====");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] _selectedImagePath='{_selectedImagePath}'");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] File.Exists={(!string.IsNullOrEmpty(_selectedImagePath) && File.Exists(_selectedImagePath))}");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] Current SelectedImage={(SelectedImage == null ? "null" : "set")}");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] CachedFileImageSource={(_cachedFileImageSource == null ? "null" : "set")}");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] Thread={Thread.CurrentThread.ManagedThreadId}, IsMainThread={MainThread.IsMainThread}");

            if (!string.IsNullOrEmpty(_selectedImagePath) && File.Exists(_selectedImagePath))
            {
                // Use FileImageSource directly for better persistence
                var fileImageSource = new FileImageSource { File = _selectedImagePath };
                System.Diagnostics.Debug.WriteLine($"[RefreshImage] Creating new FileImageSource from: {_selectedImagePath}");

                _cachedFileImageSource = fileImageSource;
                SelectedImage = fileImageSource;

                System.Diagnostics.Debug.WriteLine($"[RefreshImage] Image refreshed successfully, SelectedImage={(SelectedImage == null ? "null" : "set")}, Cached={(_cachedFileImageSource == null ? "null" : "set")}");
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"[RefreshImage] Cannot reload: Path is null/empty or file doesn't exist");
            }
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] ===== END =====");
        }

        [RelayCommand]
        public async Task SendMessage()
        {
            System.Diagnostics.Debug.WriteLine($"[SendMessage] Starting SendMessage at {DateTime.UtcNow:HH:mm:ss.fff}");

            if (string.IsNullOrWhiteSpace(UserMessage) && _selectedImagePath == null)
            {
                System.Diagnostics.Debug.WriteLine("[SendMessage] Returning early: no message text or image");
                return;
            }

            if (SelectedModel == null)
            {
                System.Diagnostics.Debug.WriteLine("[SendMessage] Returning early: no model selected");
                AddSystemMessage("Please select a model first.");
                return;
            }

            System.Diagnostics.Debug.WriteLine($"[SendMessage] Provider: {_settingsService.AiProvider}");
            System.Diagnostics.Debug.WriteLine($"[SendMessage] SelectedModel: {SelectedModel.Id} - {SelectedModel.DisplayName}");
            System.Diagnostics.Debug.WriteLine($"[SendMessage] UserMessage length: {UserMessage?.Length ?? 0}");
            System.Diagnostics.Debug.WriteLine($"[SendMessage] HasImage: {!string.IsNullOrEmpty(_selectedImagePath)}");

            MainThread.BeginInvokeOnMainThread(() => IsBusy = true);

            try
            {
                // FIX: Trim the API keys to remove accidental spaces or newlines from copy-pasting
                string apiKey = _settingsService.AiProvider switch
                {
                    "ZAI" => _settingsService.ZaiApiKey?.Trim(),
                    "Chutes" => _settingsService.ChutesApiKey?.Trim(),
                    _ => "OPENROUTER_API_KEY_REMOVED" // Fallback/Default for OpenRouter
                };

                System.Diagnostics.Debug.WriteLine($"[SendMessage] API Key length: {apiKey?.Length ?? 0}");

                // Validate API key for non-OpenRouter providers
                if (_settingsService.AiProvider != "OpenRouter" && string.IsNullOrEmpty(apiKey))
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Returning early: no API key for {_settingsService.AiProvider}");
                    AddSystemMessage($"Error: Please enter your {_settingsService.AiProvider} API key in Settings.");
                    return;
                }

                // Create conversation if needed (only when first message is sent)
                if (CurrentConversation == null)
                {
                    System.Diagnostics.Debug.WriteLine("[SendMessage] Creating new conversation from first message");
                    var title = Conversation.GenerateTitleFromFirstMessage(UserMessage ?? "");
                    CurrentConversation = new Conversation
                    {
                        Title = title,
                        ModelUsed = SelectedModel?.DisplayName ?? "Unknown",
                        Provider = _settingsService.AiProvider,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };

                    int conversationId = await _chatRepository.CreateConversationAsync(CurrentConversation);
                    CurrentConversation.Id = conversationId;
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Created conversation {conversationId} with title '{title}'");
                    MainThread.BeginInvokeOnMainThread(() => Messages.Clear());
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation ID: {CurrentConversation.Id}");

                // Assert conversation exists with valid ID before saving messages
                System.Diagnostics.Debug.Assert(CurrentConversation?.Id > 0,
                    "Message is being sent without a persisted Conversation");

                // Add user message
                // Only process image if a valid path exists
                string imageDataUrl = null;
                if (!string.IsNullOrWhiteSpace(_selectedImagePath))
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Processing image from path: {_selectedImagePath}");
                    imageDataUrl = await GetImageDataUrlAsync(_selectedImagePath);
                }

                var userMessage = new ChatMessage
                {
                    ConversationId = CurrentConversation.Id,
                    Role = MessageRole.User,
                    Content = UserMessage ?? "",
                    ImageDataUrl = imageDataUrl,
                    Timestamp = DateTime.UtcNow
                };

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Saving user message: Role={userMessage.Role}, ContentLength={userMessage.Content?.Length ?? 0}, HasImage={userMessage.ImageDataUrl != null}, ConversationId={userMessage.ConversationId}");
                await _chatRepository.AddMessageAsync(userMessage);
                var userMessageVm = new MessageViewModel(userMessage, _clipboardService);
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    Messages.Add(userMessageVm);
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] User message added to UI. Total messages in UI: {Messages.Count}");
                });

                // Clear input (but keep image preview visible until user manually clears it)
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    UserMessage = "";
                    // NOTE: We DON'T clear _selectedImagePath and SelectedImage here
                    // so the user can see what image they attached. They can manually clear it with the X button.
                    System.Diagnostics.Debug.WriteLine("[SendMessage] Input text cleared.");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Image preview state BEFORE refresh: Path='{_selectedImagePath}', SelectedImage={(SelectedImage == null ? "null" : "set")}, CachedFileImageSource={(_cachedFileImageSource == null ? "null" : "set")}, HasImage={HasImage}");

                    // Ensure the image preview persists using the cached FileImageSource
                    if (_cachedFileImageSource != null)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Restoring image from cached FileImageSource");
                        SelectedImage = _cachedFileImageSource;
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Image restored from cache, SelectedImage={(SelectedImage == null ? "null" : "set")}, HasImage={HasImage}");
                    }
                    else if (!string.IsNullOrEmpty(_selectedImagePath) && File.Exists(_selectedImagePath))
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Cache miss - creating new FileImageSource from: {_selectedImagePath}");
                        var fileImageSource = new FileImageSource { File = _selectedImagePath };
                        _cachedFileImageSource = fileImageSource;
                        SelectedImage = fileImageSource;
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] New FileImageSource created and cached");
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] No image to refresh: Path is {(string.IsNullOrEmpty(_selectedImagePath) ? "empty" : "set")}");
                    }

                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Image preview state AFTER refresh: Path='{_selectedImagePath}', SelectedImage={(SelectedImage == null ? "null" : "set")}, Cached={(_cachedFileImageSource == null ? "null" : "set")}, HasImage={HasImage}");
                });

                // Create assistant message for streaming
                System.Diagnostics.Debug.WriteLine("[SendMessage] Creating assistant message for streaming");
                var assistantMessage = new ChatMessage
                {
                    ConversationId = CurrentConversation.Id,
                    Role = MessageRole.Assistant,
                    Content = "",
                    Timestamp = DateTime.UtcNow
                };

                await _chatRepository.AddMessageAsync(assistantMessage);
                var assistantVm = new MessageViewModel(assistantMessage, _clipboardService) { IsStreaming = true };
                MainThread.BeginInvokeOnMainThread(() => Messages.Add(assistantVm));

                // Build conversation history (all messages except the one we just added, up to a reasonable limit)
                var conversationHistory = new List<ChatApiMessage>();
                var historyMessages = Messages
                    .Take(Messages.Count - 1) // Exclude the assistant message we just added
                    .Where(m => m.Role != MessageRole.System) // Exclude system messages
                    .ToList();

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== BUILDING HISTORY =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Total UI messages: {Messages.Count}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] History messages (excl. system & current assistant): {historyMessages.Count}");

                int historyIdx = 0;
                foreach (var msg in historyMessages)
                {
                    string role = msg.Role == MessageRole.User ? "user" : "assistant";
                    // For history, only send text content (ignore images to keep payload small)
                    if (!string.IsNullOrEmpty(msg.Content))
                    {
                        var apiMsg = new ChatApiMessage
                        {
                            Role = role,
                            Content = msg.Content
                        };
                        conversationHistory.Add(apiMsg);
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] History[{historyIdx}]: Role={apiMsg.Role}, ContentLength={msg.Content?.Length ?? 0}, First50='{msg.Content?.Substring(0, Math.Min(50, msg.Content?.Length ?? 0))}...'");
                        historyIdx++;
                    }
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Final history to API: {conversationHistory.Count} messages");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Current prompt: '{userMessage.Content?.Substring(0, Math.Min(50, userMessage.Content?.Length ?? 0))}...'");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END HISTORY =====");

                // Check if image is present - streaming doesn't support images yet, fall back to non-streaming
                if (!string.IsNullOrEmpty(userMessage.ImageDataUrl))
                {
                    System.Diagnostics.Debug.WriteLine("[SendMessage] Using non-streaming for image message");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] ImageDataUrl length: {userMessage.ImageDataUrl.Length}");

                    // Use AnalyzeImageAsync for vision models
                    var response = await _aiService.AnalyzeImageAsync(
                        provider: _settingsService.AiProvider,
                        apiKey: apiKey,
                        model: SelectedModel.Id,
                        prompt: userMessage.Content,
                        imageUrl: userMessage.ImageDataUrl,
                        conversationHistory: conversationHistory);

                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Vision response received, length: {response?.Length ?? 0}");

                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        assistantVm.UpdateContent(response);
                        assistantVm.CompleteStreaming();
                    });
                }
                else
                {
                    // Stream response
                    System.Diagnostics.Debug.WriteLine("[SendMessage] Starting streaming response");
                    int chunkCount = 0;

                    await foreach (var chunk in _aiService.GenerateTextStreamAsync(
                        provider: _settingsService.AiProvider,
                        apiKey: apiKey,
                        model: SelectedModel.Id,
                        prompt: userMessage.Content,
                        conversationHistory: conversationHistory))
                    {
                        chunkCount++;
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Chunk #{chunkCount}: IsComplete={chunk.IsComplete}, HasError={chunk.Error != null}, ContentLength={chunk.Content?.Length ?? 0}");

                        // Check for error
                        if (!string.IsNullOrEmpty(chunk.Error))
                        {
                            System.Diagnostics.Debug.WriteLine($"[SendMessage] Error in stream: {chunk.Error}");
                            MainThread.BeginInvokeOnMainThread(() =>
                            {
                                assistantVm.UpdateContent($"Error: {chunk.Error}");
                                assistantVm.CompleteStreaming();
                            });
                            break;
                        }

                        // Check for completion
                        if (chunk.IsComplete)
                        {
                            System.Diagnostics.Debug.WriteLine($"[SendMessage] Stream complete: {chunk.FinishReason}");
                            MainThread.BeginInvokeOnMainThread(() => assistantVm.CompleteStreaming());
                            break;
                        }

                        // Check for content
                        if (!string.IsNullOrEmpty(chunk.Content))
                        {
                            MainThread.BeginInvokeOnMainThread(() => assistantVm.UpdateContent(chunk.Content));
                        }
                    }

                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Total chunks received: {chunkCount}");
                }

                // Save final message
                System.Diagnostics.Debug.WriteLine("[SendMessage] Saving final message to database");
                assistantMessage.Content = assistantVm.Content;
                assistantMessage.ThinkingContent = assistantVm.ThinkingContent;
                await _chatRepository.UpdateMessageAsync(assistantMessage);

                // Update conversation metadata
                CurrentConversation.UpdatedAt = DateTime.UtcNow;
                await _chatRepository.UpdateConversationAsync(CurrentConversation);

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Completed successfully at {DateTime.UtcNow:HH:mm:ss.fff}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SendMessage] EXCEPTION: {ex.GetType().Name}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Message: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] StackTrace: {ex.StackTrace}");
                AddSystemMessage($"Error: {ex.Message}");
            }
            finally
            {
                MainThread.BeginInvokeOnMainThread(() => IsBusy = false);
                System.Diagnostics.Debug.WriteLine("[SendMessage] IsBusy set to false");
            }
        }

        [RelayCommand]
        public async Task NewConversation()
        {
            System.Diagnostics.Debug.WriteLine("[NewConversation] Clearing current conversation state (no DB entry created until first message)");
            await Task.CompletedTask; // Keep as async for command compatibility
            MainThread.BeginInvokeOnMainThread(() =>
            {
                CurrentConversation = null;
                Messages.Clear();
                System.Diagnostics.Debug.WriteLine("[NewConversation] UI updated: CurrentConversation set to null, Messages cleared");
            });
        }

        [RelayCommand]
        public async Task LoadConversation(int conversationId)
        {
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] ===== START =====");
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] Loading conversation {conversationId}");
            MainThread.BeginInvokeOnMainThread(() => IsBusy = true);
            try
            {
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] Calling GetConversationAsync...");
                var conversation = await _chatRepository.GetConversationAsync(conversationId);

                System.Diagnostics.Debug.WriteLine($"[LoadConversation] Conversation retrieved: Id={conversation?.Id ?? -1}, Title={conversation?.Title ?? "null"}, MessageCount={conversation?.Messages?.Count ?? -1}");

                // Verify with direct DB query
                if (conversation != null)
                {
                    var actualCount = await _chatRepository.GetMessageCountAsync(conversationId);
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Direct DB query returns {actualCount} messages for conversation {conversationId}");
                }

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    CurrentConversation = conversation;
                    Messages.Clear();
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] UI state cleared, CurrentConversation set");

                    if (conversation?.Messages != null)
                    {
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] Adding {conversation.Messages.Count} messages to UI collection");
                        int msgIndex = 0;
                        foreach (var msg in CurrentConversation.Messages)
                        {
                            var msgVm = new MessageViewModel(msg, _clipboardService);
                            Messages.Add(msgVm);
                            System.Diagnostics.Debug.WriteLine($"[LoadConversation] [{msgIndex}] Added: Role={msg.Role}, ContentLength={msg.Content?.Length ?? 0}, HasImage={msg.ImageDataUrl != null}, Id={msg.Id}");
                            msgIndex++;
                        }
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] WARNING: conversation.Messages is null!");
                    }

                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Final UI Messages.Count = {Messages.Count}");
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] ===== ERROR =====");
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] {ex.GetType().Name}: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] InnerException: {ex.InnerException.Message}");
                }
            }
            finally
            {
                MainThread.BeginInvokeOnMainThread(() => IsBusy = false);
            }
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] ===== END =====");
        }

        [RelayCommand]
        public async Task DeleteCurrentConversation()
        {
            if (CurrentConversation == null) return;

            await _chatRepository.DeleteConversationAsync(CurrentConversation.Id);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                CurrentConversation = null;
                Messages.Clear();
            });
        }

        private void AddSystemMessage(string content)
        {
            var message = new ChatMessage
            {
                Role = MessageRole.System,
                Content = content,
                Timestamp = DateTime.UtcNow
            };
            MainThread.BeginInvokeOnMainThread(() => Messages.Add(new MessageViewModel(message, _clipboardService)));
        }

        private async Task<string> GetImageDataUrlAsync(string imagePath)
        {
            // Validate the image path before processing
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                System.Diagnostics.Debug.WriteLine("[GetImageDataUrlAsync] ERROR: imagePath is null or empty");
                throw new ArgumentException("Image path cannot be null or empty.", nameof(imagePath));
            }

            if (!File.Exists(imagePath))
            {
                System.Diagnostics.Debug.WriteLine($"[GetImageDataUrlAsync] ERROR: File not found: {imagePath}");
                throw new FileNotFoundException($"Image file not found: {imagePath}", imagePath);
            }

            System.Diagnostics.Debug.WriteLine($"[GetImageDataUrlAsync] Processing image: {imagePath}");

            byte[] bytes = await File.ReadAllBytesAsync(imagePath);
            string base64 = Convert.ToBase64String(bytes);

            // Detect MIME type from file extension
            string extension = Path.GetExtension(imagePath).ToLowerInvariant();
            string mime = extension switch
            {
                ".png" => "image/png",
                ".gif" => "image/gif",
                ".bmp" => "image/bmp",
                ".webp" => "image/webp",
                _ => "image/jpeg" // Default for .jpg, .jpeg, etc.
            };

            string dataUrl = $"data:{mime};base64,{base64}";

            System.Diagnostics.Debug.WriteLine($"[GetImageDataUrlAsync] Image processed: {bytes.Length} bytes, MIME: {mime}, DataURL length: {dataUrl.Length}");

            return dataUrl;
        }
    }
}
