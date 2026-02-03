using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Models;
using Microsoft.Maui.ApplicationModel;

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class ChatViewModel : ObservableObject
    {
        private readonly OpenRouterService _aiService;
        private readonly AiModelService _modelService;
        private readonly SettingsService _settingsService;

        [ObservableProperty] private string userMessage;
        [ObservableProperty] private string responseText;
        [ObservableProperty] private bool isBusy;
        [ObservableProperty] private Services.AiModel selectedModel;
        [ObservableProperty] private string providerName;
        [ObservableProperty] private ImageSource selectedImage;
        private string _selectedImagePath;

        public ObservableCollection<Services.AiModel> AvailableModels { get; } = new();

        public ChatViewModel(OpenRouterService aiService, AiModelService modelService, SettingsService settingsService)
        {
            _aiService = aiService;
            _modelService = modelService;
            _settingsService = settingsService;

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
                        ResponseText = _modelService.LastDebugOutput;
                    }
                    else if (models == null || models.Count == 0)
                    {
                        ResponseText = "No models loaded — check your API key in Settings.";
                    }
                    else
                    {
                        ResponseText = $"Loaded {models.Count} models for {ProviderName}.";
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
        public async Task SendMessage()
        {
            if (string.IsNullOrWhiteSpace(UserMessage) && _selectedImagePath == null) return;
            if (SelectedModel == null)
            {
                ResponseText = "Please select a model first.";
                return;
            }

            IsBusy = true;
            ResponseText = "Thinking...";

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
                    ResponseText = $"Error: Please enter your {_settingsService.AiProvider} API key in Settings.";
                    return;
                }

                string result;
                if (_selectedImagePath != null)
                {
                    // Vision request with image
                    byte[] bytes = await File.ReadAllBytesAsync(_selectedImagePath);
                    string base64 = Convert.ToBase64String(bytes);
                    string mime = "image/jpeg"; // Simplified for example
                    string imageDataUrl = $"data:{mime};base64,{base64}";

                    result = await _aiService.AnalyzeImageAsync(
                        provider: _settingsService.AiProvider,
                        apiKey: apiKey,
                        model: SelectedModel.Id,
                        prompt: UserMessage ?? "Analyze this image",
                        imageUrl: imageDataUrl
                    );
                }
                else
                {
                    // Text-only request
                    result = await _aiService.GenerateTextAsync(
                        provider: _settingsService.AiProvider,
                        apiKey: apiKey,
                        model: SelectedModel.Id,
                        prompt: UserMessage
                    );
                }

                ResponseText = result;
            }
            catch (Exception ex)
            {
                ResponseText = $"Error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}
