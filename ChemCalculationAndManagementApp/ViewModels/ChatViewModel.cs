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

        // Keep a separate reference to prevent GC from clearing the image preview
        private ImageSource _selectedImage;
        private string _selectedImagePath = string.Empty;

        public ImageSource SelectedImage
        {
            get => _selectedImage;
            set
            {
                _selectedImage = value;
                OnPropertyChanged(nameof(SelectedImage));
                System.Diagnostics.Debug.WriteLine($"[SelectedImage] Setter called: Value={(value == null ? "null" : "set")}");
            }
        }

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
            System.Diagnostics.Debug.WriteLine("[PickImage] Opening file picker");
            var result = await FilePicker.PickAsync(new PickOptions { FileTypes = FilePickerFileType.Images });
            if (result != null)
            {
                _selectedImagePath = result.FullPath;
                SelectedImage = ImageSource.FromFile(_selectedImagePath);
                System.Diagnostics.Debug.WriteLine($"[PickImage] Image selected: {_selectedImagePath}, ImageSource created");
                System.Diagnostics.Debug.WriteLine($"[PickImage] File exists: {File.Exists(_selectedImagePath)}");
            }
            else
            {
                System.Diagnostics.Debug.WriteLine("[PickImage] No image selected (user cancelled)");
            }
        }

        [RelayCommand]
        public void ClearImage()
        {
            System.Diagnostics.Debug.WriteLine("[ClearImage] Clearing selected image");
            _selectedImagePath = null;
            SelectedImage = null;
            System.Diagnostics.Debug.WriteLine($"[ClearImage] Image cleared: Path is null={_selectedImagePath == null}, ImageSource is null={SelectedImage == null}");
        }

        /// <summary>
        /// Refreshes the selected image from the stored path.
        /// Call this if the image preview disappears (e.g., after cache clearing).
        /// </summary>
        [RelayCommand]
        public void RefreshImage()
        {
            if (!string.IsNullOrEmpty(_selectedImagePath) && File.Exists(_selectedImagePath))
            {
                System.Diagnostics.Debug.WriteLine($"[RefreshImage] Reloading image from: {_selectedImagePath}");
                SelectedImage = ImageSource.FromFile(_selectedImagePath);
                System.Diagnostics.Debug.WriteLine($"[RefreshImage] Image reloaded successfully");
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"[RefreshImage] Cannot reload: Path is null/empty or file doesn't exist");
            }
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

                // Create conversation if needed
                if (CurrentConversation == null)
                {
                    System.Diagnostics.Debug.WriteLine("[SendMessage] Creating new conversation");
                    await NewConversation();
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation ID: {CurrentConversation.Id}");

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
                    System.Diagnostics.Debug.WriteLine("[SendMessage] Input text cleared. Image preview kept visible.");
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

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Building conversation history with {historyMessages.Count} messages (excluding system messages and current assistant message)");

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
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] History[{conversationHistory.Count - 1}]: Role={apiMsg.Role}, ContentLength={msg.Content?.Length ?? 0}, First50Chars='{msg.Content?.Substring(0, Math.Min(50, msg.Content?.Length ?? 0))}...'");
                    }
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation history prepared: {conversationHistory.Count} messages to send to API");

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
            System.Diagnostics.Debug.WriteLine("[NewConversation] Creating new conversation");
            var conversation = new Conversation
            {
                Title = "New Chat",
                ModelUsed = SelectedModel?.Name ?? "Unknown",
                Provider = _settingsService.AiProvider,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            // CreateConversationAsync returns the ID
            int conversationId = await _chatRepository.CreateConversationAsync(conversation);
            System.Diagnostics.Debug.WriteLine($"[NewConversation] Created conversation with ID: {conversationId}");

            conversation.Id = conversationId;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                CurrentConversation = conversation;
                Messages.Clear();
                System.Diagnostics.Debug.WriteLine("[NewConversation] UI updated: CurrentConversation set, Messages cleared");
            });
        }

        [RelayCommand]
        public async Task LoadConversation(int conversationId)
        {
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] START: Loading conversation {conversationId}");
            MainThread.BeginInvokeOnMainThread(() => IsBusy = true);
            try
            {
                var conversation = await _chatRepository.GetConversationAsync(conversationId);

                System.Diagnostics.Debug.WriteLine($"[LoadConversation] Conversation retrieved: Id={conversation?.Id ?? -1}, Title={conversation?.Title ?? "null"}, MessageCount={conversation?.Messages?.Count ?? -1}");

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    CurrentConversation = conversation;
                    Messages.Clear();

                    if (conversation?.Messages != null)
                    {
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] Adding {conversation.Messages.Count} messages to UI");
                        foreach (var msg in CurrentConversation.Messages)
                        {
                            var msgVm = new MessageViewModel(msg, _clipboardService);
                            Messages.Add(msgVm);
                            System.Diagnostics.Debug.WriteLine($"[LoadConversation] Added message: Role={msg.Role}, ContentLength={msg.Content?.Length ?? 0}, HasImage={msg.ImageDataUrl != null}");
                        }
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine("[LoadConversation] WARNING: conversation.Messages is null!");
                    }

                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Total messages in UI: {Messages.Count}");
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] ERROR: {ex.GetType().Name} - {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] StackTrace: {ex.StackTrace}");
            }
            finally
            {
                MainThread.BeginInvokeOnMainThread(() => IsBusy = false);
            }
            System.Diagnostics.Debug.WriteLine("[LoadConversation] END");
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
