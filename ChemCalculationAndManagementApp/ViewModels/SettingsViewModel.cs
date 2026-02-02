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
                    OnPropertyChanged(nameof(IsChutesSelected));
                }
                if (e.PropertyName == nameof(SettingsService.ZaiApiKey))
                {
                    OnPropertyChanged(nameof(ZaiApiKey));
                }
                if (e.PropertyName == nameof(SettingsService.ZaiSubscriptionMode))
                {
                    OnPropertyChanged(nameof(ZaiSubscriptionMode));
                }
                if (e.PropertyName == nameof(SettingsService.PhotoQuality))
                {
                    OnPropertyChanged(nameof(PhotoQuality));
                }
                if (e.PropertyName == nameof(SettingsService.MaxResolution))
                {
                    OnPropertyChanged(nameof(MaxResolution));
                }
                if (e.PropertyName == nameof(SettingsService.ChutesApiKey))
                {
                    OnPropertyChanged(nameof(ChutesApiKey));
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

        public bool ZaiSubscriptionMode
        {
            get => _settingsService.ZaiSubscriptionMode;
            set => _settingsService.ZaiSubscriptionMode = value;
        }

        public int PhotoQuality
        {
            get => _settingsService.PhotoQuality;
            set => _settingsService.PhotoQuality = value;
        }

        public int MaxResolution
        {
            get => _settingsService.MaxResolution;
            set => _settingsService.MaxResolution = value;
        }

        public string ChutesApiKey
        {
            get => _settingsService.ChutesApiKey;
            set => _settingsService.ChutesApiKey = value;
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
                    OnPropertyChanged(nameof(IsChutesSelected));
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
                    OnPropertyChanged(nameof(IsChutesSelected));
                }
            }
        }

        public bool IsChutesSelected
        {
            get => _settingsService.AiProvider == "Chutes";
            set
            {
                if (value)
                {
                    _settingsService.AiProvider = "Chutes";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsOpenRouterSelected));
                    OnPropertyChanged(nameof(IsZaiSelected));
                }
            }
        }
    }
}
