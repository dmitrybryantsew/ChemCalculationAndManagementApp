using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Models;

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

        [RelayCommand]
        public async Task LoadModels()
        {
            IsBusy = true;
            try
            {
                ProviderName = _settingsService.AiProvider; // Refresh provider name
                var models = await _modelService.GetModelsAsync();
                AvailableModels.Clear();
                foreach (var m in models) AvailableModels.Add(m);

                // Select first model by default
                if (AvailableModels.Count > 0) SelectedModel = AvailableModels[0];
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
                // Prepare Image (if any)
                string imageDataUrl = null;
                if (_selectedImagePath != null)
                {
                    byte[] bytes = await File.ReadAllBytesAsync(_selectedImagePath);
                    string base64 = Convert.ToBase64String(bytes);
                    string mime = "image/jpeg"; // Simplified for example
                    imageDataUrl = $"data:{mime};base64,{base64}";
                }

                string apiKey = _settingsService.AiProvider == "ZAI"
                    ? _settingsService.ZaiApiKey
                    : "OPENROUTER_API_KEY_REMOVED"; // Fallback/Default

                // For now, we require an image for this to work with the current AnalyzeImageAsync implementation
                // TODO: Extend OpenRouterService to support text-only chat
                if (_selectedImagePath == null)
                {
                    ResponseText = "Note: Text-only chat is not yet supported. Please select an image.";
                    IsBusy = false;
                    return;
                }

                string result = await _aiService.AnalyzeImageAsync(
                    provider: _settingsService.AiProvider,
                    apiKey: apiKey,
                    model: SelectedModel.Id,
                    prompt: UserMessage ?? "Analyze this image",
                    imageUrl: imageDataUrl
                );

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
