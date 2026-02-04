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
        [ObservableProperty] private ImageSource selectedImage;
        [ObservableProperty] private Conversation currentConversation;

        private string _selectedImagePath = string.Empty;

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
            IsBusy = true;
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
            finally { IsBusy = false; }
        }

        [RelayCommand]
        public async Task PickImage()
        {
            var result = await FilePicker.PickAsync(new PickOptions { FileTypes = FilePickerFileType.Images });
            if (result != null)
            {
                _selectedImagePath = result.FullPath;
                SelectedImage = ImageSource.FromFile(_selectedImagePath);
            }
        }

        [RelayCommand]
        public void ClearImage()
        {
            _selectedImagePath = null;
            SelectedImage = null;
        }

        [RelayCommand]
        public async Task SendMessage()
        {
            if (string.IsNullOrWhiteSpace(UserMessage) && _selectedImagePath == null) return;
            if (SelectedModel == null)
            {
                AddSystemMessage("Please select a model first.");
                return;
            }

            IsBusy = true;

            try
            {
                string apiKey = _settingsService.AiProvider switch
                {
                    "ZAI" => _settingsService.ZaiApiKey,
                    "Chutes" => _settingsService.ChutesApiKey,
                    _ => "OPENROUTER_API_KEY_REMOVED" // Fallback/Default for OpenRouter
                };

                // Validate API key for non-OpenRouter providers
                if (_settingsService.AiProvider != "OpenRouter" && string.IsNullOrEmpty(apiKey))
                {
                    AddSystemMessage($"Error: Please enter your {_settingsService.AiProvider} API key in Settings.");
                    return;
                }

                // Create conversation if needed
                if (CurrentConversation == null)
                {
                    await NewConversation();
                }

                // Add user message
                var userMessage = new ChatMessage
                {
                    ConversationId = CurrentConversation.Id,
                    Role = MessageRole.User,
                    Content = UserMessage ?? "",
                    ImageDataUrl = _selectedImagePath != null ? await GetImageDataUrlAsync(_selectedImagePath) : null,
                    Timestamp = DateTime.UtcNow
                };

                await _chatRepository.AddMessageAsync(userMessage);
                var userMessageVm = new MessageViewModel(userMessage, _clipboardService);
                MainThread.BeginInvokeOnMainThread(() => Messages.Add(userMessageVm));

                // Clear input
                UserMessage = "";
                _selectedImagePath = null;
                SelectedImage = null;

                // Create assistant message for streaming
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

                // Check if image is present - streaming doesn't support images yet, fall back to non-streaming
                if (!string.IsNullOrEmpty(userMessage.ImageDataUrl))
                {
                    // Use non-streaming for image messages
                    var response = await _aiService.GenerateTextAsync(
                        provider: _settingsService.AiProvider,
                        apiKey: apiKey,
                        model: SelectedModel.Id,
                        prompt: userMessage.Content);

                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        assistantVm.UpdateContent(response);
                        assistantVm.CompleteStreaming();
                    });
                }
                else
                {
                    // Stream response
                    await foreach (var chunk in _aiService.GenerateTextStreamAsync(
                        provider: _settingsService.AiProvider,
                        apiKey: apiKey,
                        model: SelectedModel.Id,
                        prompt: userMessage.Content))
                    {
                        // Check for error
                        if (!string.IsNullOrEmpty(chunk.Error))
                        {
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
                            MainThread.BeginInvokeOnMainThread(() => assistantVm.CompleteStreaming());
                            break;
                        }

                        // Check for content
                        if (!string.IsNullOrEmpty(chunk.Content))
                        {
                            MainThread.BeginInvokeOnMainThread(() => assistantVm.UpdateContent(chunk.Content));
                        }
                    }
                }

                // Save final message
                assistantMessage.Content = assistantVm.Content;
                assistantMessage.ThinkingContent = assistantVm.ThinkingContent;
                await _chatRepository.UpdateMessageAsync(assistantMessage);

                // Update conversation metadata
                CurrentConversation.UpdatedAt = DateTime.UtcNow;
                await _chatRepository.UpdateConversationAsync(CurrentConversation);
            }
            catch (Exception ex)
            {
                AddSystemMessage($"Error: {ex.Message}");
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public async Task NewConversation()
        {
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
            conversation.Id = conversationId;
            CurrentConversation = conversation;
            MainThread.BeginInvokeOnMainThread(() => Messages.Clear());
        }

        [RelayCommand]
        public async Task LoadConversation(int conversationId)
        {
            IsBusy = true;
            try
            {
                CurrentConversation = await _chatRepository.GetConversationAsync(conversationId);
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    Messages.Clear();
                    foreach (var msg in CurrentConversation.Messages)
                    {
                        Messages.Add(new MessageViewModel(msg, _clipboardService));
                    }
                });
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public async Task DeleteCurrentConversation()
        {
            if (CurrentConversation == null) return;

            await _chatRepository.DeleteConversationAsync(CurrentConversation.Id);
            CurrentConversation = null;
            MainThread.BeginInvokeOnMainThread(() => Messages.Clear());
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
            byte[] bytes = await File.ReadAllBytesAsync(imagePath);
            string base64 = Convert.ToBase64String(bytes);
            string mime = "image/jpeg"; // Simplified - could detect from file extension
            return $"data:{mime};base64,{base64}";
        }
    }
}
