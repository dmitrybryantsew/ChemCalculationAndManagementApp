using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Retrieval;
using ChemCalculationAndManagementApp.Services.Tts;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;

#if WINDOWS && WHISPERNET_LOCAL
using Whisper;
#endif

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        private readonly SettingsService _settingsService;
        private readonly AiModelService _aiModelService;
        private readonly ITtsService _ttsService;
        private readonly BookLibrary _bookLibrary;
        private readonly ObservableCollection<string> _gpuAdapterOptions = new();
        private readonly ObservableCollection<AiModel> _multimodalTranscriptionModels = new();

        [ObservableProperty]
        private string _modelCacheStatus = string.Empty;

        private string _androidClientId = string.Empty;
        private string _iosClientId = string.Empty;
        private string _windowsClientId = string.Empty;
        private string _windowsClientSecret = string.Empty;
        private string _gitHubToken = string.Empty;
        private string _selectedGpuAdapterOption = "Auto (Default)";
        private AiModel? _selectedMultimodalTranscriptionModel;
        private string _ttsTestStatus = string.Empty;
        private string _bookLibrarySummary = "Checking the book library…";
        private string _bookLibraryFolders = string.Empty;
        private string _bookLibraryLoadErrors = string.Empty;
        private string _bookLibraryStatus = string.Empty;

        public SettingsViewModel(
            SettingsService settingsService,
            AiModelService aiModelService,
            ITtsService ttsService,
            BookLibrary bookLibrary)
        {
            _settingsService = settingsService;
            _aiModelService = aiModelService;
            _ttsService = ttsService;
            _bookLibrary = bookLibrary;
            _selectedTabIndex = 0;
            _gpuAdapterOptions.Add("Auto (Default)");
            SyncSelectedGpuAdapterOption();
#if WINDOWS
            _ = RefreshLocalWhisperGpuAdaptersAsync();
#endif

            // Started here rather than on page appearing, and not awaited: reading the library builds
            // the retrieval index, which is seconds of work on a phone, and the settings page must not
            // open behind a frozen frame. The summary fills in when it is ready.
            _ = RefreshBookLibraryAsync();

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
                    OnPropertyChanged(nameof(IsOpenAiProxySelected));
                    OnPropertyChanged(nameof(IsZaiSelected));
                    OnPropertyChanged(nameof(IsChutesSelected));
                }
                if (e.PropertyName == nameof(SettingsService.OpenRouterApiKey))
                {
                    OnPropertyChanged(nameof(OpenRouterApiKey));
                }
                if (e.PropertyName == nameof(SettingsService.OpenAiProxyApiKey))
                {
                    OnPropertyChanged(nameof(OpenAiProxyApiKey));
                }
                if (e.PropertyName == nameof(SettingsService.OpenAiProxyBaseUrl))
                {
                    OnPropertyChanged(nameof(OpenAiProxyBaseUrl));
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
                if (e.PropertyName == nameof(SettingsService.CompactModelNames))
                {
                    OnPropertyChanged(nameof(CompactModelNames));
                }
                if (e.PropertyName == nameof(SettingsService.HideModelsOlderThanMaxAge))
                {
                    OnPropertyChanged(nameof(HideModelsOlderThanMaxAge));
                }
                if (e.PropertyName == nameof(SettingsService.ModelMaxAgeDays))
                {
                    OnPropertyChanged(nameof(ModelMaxAgeDays));
                }
                if (e.PropertyName == nameof(SettingsService.ShowG4fProxyModels))
                {
                    OnPropertyChanged(nameof(ShowG4fProxyModels));
                }
                if (e.PropertyName == nameof(SettingsService.HiddenModelIds))
                {
                    OnPropertyChanged(nameof(HiddenModelIds));
                }
                if (e.PropertyName == nameof(SettingsService.TranscriptionProvider))
                {
                    OnPropertyChanged(nameof(IsTranscriptionProviderChutesSelected));
                    OnPropertyChanged(nameof(IsTranscriptionProviderOpenAiProxyMultimodalSelected));
                    OnPropertyChanged(nameof(IsTranscriptionProviderLocalSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperSelected));
                    OnPropertyChanged(nameof(IsOpenAiProxyMultimodalTranscriptionSelected));
                }
                if (e.PropertyName == nameof(SettingsService.TranscriptionMultimodalModel))
                {
                    OnPropertyChanged(nameof(TranscriptionMultimodalModel));
                    SyncSelectedMultimodalTranscriptionModel();
                }
                if (e.PropertyName == nameof(SettingsService.LocalWhisperEngine))
                {
                    OnPropertyChanged(nameof(IsLocalWhisperCpuSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperGpuSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperGpuEngineSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperAndroidSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperAndroidEngineSelected));
                }
                if (e.PropertyName == nameof(SettingsService.TranscriptionLanguage))
                {
                    OnPropertyChanged(nameof(TranscriptionLanguage));
                }
                if (e.PropertyName == nameof(SettingsService.LocalWhisperModelPath))
                {
                    OnPropertyChanged(nameof(LocalWhisperModelPath));
                }
                if (e.PropertyName == nameof(SettingsService.LocalWhisperGpuAdapter))
                {
                    OnPropertyChanged(nameof(LocalWhisperGpuAdapter));
                    SyncSelectedGpuAdapterOption();
                }
                if (e.PropertyName == nameof(SettingsService.LocalWhisperFallbackToChutes))
                {
                    OnPropertyChanged(nameof(LocalWhisperFallbackToChutes));
                }
                if (e.PropertyName == nameof(SettingsService.DefaultChatExportFormat))
                {
                    OnPropertyChanged(nameof(DefaultChatExportFormat));
                    OnPropertyChanged(nameof(IsExportFormatJson));
                    OnPropertyChanged(nameof(IsExportFormatMarkdown));
                }
                if (e.PropertyName == nameof(SettingsService.ShowConversationTokenTotal))
                {
                    OnPropertyChanged(nameof(ShowConversationTokenTotal));
                }
                if (e.PropertyName == nameof(SettingsService.ChatColorScheme))
                {
                    OnPropertyChanged(nameof(ChatColorScheme));
                    OnPropertyChanged(nameof(IsColorSchemeClassic));
                    OnPropertyChanged(nameof(IsColorSchemeForest));
                    OnPropertyChanged(nameof(IsColorSchemeSunset));
                    OnPropertyChanged(nameof(IsColorSchemeMono));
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
            GitHubToken = await _settingsService.GetGitHubTokenAsync();
            await RefreshMultimodalTranscriptionModelsAsync(forceRefresh: false);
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

        public string OpenRouterApiKey
        {
            get => _settingsService.OpenRouterApiKey;
            set => _settingsService.OpenRouterApiKey = value;
        }

        public string OpenAiProxyApiKey
        {
            get => _settingsService.OpenAiProxyApiKey;
            set => _settingsService.OpenAiProxyApiKey = value;
        }

        public string OpenAiProxyBaseUrl
        {
            get => _settingsService.OpenAiProxyBaseUrl;
            set => _settingsService.OpenAiProxyBaseUrl = value;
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

        public bool CompactModelNames
        {
            get => _settingsService.CompactModelNames;
            set => _settingsService.CompactModelNames = value;
        }

        public bool HideModelsOlderThanMaxAge
        {
            get => _settingsService.HideModelsOlderThanMaxAge;
            set => _settingsService.HideModelsOlderThanMaxAge = value;
        }

        public int ModelMaxAgeDays
        {
            get => _settingsService.ModelMaxAgeDays;
            set => _settingsService.ModelMaxAgeDays = Math.Max(1, value);
        }

        public bool ShowG4fProxyModels
        {
            get => _settingsService.ShowG4fProxyModels;
            set => _settingsService.ShowG4fProxyModels = value;
        }

        public string HiddenModelIds
        {
            get => _settingsService.HiddenModelIds;
            set => _settingsService.HiddenModelIds = value ?? string.Empty;
        }

        public string TranscriptionLanguage
        {
            get => _settingsService.TranscriptionLanguage;
            set => _settingsService.TranscriptionLanguage = (value ?? "en").Trim().ToLowerInvariant();
        }

        public string TranscriptionMultimodalModel
        {
            get => _settingsService.TranscriptionMultimodalModel;
            set => _settingsService.TranscriptionMultimodalModel = value ?? string.Empty;
        }

        // ====================================================================================
        // Speech (text to speech)
        // ====================================================================================

        /// <summary>
        /// Off by default. Reading every answer aloud is a strong behaviour to opt into — it takes
        /// over the device's audio — and a user who wants it will find the switch, while a user who
        /// does not would be startled by it on their first question.
        /// </summary>
        public bool TtsAutoSpeak
        {
            get => _settingsService.TtsAutoSpeak;
            set
            {
                if (_settingsService.TtsAutoSpeak == value)
                {
                    return;
                }

                _settingsService.TtsAutoSpeak = value;
                OnPropertyChanged();
            }
        }

        public bool IsTtsBackendPlatformSelected
        {
            get => !string.Equals(
                _settingsService.TtsBackend,
                TtsBuildOptions.SherpaBackend,
                StringComparison.OrdinalIgnoreCase);

            set
            {
                if (!value)
                {
                    return;
                }

                _settingsService.TtsBackend = TtsBuildOptions.PlatformBackend;
                NotifyTtsBackendChanged();
            }
        }

        public bool IsTtsBackendSherpaSelected
        {
            get => string.Equals(
                _settingsService.TtsBackend,
                TtsBuildOptions.SherpaBackend,
                StringComparison.OrdinalIgnoreCase);

            set
            {
                if (!value)
                {
                    return;
                }

                _settingsService.TtsBackend = TtsBuildOptions.SherpaBackend;
                NotifyTtsBackendChanged();
            }
        }

        /// <summary>
        /// Whether the sherpa option is offered at all. It is compiled out unless the build enables
        /// it, and showing a radio button for a backend that cannot exist is how a settings screen
        /// ends up lying about what the app can do.
        /// </summary>
        public bool IsSherpaTtsOptionVisible => TtsBuildOptions.SherpaAvailable;

        public string TtsModelDirectory
        {
            get => _settingsService.TtsModelDirectory;
            set
            {
                _settingsService.TtsModelDirectory = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TtsBackendStatus));
            }
        }

        public double TtsSpeed
        {
            get => _settingsService.TtsSpeed;
            set
            {
                // Clamped rather than validated: the slider cannot go outside the range, but a
                // settings file edited by hand can, and a speed of 0 would look like a broken voice.
                var clamped = Math.Clamp(value, 0.5, 2.0);

                if (Math.Abs(_settingsService.TtsSpeed - clamped) < 0.001)
                {
                    return;
                }

                _settingsService.TtsSpeed = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TtsSpeedLabel));
            }
        }

        public string TtsSpeedLabel => $"{_settingsService.TtsSpeed:F1}x";

        /// <summary>
        /// Says which voice will actually speak.
        ///
        /// Worth the space because the router falls back silently by design: a user who selected
        /// sherpa in a build that does not contain it, or with no voice model in the folder, would
        /// otherwise hear the device voice and conclude the setting does nothing.
        /// </summary>
        public string TtsBackendStatus
        {
            get
            {
                if (!IsTtsBackendSherpaSelected)
                {
                    return "Uses the device's built-in voice. Nothing to download.";
                }

                if (!TtsBuildOptions.SherpaAvailable)
                {
                    return "Sherpa is not included in this build; the device voice will be used instead.";
                }

                return string.IsNullOrWhiteSpace(TtsModelDirectory)
                    ? "No voice model folder set yet, so the device voice will be used."
                    : "Uses the sherpa-onnx voice model in the folder above.";
            }
        }

        /// <summary>Result of the last "Test voice" press. Empty until one is made.</summary>
        public string TtsTestStatus
        {
            get => _ttsTestStatus;
            private set => SetProperty(ref _ttsTestStatus, value);
        }

        private void NotifyTtsBackendChanged()
        {
            OnPropertyChanged(nameof(IsTtsBackendPlatformSelected));
            OnPropertyChanged(nameof(IsTtsBackendSherpaSelected));
            OnPropertyChanged(nameof(TtsBackendStatus));
        }

        // ====================================================================================
        // Book library
        // ====================================================================================

        /// <summary>How many books are searchable, and how much text that is.</summary>
        public string BookLibrarySummary
        {
            get => _bookLibrarySummary;
            private set => SetProperty(ref _bookLibrarySummary, value);
        }

        /// <summary>
        /// Where to put a corpus file.
        ///
        /// Shown because nothing else in the app reveals it, and "the app can't find my book" is what
        /// not knowing looks like. It is also the whole diagnostic for the retrieval test task: the
        /// agent's "the library is empty" message is otherwise the only signal, and it cannot say
        /// *which* folder was searched.
        /// </summary>
        public string BookLibraryFolders
        {
            get => _bookLibraryFolders;
            private set => SetProperty(ref _bookLibraryFolders, value);
        }

        /// <summary>
        /// Files that were found but would not parse.
        ///
        /// Surfaced rather than swallowed. A corpus that fails to load silently presents as "the app
        /// can't find anything in my book", which reads like a retrieval bug and is not one.
        /// </summary>
        public string BookLibraryLoadErrors
        {
            get => _bookLibraryLoadErrors;
            private set
            {
                if (SetProperty(ref _bookLibraryLoadErrors, value))
                {
                    OnPropertyChanged(nameof(HasBookLibraryLoadErrors));
                }
            }
        }

        public bool HasBookLibraryLoadErrors => !string.IsNullOrWhiteSpace(BookLibraryLoadErrors);

        /// <summary>Outcome of the last import or reload.</summary>
        public string BookLibraryStatus
        {
            get => _bookLibraryStatus;
            private set => SetProperty(ref _bookLibraryStatus, value);
        }

        /// <summary>
        /// Reads the library's state off the UI thread.
        ///
        /// The first access builds the BM25 index over every loaded book, which is seconds of
        /// tokenising on this class of device — so it cannot be a property getter that the binding
        /// evaluates while the page is opening.
        /// </summary>
        [RelayCommand]
        private async Task RefreshBookLibraryAsync()
        {
            try
            {
                var snapshot = await Task.Run(() =>
                {
                    var library = _bookLibrary;

                    return (
                        Books: library.BookCount,
                        Passages: library.PassageCount,
                        Errors: library.LoadErrors.ToList(),
                        Folders: library.Directories.ToList());
                });

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    BookLibrarySummary = snapshot.Books == 0
                        ? "No books loaded yet."
                        : $"{snapshot.Books} book(s), {snapshot.Passages:N0} searchable passages.";

                    BookLibraryFolders = string.Join("\n", snapshot.Folders);

                    BookLibraryLoadErrors = snapshot.Errors.Count == 0
                        ? string.Empty
                        : "Could not read: " + string.Join("; ", snapshot.Errors);
                });
            }
            catch (Exception ex)
            {
                BookLibraryStatus = $"Could not read the book library: {ex.Message}";
            }
        }

        /// <summary>
        /// Imports a corpus file the user picks.
        ///
        /// The picked <i>stream</i> is handed to the library rather than a path. On Android the picker
        /// returns a <c>content://</c> URI whose <c>FullPath</c> is not necessarily a readable file,
        /// and treating it as one is how this kind of import works on Windows and fails on the device.
        /// </summary>
        [RelayCommand]
        private async Task AddBookAsync()
        {
            try
            {
                var picked = await FilePicker.Default.PickAsync(new PickOptions
                {
                    PickerTitle = "Select a book corpus (.json)",
                    // Android filters by MIME type, and providers disagree about what a .json file is:
                    // Drive, some file managers and the Downloads provider report text/plain or
                    // application/octet-stream. Filtering on application/json alone shows an empty
                    // picker for a file that is right there, with no explanation. Being permissive is
                    // the safe direction here because the library parses before it copies — a wrong
                    // file produces a named parse error, not a silent import.
                    FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                    {
                        { DevicePlatform.Android, new[] { "application/json", "text/plain", "application/octet-stream", "*/*" } },
                        { DevicePlatform.WinUI, new[] { ".json" } }
                    })
                });

                if (picked is null)
                {
                    return;
                }

                BookLibraryStatus = "Importing…";

                var bookId = await Task.Run(async () =>
                {
                    using var stream = await picked.OpenReadAsync();
                    return _bookLibrary.Import(stream);
                });

                BookLibraryStatus = $"Imported '{bookId}'.";
                await RefreshBookLibraryAsync();
            }
            catch (Exception ex)
            {
                // A corpus that will not parse, a picker that returns nothing readable, a missing
                // storage permission — all of it belongs on screen, because the alternative is a
                // button that appears to do nothing.
                BookLibraryStatus = $"Import failed: {ex.Message}";
            }
        }

        /// <summary>
        /// Speaks a short sample so the setting can be judged without sending a chat message.
        ///
        /// Errors are reported here rather than swallowed: this button exists precisely to make the
        /// speech path observable, and a test that fails silently would be worse than no test at all.
        /// </summary>
        [RelayCommand]
        private async Task TestTtsAsync()
        {
            TtsTestStatus = "Speaking…";

            try
            {
                if (!_ttsService.IsAvailable)
                {
                    TtsTestStatus = "No speech backend is available on this device.";
                    return;
                }

                await _ttsService.SpeakAsync(
                    "This is the voice this app will use to read answers aloud.");

                TtsTestStatus = $"Spoken by: {_ttsService.BackendName}.";
            }
            catch (Exception ex)
            {
                TtsTestStatus = $"Speech failed: {ex.Message}";
            }
        }

        public ObservableCollection<AiModel> MultimodalTranscriptionModels => _multimodalTranscriptionModels;

        public AiModel? SelectedMultimodalTranscriptionModel
        {
            get => _selectedMultimodalTranscriptionModel;
            set
            {
                if (SetProperty(ref _selectedMultimodalTranscriptionModel, value) && value != null)
                {
                    TranscriptionMultimodalModel = value.Id;
                }
            }
        }

        public string LocalWhisperModelPath
        {
            get => _settingsService.LocalWhisperModelPath;
            set => _settingsService.LocalWhisperModelPath = value ?? string.Empty;
        }

        public string LocalWhisperEngine
        {
            get => _settingsService.LocalWhisperEngine;
            set
            {
                var normalized = (value ?? "CpuWhisperNet").Trim();
                if (normalized != "CpuWhisperNet" && normalized != "GpuWhisperNet" && normalized != "AndroidWhisperCpp")
                {
                    normalized = "CpuWhisperNet";
                }

                _settingsService.LocalWhisperEngine = normalized;
            }
        }

        public bool IsLocalWhisperCpuSelected
        {
            get => EffectiveLocalWhisperEngine == "CpuWhisperNet";
            set
            {
                if (value)
                {
                    LocalWhisperEngine = "CpuWhisperNet";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsLocalWhisperGpuSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperGpuEngineSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperAndroidSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperAndroidEngineSelected));
                }
            }
        }

        public bool IsLocalWhisperGpuSelected
        {
            get => EffectiveLocalWhisperEngine == "GpuWhisperNet";
            set
            {
                if (value)
                {
                    LocalWhisperEngine = "GpuWhisperNet";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsLocalWhisperCpuSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperGpuEngineSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperAndroidSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperAndroidEngineSelected));
                }
            }
        }

        public bool IsLocalWhisperGpuEngineSelected => EffectiveLocalWhisperEngine == "GpuWhisperNet";

        public bool IsLocalWhisperAndroidEngineSelected => EffectiveLocalWhisperEngine == "AndroidWhisperCpp";

        /// <summary>
        /// What will actually run, which is not always what is stored: a build with the Whisper.net
        /// switch on has no whisper.cpp bridge, so a stored <c>AndroidWhisperCpp</c> resolves to
        /// <c>CpuWhisperNet</c>. Reading the raw setting here would leave every radio unchecked.
        /// </summary>
        private string EffectiveLocalWhisperEngine =>
            Services.Transcription.TranscriptionBuildOptions.EffectiveEngine(_settingsService.LocalWhisperEngine);

        /// <summary>
        /// Whether the "CPU (Whisper.net)" engine option should be shown.
        ///
        /// Normally Windows-only, but a build made with -p:AndroidWhisperNetEnabled=true has no
        /// whisper.cpp bridge at all, so on Android Whisper.net <i>is</i> the local engine and the
        /// option has to appear. Offering an engine the build cannot load — or hiding the only one
        /// it can — is the failure this prevents.
        /// </summary>
        public bool IsLocalWhisperCpuOptionVisible =>
            DeviceInfo.Platform == DevicePlatform.WinUI
            || (DeviceInfo.Platform == DevicePlatform.Android
                && Services.Transcription.TranscriptionBuildOptions.AndroidUsesWhisperNet);

        /// <summary>
        /// Whether the Android whisper.cpp option should be shown: only in builds that still ship
        /// the JNI bridge.
        /// </summary>
        public bool IsLocalWhisperAndroidCppOptionVisible =>
            DeviceInfo.Platform == DevicePlatform.Android
            && Services.Transcription.TranscriptionBuildOptions.AndroidUsesWhisperCpp;

        public bool IsLocalWhisperGpuOptionVisible => DeviceInfo.Platform == DevicePlatform.WinUI;

        public bool IsLocalWhisperAndroidSelected
        {
            get => EffectiveLocalWhisperEngine == "AndroidWhisperCpp";
            set
            {
                if (value)
                {
                    LocalWhisperEngine = "AndroidWhisperCpp";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsLocalWhisperCpuSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperGpuSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperGpuEngineSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperAndroidEngineSelected));
                }
            }
        }

        public string LocalWhisperGpuAdapter
        {
            get => _settingsService.LocalWhisperGpuAdapter;
            set
            {
                _settingsService.LocalWhisperGpuAdapter = value ?? string.Empty;
                SyncSelectedGpuAdapterOption();
            }
        }

        public bool LocalWhisperFallbackToChutes
        {
            get => _settingsService.LocalWhisperFallbackToChutes;
            set => _settingsService.LocalWhisperFallbackToChutes = value;
        }

        public ObservableCollection<string> GpuAdapterOptions => _gpuAdapterOptions;

        public string SelectedGpuAdapterOption
        {
            get => _selectedGpuAdapterOption;
            set
            {
                if (SetProperty(ref _selectedGpuAdapterOption, value))
                {
                    LocalWhisperGpuAdapter = value == "Auto (Default)" ? string.Empty : (value ?? string.Empty);
                }
            }
        }

        public bool IsTranscriptionProviderChutesSelected
        {
            get => _settingsService.TranscriptionProvider == "Chutes";
            set
            {
                if (value)
                {
                    _settingsService.TranscriptionProvider = "Chutes";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsTranscriptionProviderOpenAiProxyMultimodalSelected));
                    OnPropertyChanged(nameof(IsTranscriptionProviderLocalSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperSelected));
                    OnPropertyChanged(nameof(IsOpenAiProxyMultimodalTranscriptionSelected));
                }
            }
        }

        public bool IsTranscriptionProviderOpenAiProxyMultimodalSelected
        {
            get => _settingsService.TranscriptionProvider == "OpenAIProxyMultimodal";
            set
            {
                if (value)
                {
                    _settingsService.TranscriptionProvider = "OpenAIProxyMultimodal";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsTranscriptionProviderChutesSelected));
                    OnPropertyChanged(nameof(IsTranscriptionProviderLocalSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperSelected));
                    OnPropertyChanged(nameof(IsOpenAiProxyMultimodalTranscriptionSelected));
                }
            }
        }

        public bool IsTranscriptionProviderLocalSelected
        {
            get => _settingsService.TranscriptionProvider == "LocalWhisper";
            set
            {
                if (value)
                {
                    _settingsService.TranscriptionProvider = "LocalWhisper";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsTranscriptionProviderChutesSelected));
                    OnPropertyChanged(nameof(IsTranscriptionProviderOpenAiProxyMultimodalSelected));
                    OnPropertyChanged(nameof(IsLocalWhisperSelected));
                    OnPropertyChanged(nameof(IsOpenAiProxyMultimodalTranscriptionSelected));
                }
            }
        }

        public bool IsLocalWhisperSelected => _settingsService.TranscriptionProvider == "LocalWhisper";

        public bool IsOpenAiProxyMultimodalTranscriptionSelected => _settingsService.TranscriptionProvider == "OpenAIProxyMultimodal";

        public string DefaultChatExportFormat
        {
            get => _settingsService.DefaultChatExportFormat;
            set
            {
                var normalized = (value ?? "json").Trim().ToLowerInvariant();
                if (normalized != "json" && normalized != "md")
                {
                    normalized = "json";
                }

                _settingsService.DefaultChatExportFormat = normalized;
                OnPropertyChanged(nameof(IsExportFormatJson));
                OnPropertyChanged(nameof(IsExportFormatMarkdown));
            }
        }

        public bool IsExportFormatJson
        {
            get => DefaultChatExportFormat == "json";
            set
            {
                if (value)
                {
                    DefaultChatExportFormat = "json";
                }
            }
        }

        public bool IsExportFormatMarkdown
        {
            get => DefaultChatExportFormat == "md";
            set
            {
                if (value)
                {
                    DefaultChatExportFormat = "md";
                }
            }
        }

        public bool ShowConversationTokenTotal
        {
            get => _settingsService.ShowConversationTokenTotal;
            set => _settingsService.ShowConversationTokenTotal = value;
        }

        public string ChatColorScheme
        {
            get => _settingsService.ChatColorScheme;
            set
            {
                var normalized = (value ?? "classic").Trim().ToLowerInvariant();
                if (normalized != "classic" && normalized != "forest" && normalized != "sunset" && normalized != "mono")
                {
                    normalized = "classic";
                }

                _settingsService.ChatColorScheme = normalized;
                OnPropertyChanged(nameof(IsColorSchemeClassic));
                OnPropertyChanged(nameof(IsColorSchemeForest));
                OnPropertyChanged(nameof(IsColorSchemeSunset));
                OnPropertyChanged(nameof(IsColorSchemeMono));
            }
        }

        public bool IsColorSchemeClassic
        {
            get => ChatColorScheme == "classic";
            set { if (value) ChatColorScheme = "classic"; }
        }

        public bool IsColorSchemeForest
        {
            get => ChatColorScheme == "forest";
            set { if (value) ChatColorScheme = "forest"; }
        }

        public bool IsColorSchemeSunset
        {
            get => ChatColorScheme == "sunset";
            set { if (value) ChatColorScheme = "sunset"; }
        }

        public bool IsColorSchemeMono
        {
            get => ChatColorScheme == "mono";
            set { if (value) ChatColorScheme = "mono"; }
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

        public string GitHubToken
        {
            get => _gitHubToken;
            set
            {
                if (SetProperty(ref _gitHubToken, value))
                {
                    _ = _settingsService.SetGitHubTokenAsync(value);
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
                    OnPropertyChanged(nameof(IsOpenAiProxySelected));
                    OnPropertyChanged(nameof(IsZaiSelected));
                    OnPropertyChanged(nameof(IsChutesSelected));
                }
            }
        }

        public bool IsOpenAiProxySelected
        {
            get => _settingsService.AiProvider == "OpenAIProxy";
            set
            {
                if (value)
                {
                    _settingsService.AiProvider = "OpenAIProxy";
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsOpenRouterSelected));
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
                    OnPropertyChanged(nameof(IsOpenAiProxySelected));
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
                    OnPropertyChanged(nameof(IsOpenAiProxySelected));
                    OnPropertyChanged(nameof(IsZaiSelected));
                }
            }
        }

        [RelayCommand]
        public async Task PreloadModels()
        {
            ModelCacheStatus = "Refreshing models...";
            var result = await _aiModelService.PreloadModelsAsync();
            ModelCacheStatus = result.success
                ? $"OK: {result.message}"
                : $"Warning: {result.message}";
        }

        [RelayCommand]
        private Task RefreshMultimodalTranscriptionModels()
            => RefreshMultimodalTranscriptionModelsAsync(forceRefresh: true);

        [RelayCommand]
        private async Task PickLocalWhisperModelAsync()
        {
            try
            {
                var fileResult = await FilePicker.Default.PickAsync(new PickOptions
                {
                    PickerTitle = "Select Whisper model file"
                });

                if (fileResult != null && !string.IsNullOrWhiteSpace(fileResult.FullPath))
                {
                    LocalWhisperModelPath = fileResult.FullPath;

                    // This path is persisted and re-checked with File.Exists when the engine loads, so
                    // it has to outlive the session. On Android, FileResult.FullPath is a real rooted
                    // path — MAUI's EnsurePhysicalPath falls back to *copying* the content into the app
                    // cache when it cannot resolve the original (dotnet/maui,
                    // FileSystemUtils.android.cs). A cache copy is readable now and can be purged later,
                    // and for a Whisper model that copy is also hundreds of megabytes the user did not
                    // ask to duplicate. Nothing can be done from here — the picker has already returned
                    // — so say so, rather than letting it surface later as an unexplained
                    // "model not found" that reads like a broken engine.
                    if (IsUnderDirectory(fileResult.FullPath, FileSystem.CacheDirectory))
                    {
                        ModelCacheStatus =
                            "Warning: this file could not be opened in place, so it was copied into the " +
                            "app cache. Copy the model to permanent storage and enter its path manually " +
                            "instead — the cache copy may be deleted and uses extra space.";
                    }
                }
            }
            catch (Exception ex)
            {
                ModelCacheStatus = $"Warning: Failed to pick model file ({ex.Message})";
            }
        }

        /// <summary>
        /// True when <paramref name="path"/> sits inside <paramref name="directory"/>.
        ///
        /// String prefixing rather than <c>Path.GetRelativePath</c> or a <c>Uri</c> comparison: the two
        /// inputs can come from different worlds here (a picker path and <c>FileSystem.CacheDirectory</c>),
        /// and this is used to decide whether to show a warning, not to enforce a boundary. A false
        /// negative costs a missing warning; a false positive costs one line of text. It must not throw
        /// on a malformed path.
        /// </summary>
        private static bool IsUnderDirectory(string path, string directory)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(directory))
            {
                return false;
            }

            var root = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;

            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        [RelayCommand]
        private void ClearLocalWhisperModelPath()
        {
            LocalWhisperModelPath = string.Empty;
        }

        [RelayCommand]
        private Task RefreshLocalWhisperGpuAdaptersAsync()
        {
#if WINDOWS && WHISPERNET_LOCAL
            try
            {
                var adapters = Library.listGraphicAdapters();
                _gpuAdapterOptions.Clear();
                _gpuAdapterOptions.Add("Auto (Default)");
                foreach (var adapter in adapters)
                {
                    if (!string.IsNullOrWhiteSpace(adapter))
                    {
                        _gpuAdapterOptions.Add(adapter);
                    }
                }

                SyncSelectedGpuAdapterOption();
                ModelCacheStatus = $"GPU adapters detected: {adapters.Length}";
            }
            catch (Exception ex)
            {
                ModelCacheStatus = $"Warning: Failed to list GPU adapters ({ex.Message})";
            }
#elif WINDOWS
            ModelCacheStatus = "GPU adapter listing is unavailable: this build was produced without the WhisperNet reference.";
#else
            ModelCacheStatus = "GPU adapter listing is available on Windows only.";
#endif

            return Task.CompletedTask;
        }

        private void SyncSelectedGpuAdapterOption()
        {
            var current = _settingsService.LocalWhisperGpuAdapter?.Trim() ?? string.Empty;
            var selected = string.IsNullOrWhiteSpace(current) ? "Auto (Default)" : current;
            if (!_gpuAdapterOptions.Contains(selected))
            {
                if (!string.IsNullOrWhiteSpace(current))
                {
                    _gpuAdapterOptions.Add(current);
                }
            }

            _selectedGpuAdapterOption = selected;
            OnPropertyChanged(nameof(SelectedGpuAdapterOption));
        }

        private async Task RefreshMultimodalTranscriptionModelsAsync(bool forceRefresh)
        {
            try
            {
                var models = await _aiModelService.GetModelsForProviderAsync("OpenAIProxy", forceRefresh);
                var multimodalModels = models
                    .Where(AiModelCapabilities.IsMultimodalInputCandidate)
                    .GroupBy(model => model.Id, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First())
                    .OrderBy(model => model.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (multimodalModels.Count == 0 && !string.IsNullOrWhiteSpace(TranscriptionMultimodalModel))
                {
                    multimodalModels.Add(new AiModel
                    {
                        Id = TranscriptionMultimodalModel,
                        Name = TranscriptionMultimodalModel,
                        Provider = "OpenAIProxy"
                    });
                }

                _multimodalTranscriptionModels.Clear();
                foreach (var model in multimodalModels)
                {
                    _multimodalTranscriptionModels.Add(model);
                }

                SyncSelectedMultimodalTranscriptionModel();
                ModelCacheStatus = $"Loaded {_multimodalTranscriptionModels.Count} multimodal proxy model candidate(s).";
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrWhiteSpace(TranscriptionMultimodalModel) &&
                    !_multimodalTranscriptionModels.Any(model => string.Equals(model.Id, TranscriptionMultimodalModel, StringComparison.OrdinalIgnoreCase)))
                {
                    _multimodalTranscriptionModels.Add(new AiModel
                    {
                        Id = TranscriptionMultimodalModel,
                        Name = TranscriptionMultimodalModel,
                        Provider = "OpenAIProxy"
                    });
                    SyncSelectedMultimodalTranscriptionModel();
                }

                ModelCacheStatus = $"Warning: Failed to load proxy multimodal models ({ex.Message})";
            }
        }

        private void SyncSelectedMultimodalTranscriptionModel()
        {
            var selected = _multimodalTranscriptionModels.FirstOrDefault(model =>
                string.Equals(model.Id, TranscriptionMultimodalModel, StringComparison.OrdinalIgnoreCase));

            if (selected == null && !string.IsNullOrWhiteSpace(TranscriptionMultimodalModel))
            {
                selected = new AiModel
                {
                    Id = TranscriptionMultimodalModel,
                    Name = TranscriptionMultimodalModel,
                    Provider = "OpenAIProxy"
                };
                _multimodalTranscriptionModels.Add(selected);
            }

            _selectedMultimodalTranscriptionModel = selected;
            OnPropertyChanged(nameof(SelectedMultimodalTranscriptionModel));
        }
    }
}
