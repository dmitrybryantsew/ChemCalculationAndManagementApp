using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChemCalculationAndManagementApp.Services;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        private readonly SettingsService _settingsService;

        private string _androidClientId = string.Empty;
        private string _iosClientId = string.Empty;
        private string _windowsClientId = string.Empty;
        private string _windowsClientSecret = string.Empty;

        public SettingsViewModel(SettingsService settingsService)
        {
            _settingsService = settingsService;
            _selectedTabIndex = 0;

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

        [ObservableProperty]
        private int _selectedTabIndex;

        public bool IsGeneralTabSelected => SelectedTabIndex == 0;
        public bool IsCameraTabSelected => SelectedTabIndex == 1;
        public bool IsAiTabSelected => SelectedTabIndex == 2;
        public bool IsIntegrationsTabSelected => SelectedTabIndex == 3;

        partial void OnSelectedTabIndexChanged(int value)
        {
            OnPropertyChanged(nameof(IsGeneralTabSelected));
            OnPropertyChanged(nameof(IsCameraTabSelected));
            OnPropertyChanged(nameof(IsAiTabSelected));
            OnPropertyChanged(nameof(IsIntegrationsTabSelected));
        }

        [RelayCommand]
        private void SelectTab(string? parameter)
        {
            if (!int.TryParse(parameter, out var index))
            {
                return;
            }

            if (index < 0 || index > 3)
            {
                return;
            }

            SelectedTabIndex = index;
        }

        public async Task InitializeAsync()
        {
            AndroidClientId = await _settingsService.GetGoogleOAuthAndroidClientIdAsync();
            IosClientId = await _settingsService.GetGoogleOAuthIosClientIdAsync();
            WindowsClientId = await _settingsService.GetGoogleOAuthWindowsClientIdAsync();
            WindowsClientSecret = await _settingsService.GetGoogleOAuthWindowsClientSecretAsync();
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

        public string AndroidClientId
        {
            get => _androidClientId;
            set
            {
                if (SetProperty(ref _androidClientId, value))
                {
                    _ = _settingsService.SetGoogleOAuthAndroidClientIdAsync(value);
                }
            }
        }

        public string IosClientId
        {
            get => _iosClientId;
            set
            {
                if (SetProperty(ref _iosClientId, value))
                {
                    _ = _settingsService.SetGoogleOAuthIosClientIdAsync(value);
                }
            }
        }

        public string WindowsClientId
        {
            get => _windowsClientId;
            set
            {
                if (SetProperty(ref _windowsClientId, value))
                {
                    _ = _settingsService.SetGoogleOAuthWindowsClientIdAsync(value);
                }
            }
        }

        public string WindowsClientSecret
        {
            get => _windowsClientSecret;
            set
            {
                if (SetProperty(ref _windowsClientSecret, value))
                {
                    _ = _settingsService.SetGoogleOAuthWindowsClientSecretAsync(value);
                }
            }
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
