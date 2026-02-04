using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Maui.Storage;

namespace ChemCalculationAndManagementApp.Services
{
    public partial class SettingsService : ObservableObject, ISettingsService
    {
        private static readonly string DebugEnabledKey = "DebugEnabled";
        private static readonly string AiProviderKey = "AiProvider";
        private static readonly string ZaiApiKeyKey = "ZaiApiKey";
        private static readonly string ZaiSubscriptionModeKey = "ZaiSubscriptionMode";
        private static readonly string ChutesApiKeyKey = "ChutesApiKey";
        private static readonly string PhotoQualityKey = "PhotoQuality";
        private static readonly string MaxResolutionKey = "MaxResolution";

        private static SettingsService? _instance;
        public static SettingsService Instance => _instance ??= new SettingsService();

        public SettingsService()
        {
            // Load saved preference on initialization
            _debugEnabled = Preferences.Get(DebugEnabledKey, false);
            // Default to OpenRouter if not set
            _aiProvider = Preferences.Get(AiProviderKey, "OpenRouter");
            _zaiApiKey = Preferences.Get(ZaiApiKeyKey, string.Empty);
            _zaiSubscriptionMode = Preferences.Get(ZaiSubscriptionModeKey, false);
            _chutesApiKey = Preferences.Get(ChutesApiKeyKey, string.Empty);
            // Default: 75% quality, 1280px width/height (good balance for text readability)
            _photoQuality = Preferences.Get(PhotoQualityKey, 75);
            _maxResolution = Preferences.Get(MaxResolutionKey, 1280);
        }

        [ObservableProperty]
        private bool _debugEnabled;

        [ObservableProperty]
        private string _aiProvider; // Values: "OpenRouter", "ZAI", or "Chutes"

        [ObservableProperty]
        private string _zaiApiKey;

        [ObservableProperty]
        private bool _zaiSubscriptionMode; // True = Coding Plan, False = Standard Pay-As-You-Go

        [ObservableProperty]
        private string _chutesApiKey;

        [ObservableProperty]
        private int _photoQuality; // 1-100, default 75

        [ObservableProperty]
        private int _maxResolution; // Max dimension in pixels, default 1280

        partial void OnDebugEnabledChanged(bool value)
        {
            // Persist the setting whenever it changes
            Preferences.Set(DebugEnabledKey, value);
        }

        partial void OnAiProviderChanged(string value) => Preferences.Set(AiProviderKey, value);
        partial void OnZaiApiKeyChanged(string value) => Preferences.Set(ZaiApiKeyKey, value);
        partial void OnZaiSubscriptionModeChanged(bool value) => Preferences.Set(ZaiSubscriptionModeKey, value);
        partial void OnChutesApiKeyChanged(string value) => Preferences.Set(ChutesApiKeyKey, value);
        partial void OnPhotoQualityChanged(int value) => Preferences.Set(PhotoQualityKey, value);
        partial void OnMaxResolutionChanged(int value) => Preferences.Set(MaxResolutionKey, value);
    }
}
