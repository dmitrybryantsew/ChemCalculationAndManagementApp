using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Maui.Storage;

namespace ChemCalculationAndManagementApp.Services
{
    public partial class SettingsService : ObservableObject
    {
        private static readonly string DebugEnabledKey = "DebugEnabled";
        private static readonly string AiProviderKey = "AiProvider";
        private static readonly string ZaiApiKeyKey = "ZaiApiKey";

        private static SettingsService? _instance;
        public static SettingsService Instance => _instance ??= new SettingsService();

        public SettingsService()
        {
            // Load saved preference on initialization
            _debugEnabled = Preferences.Get(DebugEnabledKey, false);
            // Default to OpenRouter if not set
            _aiProvider = Preferences.Get(AiProviderKey, "OpenRouter");
            _zaiApiKey = Preferences.Get(ZaiApiKeyKey, string.Empty);
        }

        [ObservableProperty]
        private bool _debugEnabled;

        [ObservableProperty]
        private string _aiProvider; // Values: "OpenRouter" or "ZAI"

        [ObservableProperty]
        private string _zaiApiKey;

        partial void OnDebugEnabledChanged(bool value)
        {
            // Persist the setting whenever it changes
            Preferences.Set(DebugEnabledKey, value);
        }

        partial void OnAiProviderChanged(string value) => Preferences.Set(AiProviderKey, value);
        partial void OnZaiApiKeyChanged(string value) => Preferences.Set(ZaiApiKeyKey, value);
    }
}
