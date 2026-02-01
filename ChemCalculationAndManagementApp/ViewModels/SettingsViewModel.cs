using CommunityToolkit.Mvvm.ComponentModel;
using ChemCalculationAndManagementApp.Services;

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        private readonly SettingsService _settingsService;

        public SettingsViewModel(SettingsService settingsService)
        {
            _settingsService = settingsService;

            // Subscribe to property changes from the service
            _settingsService.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(SettingsService.DebugEnabled))
                {
                    OnPropertyChanged(nameof(DebugEnabled));
                }
                if (e.PropertyName == nameof(SettingsService.AiProvider))
                {
                    OnPropertyChanged(nameof(IsOpenRouterSelected));
                    OnPropertyChanged(nameof(IsZaiSelected));
                }
                if (e.PropertyName == nameof(SettingsService.ZaiApiKey))
                {
                    OnPropertyChanged(nameof(ZaiApiKey));
                }
            };
        }

        public bool DebugEnabled
        {
            get => _settingsService.DebugEnabled;
            set => _settingsService.DebugEnabled = value;
        }

        public string ZaiApiKey
        {
            get => _settingsService.ZaiApiKey;
            set => _settingsService.ZaiApiKey = value;
        }

        public bool IsOpenRouterSelected
        {
            get => _settingsService.AiProvider == "OpenRouter";
            set
            {
                if (value)
                {
                    _settingsService.AiProvider = "OpenRouter";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsZaiSelected));
                }
            }
        }

        public bool IsZaiSelected
        {
            get => _settingsService.AiProvider == "ZAI";
            set
            {
                if (value)
                {
                    _settingsService.AiProvider = "ZAI";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsOpenRouterSelected));
                }
            }
        }
    }
}
