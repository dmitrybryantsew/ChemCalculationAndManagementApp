using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using ChemCalculationAndManagementApp.Services;
using ChemCalculationAndManagementApp.Services.Llm;
using ChemCalculationAndManagementApp.Services.Llm.Agent;
using ChemCalculationAndManagementApp.Services.Llm.Models;
using ChemCalculationAndManagementApp.Services.Tts;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Data;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class ChatViewModel : ObservableObject
    {
        private readonly OpenRouterService _aiService;
        private readonly LocalAgentService _agentService;
        private readonly AiModelService _modelService;
        private readonly SettingsService _settingsService;
        private readonly IChatRepository _chatRepository = default!;
        private readonly IClipboardService _clipboardService;

        /// <summary>
        /// The speech router, not a backend.
        ///
        /// Which voice speaks is a settings question that changes while the app runs — a voice model
        /// gets downloaded, a device turns out to have no engine — so holding a backend here would
        /// pin the choice at construction and leave the setting doing nothing until a restart.
        /// </summary>
        private readonly ITtsService _ttsService;

        [ObservableProperty] private string userMessage = string.Empty;
        [ObservableProperty] private string attachedTextContent = string.Empty;
        [ObservableProperty] private string attachedTextFileName = string.Empty;
        [ObservableProperty] private bool isBusy;
        [ObservableProperty] private Services.AiModel selectedModel = default!;

        /// <summary>
        /// What the agent is doing right now, shown under the input row while a turn runs.
        ///
        /// Empty means nothing is shown. This is a page-level line rather than something on the
        /// assistant message on purpose: <c>MessageViewModel.ThinkingContent</c> looks like the
        /// natural host, but it is persisted as though it were the model's own reasoning, so writing
        /// "Working out what to do…" there would store it as part of the conversation.
        ///
        /// The wording comes from <see cref="AgentStageText"/>, which is unit-tested — this class is
        /// excluded from the test project.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasAgentStatus))]
        private string agentStatusText = string.Empty;

        /// <summary>Whether the status line should be visible at all.</summary>
        public bool HasAgentStatus => !string.IsNullOrWhiteSpace(AgentStatusText);
        [ObservableProperty] private string providerName = string.Empty;
        [ObservableProperty] private bool isSearchPanelVisible;
        [ObservableProperty] private string searchQuery = string.Empty;
        [ObservableProperty] private string searchStatusText = string.Empty;

        private readonly List<SearchHit> _searchHits = new();
        private int _searchCursor = -1;
        private CancellationTokenSource? _searchDebounceCts;
        private const int SearchDebounceMilliseconds = 400;

        // Track conversation object reference changes for debugging
        private int _currentConversationObjectId = 0;
        private Conversation _currentConversation = default!;
        partial void OnCurrentConversationChanging(Conversation value)
        {
            System.Diagnostics.Debug.WriteLine($"[CurrentConversation] ===== CHANGING =====");
            System.Diagnostics.Debug.WriteLine($"[CurrentConversation] OLD: ObjectId={_currentConversationObjectId}, Id={_currentConversation?.Id ?? -1}, Title='{_currentConversation?.Title ?? "null"}'");
            System.Diagnostics.Debug.WriteLine($"[CurrentConversation] NEW: ObjectId={value?.GetHashCode() ?? 0}, Id={value?.Id ?? -1}, Title='{value?.Title ?? "null"}'");
            System.Diagnostics.Debug.WriteLine($"[CurrentConversation] Change reason: {(value == null ? "Setting to null (new conversation)" : $"Loading conversation {value.Id}")}");
        }
        partial void OnCurrentConversationChanged(Conversation value)
        {
            _currentConversationObjectId = value?.GetHashCode() ?? 0;
            System.Diagnostics.Debug.WriteLine($"[CurrentConversation] ===== CHANGED =====");
            System.Diagnostics.Debug.WriteLine($"[CurrentConversation] CurrentObjectId={_currentConversationObjectId}, Id={value?.Id ?? -1}, Title='{value?.Title ?? "null"}'");
        }

        [ObservableProperty] private Conversation currentConversation = default!;

        // Keep strong references to prevent GC from clearing the image preview
        private ImageSource? _selectedImage;
        private string _selectedImagePath = string.Empty;
        // Cached FileImageSource that persists better than recreated ImageSource
        private FileImageSource? _cachedFileImageSource;

        public ImageSource? SelectedImage
        {
            get
            {
                // If we have a cached source but _selectedImage is null, recreate it
                if (_selectedImage == null && _cachedFileImageSource != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Getter: Recreating ImageSource from cached FileImageSource");
                    _selectedImage = _cachedFileImageSource;
                }

                if (_selectedImage == null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Getter: returning null, _selectedImagePath is {(!string.IsNullOrEmpty(_selectedImagePath) ? $"SET ({_selectedImagePath})" : "EMPTY")}");
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Getter: returning ImageSource, Type={_selectedImage.GetType().Name}");
                }

                return _selectedImage;
            }
            set
            {
                System.Diagnostics.Debug.WriteLine($"[SelectedImage] Setter: NewValue={(value == null ? "null" : value.GetType().Name)}, OldValue={(_selectedImage == null ? "null" : "set")}, Thread={Thread.CurrentThread.ManagedThreadId}, IsMainThread={MainThread.IsMainThread}");

                _selectedImage = value;

                // Cache FileImageSource for persistence
                if (value is FileImageSource fileImageSource)
                {
                    _cachedFileImageSource = fileImageSource;
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Cached FileImageSource for persistence");
                }
                else if (value == null)
                {
                    _cachedFileImageSource = null;
                    System.Diagnostics.Debug.WriteLine($"[SelectedImage] Cleared cached FileImageSource");
                }

                OnPropertyChanged(nameof(SelectedImage));
                OnPropertyChanged(nameof(HasImage));

                System.Diagnostics.Debug.WriteLine($"[SelectedImage] Property change notifications sent, HasImage={HasImage}");
            }
        }

        /// <summary>
        /// Helper property to bind to for image visibility
        /// </summary>
        public bool HasImage => _selectedImage != null || !string.IsNullOrEmpty(_selectedImagePath);
        public bool HasTextAttachment => !string.IsNullOrWhiteSpace(AttachedTextContent);
        public string AttachedTextSummary =>
            HasTextAttachment
                ? $"{(string.IsNullOrWhiteSpace(AttachedTextFileName) ? "Attached text" : AttachedTextFileName)} ({AttachedTextContent.Length:N0} chars)"
                : string.Empty;

        public ObservableCollection<Services.AiModel> AvailableModels { get; } = new();
        public ObservableCollection<MessageViewModel> Messages { get; } = new();

        public bool DebugEnabled => _settingsService.DebugEnabled;
        public bool ShowConversationTokenTotal => _settingsService.ShowConversationTokenTotal;
        public int TotalConversationTokens => Messages
            .Where(m => m.Role != MessageRole.System)
            .Sum(m =>
            {
                var entity = m.GetEntity();
                if (entity.TokenCount > 0)
                {
                    return entity.TokenCount;
                }

                return EstimateTokens(m.Content) + EstimateTokens(m.ThinkingContent);
            });
        public string TotalConversationTokensText => $"All tokens: {TotalConversationTokens:N0}";

        public ChatViewModel(
            OpenRouterService aiService,
            AiModelService modelService,
            SettingsService settingsService,
            IChatRepository chatRepository,
            IClipboardService clipboardService,
            LocalAgentService agentService,
            ITtsService ttsService)
        {
            _aiService = aiService;
            _modelService = modelService;
            _settingsService = settingsService;
            _chatRepository = chatRepository;
            _clipboardService = clipboardService;
            _agentService = agentService;
            _ttsService = ttsService;

            ProviderName = _settingsService.AiProvider;
            _settingsService.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(SettingsService.DebugEnabled))
                {
                    OnPropertyChanged(nameof(DebugEnabled));
                }
                if (e.PropertyName == nameof(SettingsService.ShowConversationTokenTotal))
                {
                    OnPropertyChanged(nameof(ShowConversationTokenTotal));
                }
                if (e.PropertyName == nameof(SettingsService.ChatColorScheme))
                {
                    ApplyColorSchemeToAllMessages();
                }
                if (e.PropertyName == nameof(SettingsService.AiProvider))
                {
                    ProviderName = _settingsService.AiProvider;
                }
            };
            Messages.CollectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(TotalConversationTokens));
                OnPropertyChanged(nameof(TotalConversationTokensText));
                RefreshSearchMatches();
            };
            System.Diagnostics.Debug.WriteLine($"[ChatViewModel] ===== ChatViewModel CONSTRUCTOR =====");
            System.Diagnostics.Debug.WriteLine($"[ChatViewModel] Provider: {ProviderName}");
            System.Diagnostics.Debug.WriteLine($"[ChatViewModel] Repository initialized: {_chatRepository != null}");
            System.Diagnostics.Debug.WriteLine($"[ChatViewModel] ===== CONSTRUCTOR END =====");
        }

        partial void OnAttachedTextContentChanged(string value)
        {
            OnPropertyChanged(nameof(HasTextAttachment));
            OnPropertyChanged(nameof(AttachedTextSummary));
        }

        partial void OnAttachedTextFileNameChanged(string value)
        {
            OnPropertyChanged(nameof(AttachedTextSummary));
        }

        /// <summary>
        /// Mirrors the selected cloud model into settings.
        ///
        /// The agent builds its requests without a <c>Model</c> — it has no notion of one — so the
        /// cloud backend resolves the id from here. Without this the cloud agent path can only
        /// throw "no cloud model id supplied", because the selection otherwise lives only in this
        /// ViewModel. It is also the same model the non-agent cloud path sends, so the two agree.
        /// </summary>
        partial void OnSelectedModelChanged(Services.AiModel value)
        {
            _settingsService.LastCloudModelId = value?.Id ?? string.Empty;
        }

        public void SetTextAttachment(string fileName, string content)
        {
            AttachedTextFileName = fileName ?? string.Empty;
            AttachedTextContent = content ?? string.Empty;
        }

        partial void OnSearchQueryChanged(string value)
        {
            _ = ApplySearchQueryWithDebounceAsync(value);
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
        public async Task DumpDatabaseState()
        {
            try
            {
                var summary = await _chatRepository.DumpDatabaseStateAsync();
                AddSystemMessage($"[DB Dump] {summary}");

                if (CurrentConversation?.Id > 0)
                {
                    var convoId = CurrentConversation.Id;
                    var messages = await _chatRepository.GetMessagesAsync(convoId);
                    var emptyCount = messages.Count(m => string.IsNullOrWhiteSpace(m.Content));
                    AddSystemMessage($"[DB Dump] Conversation {convoId}: Messages={messages.Count}, EmptyContent={emptyCount}");

                    var lastMessages = messages
                        .OrderByDescending(m => m.Id)
                        .Take(5)
                        .Select(m => $"Id={m.Id}, Role={m.Role}, ContentLen={m.Content?.Length ?? 0}")
                        .ToList();

                    if (lastMessages.Count > 0)
                    {
                        AddSystemMessage($"[DB Dump] Last {lastMessages.Count}: {string.Join(" | ", lastMessages)}");
                    }
                    else
                    {
                        AddSystemMessage($"[DB Dump] Conversation {convoId} has no messages in DB.");
                    }
                }
            }
            catch (Exception ex)
            {
                AddSystemMessage($"[DB Dump Error] {ex.GetType().Name}: {ex.Message}");
            }
        }

        [RelayCommand]
        public async Task PickImage()
        {
            System.Diagnostics.Debug.WriteLine("[PickImage] ===== START =====");
            System.Diagnostics.Debug.WriteLine("[PickImage] Opening file picker");
            var result = await FilePicker.PickAsync(new PickOptions { FileTypes = FilePickerFileType.Images });
            if (result != null)
            {
                _selectedImagePath = result.FullPath;
                System.Diagnostics.Debug.WriteLine($"[PickImage] File picked: {_selectedImagePath}");

                // Use FileImageSource for better persistence
                var fileImageSource = new FileImageSource { File = _selectedImagePath };
                _cachedFileImageSource = fileImageSource;
                SelectedImage = fileImageSource;

                System.Diagnostics.Debug.WriteLine($"[PickImage] Image selected: {_selectedImagePath}, FileImageSource created, Type={SelectedImage?.GetType().Name}");
                System.Diagnostics.Debug.WriteLine($"[PickImage] File exists: {File.Exists(_selectedImagePath)}");
                System.Diagnostics.Debug.WriteLine($"[PickImage] HasImage={HasImage}");
            }
            else
            {
                System.Diagnostics.Debug.WriteLine("[PickImage] No image selected (user cancelled)");
            }
            System.Diagnostics.Debug.WriteLine("[PickImage] ===== END =====");
        }

        [RelayCommand]
        public void ClearImage()
        {
            System.Diagnostics.Debug.WriteLine("[ClearImage] ===== START =====");
            System.Diagnostics.Debug.WriteLine($"[ClearImage] Current state before clear: Path='{_selectedImagePath}', SelectedImage={(SelectedImage == null ? "null" : "set")}, Cached={(_cachedFileImageSource == null ? "null" : "set")}, HasImage={HasImage}");
            System.Diagnostics.Debug.WriteLine("[ClearImage] Clearing selected image");
            _selectedImagePath = string.Empty;
            _cachedFileImageSource = null;
            SelectedImage = null;
            System.Diagnostics.Debug.WriteLine($"[ClearImage] Image cleared: Path is empty={string.IsNullOrEmpty(_selectedImagePath)}, ImageSource is null={SelectedImage == null}, Cached is null={_cachedFileImageSource == null}, HasImage={HasImage}");
            System.Diagnostics.Debug.WriteLine("[ClearImage] ===== END =====");
        }

        [RelayCommand]
        public void ClearTextAttachment()
        {
            AttachedTextFileName = string.Empty;
            AttachedTextContent = string.Empty;
        }

        /// <summary>
        /// Refreshes the selected image from the stored path.
        /// Call this if the image preview disappears (e.g., after cache clearing).
        /// </summary>
        [RelayCommand]
        public void RefreshImage()
        {
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] ===== START =====");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] _selectedImagePath='{_selectedImagePath}'");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] File.Exists={(!string.IsNullOrEmpty(_selectedImagePath) && File.Exists(_selectedImagePath))}");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] Current SelectedImage={(SelectedImage == null ? "null" : "set")}");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] CachedFileImageSource={(_cachedFileImageSource == null ? "null" : "set")}");
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] Thread={Thread.CurrentThread.ManagedThreadId}, IsMainThread={MainThread.IsMainThread}");

            if (!string.IsNullOrEmpty(_selectedImagePath) && File.Exists(_selectedImagePath))
            {
                // Use FileImageSource directly for better persistence
                var fileImageSource = new FileImageSource { File = _selectedImagePath };
                System.Diagnostics.Debug.WriteLine($"[RefreshImage] Creating new FileImageSource from: {_selectedImagePath}");

                _cachedFileImageSource = fileImageSource;
                SelectedImage = fileImageSource;

                System.Diagnostics.Debug.WriteLine($"[RefreshImage] Image refreshed successfully, SelectedImage={(SelectedImage == null ? "null" : "set")}, Cached={(_cachedFileImageSource == null ? "null" : "set")}");
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"[RefreshImage] Cannot reload: Path is null/empty or file doesn't exist");
            }
            System.Diagnostics.Debug.WriteLine($"[RefreshImage] ===== END =====");
        }

        [RelayCommand]
        public void ToggleSearchPanel()
        {
            IsSearchPanelVisible = !IsSearchPanelVisible;
            if (IsSearchPanelVisible)
            {
                RefreshSearchMatches(selectFirstMatch: false);
            }
        }

        public SearchNavigationTarget? MoveSearchNext()
        {
            if (_searchHits.Count == 0)
            {
                _searchDebounceCts?.Cancel();
                ApplySearchTermToAllMessages();
                return RefreshSearchMatches(selectFirstMatch: true);
            }

            _searchCursor = _searchCursor < 0
                ? 0
                : (_searchCursor + 1) % _searchHits.Count;
            UpdateSearchStatus();
            ApplyActiveSearchHitToAllMessages();
            return ToNavigationTarget(_searchHits[_searchCursor]);
        }

        public SearchNavigationTarget? MoveSearchPrevious()
        {
            if (_searchHits.Count == 0)
            {
                _searchDebounceCts?.Cancel();
                ApplySearchTermToAllMessages();
                RefreshSearchMatches(selectFirstMatch: false);
                if (_searchHits.Count == 0)
                {
                    return null;
                }
            }

            _searchCursor = _searchCursor < 0
                ? _searchHits.Count - 1
                : (_searchCursor - 1 + _searchHits.Count) % _searchHits.Count;
            UpdateSearchStatus();
            ApplyActiveSearchHitToAllMessages();
            return ToNavigationTarget(_searchHits[_searchCursor]);
        }

        public SearchNavigationTarget? RefreshSearchMatches(bool selectFirstMatch = false)
        {
            _searchHits.Clear();
            _searchCursor = -1;

            var query = SearchQuery?.Trim();
            if (string.IsNullOrWhiteSpace(query))
            {
                SearchStatusText = string.Empty;
                ApplyActiveSearchHitToAllMessages();
                return null;
            }

            for (int i = 0; i < Messages.Count; i++)
            {
                var message = Messages[i];
                AddSearchHitsForText(i, message.Content ?? string.Empty, "content", query);
                AddSearchHitsForText(i, message.ThinkingContent ?? string.Empty, "thinking", query);
            }

            if (_searchHits.Count == 0)
            {
                SearchStatusText = "No matches";
                ApplyActiveSearchHitToAllMessages();
                return null;
            }

            if (selectFirstMatch)
            {
                _searchCursor = 0;
            }

            UpdateSearchStatus();
            ApplyActiveSearchHitToAllMessages();

            return _searchCursor >= 0 ? ToNavigationTarget(_searchHits[_searchCursor]) : null;
        }

        [RelayCommand]
        public async Task ExportConversation()
        {
            if (CurrentConversation == null || CurrentConversation.Id <= 0)
            {
                AddSystemMessage("Nothing to export: no active persisted conversation.");
                return;
            }

            var exportDoc = new ConversationExportDocument
            {
                Version = 1,
                Conversation = new ConversationExportMeta
                {
                    Title = CurrentConversation.Title,
                    Provider = CurrentConversation.Provider,
                    ModelUsed = CurrentConversation.ModelUsed,
                    CreatedAtUtc = CurrentConversation.CreatedAt,
                    UpdatedAtUtc = CurrentConversation.UpdatedAt
                },
                Messages = Messages
                    .Select(m => m.GetEntity())
                    .Where(m => m.Role != MessageRole.System)
                    .Select(m => new ConversationExportMessage
                    {
                        Role = m.Role.ToString(),
                        Content = m.Content ?? string.Empty,
                        ThinkingContent = m.ThinkingContent,
                        TimestampUtc = m.Timestamp,
                        ImageDataUrl = m.ImageDataUrl,
                        IsStreamed = m.IsStreamed,
                        TokenCount = m.TokenCount
                    })
                    .ToList()
            };

            var format = NormalizeExportFormat(_settingsService.DefaultChatExportFormat);
            var fileNameSafeTitle = BuildSafeFileName(CurrentConversation.Title);
            var timestamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            var fileName = $"{fileNameSafeTitle}_{timestamp}.{(format == "md" ? "md" : "json")}";

            string payload = format == "md"
                ? BuildMarkdownExport(exportDoc)
                : JsonSerializer.Serialize(exportDoc, new JsonSerializerOptions { WriteIndented = true });

            try
            {
                var fullPath = Path.Combine(FileSystem.Current.AppDataDirectory, fileName);
                await File.WriteAllTextAsync(fullPath, payload, Encoding.UTF8);

                await Share.Default.RequestAsync(new ShareFileRequest
                {
                    Title = "Export conversation",
                    File = new ShareFile(fullPath)
                });

                AddSystemMessage($"Exported conversation to {fileName}");
            }
            catch (Exception ex)
            {
                AddSystemMessage($"Export failed: {ex.Message}");
            }
        }

        [RelayCommand]
        public async Task ImportConversation()
        {
            try
            {
                var fileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                {
                    { DevicePlatform.WinUI, new[] { ".json", ".md" } },
                    { DevicePlatform.Android, new[] { "application/json", "text/markdown", "text/plain" } },
                    { DevicePlatform.iOS, new[] { "public.json", "net.daringfireball.markdown", "public.plain-text" } },
                    { DevicePlatform.MacCatalyst, new[] { "public.json", "net.daringfireball.markdown", "public.plain-text" } }
                });

                var pickedFile = await FilePicker.PickAsync(new PickOptions
                {
                    PickerTitle = "Import chat conversation",
                    FileTypes = fileTypes
                });

                if (pickedFile == null || string.IsNullOrWhiteSpace(pickedFile.FullPath))
                {
                    return;
                }

                var raw = await File.ReadAllTextAsync(pickedFile.FullPath);
                var extension = Path.GetExtension(pickedFile.FileName).ToLowerInvariant();
                var parsed = extension == ".md"
                    ? ParseMarkdownImport(raw)
                    : JsonSerializer.Deserialize<ConversationExportDocument>(raw);

                string? validationError = null;
                if (parsed == null || !TryValidateImport(parsed, out validationError))
                {
                    AddSystemMessage($"Import failed: {validationError ?? "invalid file"}");
                    return;
                }

                var importedConversation = new Conversation
                {
                    Title = string.IsNullOrWhiteSpace(parsed.Conversation?.Title)
                        ? "Imported Conversation"
                        : parsed.Conversation.Title,
                    Provider = parsed.Conversation?.Provider ?? _settingsService.AiProvider,
                    ModelUsed = parsed.Conversation?.ModelUsed ?? (SelectedModel?.DisplayName ?? "Unknown"),
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                var conversationId = await _chatRepository.CreateConversationAsync(importedConversation);
                if (conversationId <= 0 || importedConversation.Id <= 0)
                {
                    AddSystemMessage("Import failed: could not create destination conversation.");
                    return;
                }

                foreach (var m in parsed.Messages)
                {
                    if (!Enum.TryParse<MessageRole>(m.Role, ignoreCase: true, out var role))
                    {
                        role = MessageRole.User;
                    }

                    var entity = new ChatMessage
                    {
                        ConversationId = importedConversation.Id,
                        Role = role,
                        Content = m.Content ?? string.Empty,
                        ThinkingContent = m.ThinkingContent,
                        Timestamp = m.TimestampUtc == default ? DateTime.UtcNow : m.TimestampUtc,
                        ImageDataUrl = m.ImageDataUrl,
                        IsStreamed = m.IsStreamed,
                        TokenCount = m.TokenCount
                    };

                    var inserted = await _chatRepository.AddMessageAsync(entity);
                    if (inserted <= 0 || entity.Id <= 0)
                    {
                        AddSystemMessage("Import failed: one or more messages could not be saved.");
                        return;
                    }
                }

                await LoadConversation(importedConversation.Id);
                AddSystemMessage($"Imported conversation '{importedConversation.Title}' ({parsed.Messages.Count} messages).");
            }
            catch (Exception ex)
            {
                AddSystemMessage($"Import failed: {ex.Message}");
            }
        }

        [RelayCommand]
        public async Task SendMessage()
        {
            System.Diagnostics.Debug.WriteLine($"[SendMessage] ====================================================================================");
            System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== SendMessage STARTED at {DateTime.UtcNow:HH:mm:ss.fff} =====");
            System.Diagnostics.Debug.WriteLine($"[SendMessage] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}, IsMainThread={MainThread.IsMainThread}");
            System.Diagnostics.Debug.WriteLine($"[SendMessage] INITIAL STATE CHECK:");
            System.Diagnostics.Debug.WriteLine($"[SendMessage]   CurrentConversation: {(CurrentConversation == null ? "NULL" : $"Id={CurrentConversation.Id}, Title='{CurrentConversation.Title}'")}");
            System.Diagnostics.Debug.WriteLine($"[SendMessage]   Messages.Count (UI): {Messages.Count}");
            System.Diagnostics.Debug.WriteLine($"[SendMessage]   UserMessage: {(UserMessage?.Length > 50 ? UserMessage.Substring(0, 50) + "..." : UserMessage ?? "NULL")}");
            System.Diagnostics.Debug.WriteLine($"[SendMessage]   HasImage: {!string.IsNullOrEmpty(_selectedImagePath)}");
            System.Diagnostics.Debug.WriteLine($"[SendMessage]   SelectedModel: {(SelectedModel != null ? $"{SelectedModel.DisplayName}" : "NULL")}");

            var effectiveUserMessage = BuildEffectiveUserMessage(UserMessage ?? string.Empty);

            if (string.IsNullOrWhiteSpace(effectiveUserMessage) && string.IsNullOrWhiteSpace(_selectedImagePath))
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

            // Set only on the success path, and read by the finally below. Speaking from inside the
            // try would either block the turn on audio or race the answer still being written to the
            // message; speaking from the finally unconditionally would read errors aloud.
            string? answerToSpeak = null;

            try
            {
                // FIX: Trim the API keys to remove accidental spaces or newlines from copy-pasting
                string apiKey = (_settingsService.AiProvider switch
                {
                    "OpenAIProxy" => _settingsService.OpenAiProxyApiKey?.Trim(),
                    "ZAI" => _settingsService.ZaiApiKey?.Trim(),
                    "Chutes" => _settingsService.ChutesApiKey?.Trim(),
                    _ => _settingsService.OpenRouterApiKey?.Trim()
                }) ?? string.Empty;

                System.Diagnostics.Debug.WriteLine($"[SendMessage] API Key length: {apiKey?.Length ?? 0}");

                // The router is the only thing that knows whether a backend is actually reachable,
                // so ask it first. A non-null reason means "unusable, and here is why" — report that
                // and stop, rather than quietly substituting a different provider.
                //
                // Measured on hardware: the old behaviour produced a request to Chutes on a device
                // whose DNS was broken, which then blocked in read(2) on a socket that never
                // answered — no error, no timeout, IsBusy stuck true, and the spinner still
                // animating minutes later. The user-visible result was a chat that hung forever for
                // no stated reason.
                var backendUnavailable = _agentService.UnavailabilityReason;
                if (!string.IsNullOrEmpty(backendUnavailable))
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Returning early: no usable backend. {backendUnavailable}");
                    AddSystemMessage($"Error: {backendUnavailable}");
                    return;
                }

                // Whether the turn goes through the agent service. There are two independent reasons
                // to, and the second is the one that is easy to miss:
                //
                //  - the agent lane can call tools, so a command becomes an action;
                //  - the chat lane is usable, so the turn has a backend to be answered on that is
                //    not the direct `_aiService` cloud call below.
                //
                // Without the second, the chat lane is unreachable in the one configuration that
                // needs it most. `SupportsToolCalling` is false for a chat-only local model, and this
                // gate used to read that as "use the cloud directly" — so selecting the fast 248 MB
                // model, whose entire purpose is quick local answers, sent every message to the
                // provider instead and never loaded it. The local model is only ever reached through
                // the agent service, so gating on tool calling alone made it dead weight.
                //
                // An image still forces the direct path: the local backend has no vision, and
                // `_aiService` is the only thing that can read one.
                var chatLaneUsable = string.IsNullOrEmpty(backendUnavailable);
                var canUseAgent = (_agentService.SupportsToolCalling || chatLaneUsable)
                    && string.IsNullOrEmpty(_selectedImagePath);
                System.Diagnostics.Debug.WriteLine(
                    $"[SendMessage] Can use agent: {canUseAgent} "
                    + $"(tool calling: {_agentService.SupportsToolCalling}, chat lane usable: {chatLaneUsable})");

                if (!canUseAgent && string.IsNullOrEmpty(apiKey))
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Returning early: no API key for {_settingsService.AiProvider}");
                    AddSystemMessage($"Error: Please enter your {_settingsService.AiProvider} API key in Settings.");
                    return;
                }

                // Create conversation if needed (only when first message is sent)
                if (CurrentConversation == null)
                {
                    System.Diagnostics.Debug.WriteLine("[SendMessage] ===== CREATING NEW CONVERSATION =====");
                    System.Diagnostics.Debug.WriteLine("[SendMessage] CurrentConversation is null - creating new conversation from first message");
                    System.Diagnostics.Debug.WriteLine("[SendMessage] This is the CORRECT behavior - conversation should only be created when first message is sent");

                    var titleSeed = !string.IsNullOrWhiteSpace(UserMessage)
                        ? UserMessage ?? string.Empty
                        : (!string.IsNullOrWhiteSpace(AttachedTextFileName)
                            ? $"Attached: {AttachedTextFileName}"
                            : effectiveUserMessage);
                    var title = Conversation.GenerateTitleFromFirstMessage(titleSeed);

                    // Provenance comes from the router, not from the provider setting — see
                    // DescribeActiveBackend.
                    var (usedProvider, usedModel) = DescribeActiveBackend();

                    var newConversation = new Conversation
                    {
                        Title = title,
                        ModelUsed = usedModel,
                        Provider = usedProvider,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };

                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** STEP 1: Conversation object created (in-memory) ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   Title='{title}', Model={newConversation.ModelUsed}, Provider={newConversation.Provider}");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   Object hash: {newConversation.GetHashCode()}, Id={newConversation.Id} (should be 0 before save)");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   Object reference: 0x{newConversation.GetHashCode():X8}");

                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** STEP 2: Calling CreateConversationAsync to persist to DB ***");
                    int conversationId = await _chatRepository.CreateConversationAsync(newConversation);

                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** STEP 3: POST-SAVE ANALYSIS ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   Returned ConversationId from DB: {conversationId}");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   newConversation.Id after CreateConversationAsync: {newConversation.Id}");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   newConversation object hash (should match STEP 1): 0x{newConversation.GetHashCode():X8}");

                    // Check if SQLite.NET auto-updated the Id
                    bool sqliteAutoUpdated = (newConversation.Id == conversationId) && (conversationId > 0);
                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   SQLite.NET auto-updated Id: {sqliteAutoUpdated}");

                    // CRITICAL FIX: Assign the SAME object reference that was saved to DB
                    // This ensures we use the object with the correct auto-updated Id
                    CurrentConversation = newConversation;

                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   CurrentConversation.Id after assignment: {CurrentConversation.Id}");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   Object reference assigned: 0x{CurrentConversation.GetHashCode():X8}");

                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** STEP 4: CONVERSATION CREATION RESULT ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage]   Valid ID check: {(conversationId > 0 ? "VALID - Conversation saved to DB" : "INVALID - DB save FAILED! Messages cannot be saved!")}");

                    if (conversationId <= 0)
                    {
                        System.Diagnostics.Debug.WriteLine("[SendMessage] *** CRITICAL ERROR: Conversation ID is invalid! Messages cannot be saved! ***");
                        System.Diagnostics.Debug.WriteLine("[SendMessage] *** This is a database save failure - check SQLite connection! ***");
                    }
                    else
                    {
                        // Verify conversation was actually saved and can be retrieved
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] *** STEP 5: Verifying conversation {conversationId} can be retrieved from DB... ***");
                        var verifyConv = await _chatRepository.GetConversationAsync(conversationId);
                        if (verifyConv != null)
                        {
                            System.Diagnostics.Debug.WriteLine($"[SendMessage]   VERIFIED: Conversation {conversationId} retrieved from DB successfully");
                            System.Diagnostics.Debug.WriteLine($"[SendMessage]   VERIFIED: Title in DB: '{verifyConv.Title}'");
                            System.Diagnostics.Debug.WriteLine($"[SendMessage]   VERIFIED: verifyConv.Id={verifyConv.Id}, CurrentConversation.Id={CurrentConversation.Id}");
                        }
                        else
                        {
                            System.Diagnostics.Debug.WriteLine($"[SendMessage]   *** CRITICAL: Conversation {conversationId} NOT FOUND in DB after creation! ***");
                        }
                    }

                    MainThread.BeginInvokeOnMainThread(() => Messages.Clear());
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** STEP 6: Messages collection cleared for new conversation ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END CONVERSATION CREATION =====");
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== USING EXISTING CONVERSATION =====");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation.Id: {CurrentConversation.Id}");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation.Title: '{CurrentConversation.Title}'");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation was already created, so we're adding to it");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation object hash: {CurrentConversation.GetHashCode()}");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END EXISTING CONVERSATION =====");
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== CRITICAL: PRE-MESSAGE SAVE CHECK =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation object reference: 0x{CurrentConversation?.GetHashCode():X8}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation ID: {CurrentConversation?.Id ?? -1}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation Title: {CurrentConversation?.Title ?? "null"}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Is ConversationId valid: {(CurrentConversation?.Id > 0 ? "YES" : "NO - THIS WILL CAUSE MESSAGE SAVE FAILURE!")}");

                // Assert conversation exists with valid ID before saving messages
                System.Diagnostics.Debug.Assert(CurrentConversation?.Id > 0,
                    "Message is being sent without a persisted Conversation");

                // Debug: Verify conversation still exists in DB before saving message
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== PRE-SAVE CONVERSATION VERIFICATION =====");
                var convBeforeSave = await _chatRepository.GetConversationAsync(CurrentConversation.Id);
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation {CurrentConversation.Id} exists in DB before message save: {(convBeforeSave != null ? "YES" : "NO - CRITICAL ERROR!")}");
                if (convBeforeSave != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation in DB has: Title='{convBeforeSave.Title}', Provider={convBeforeSave.Provider}, Model={convBeforeSave.ModelUsed}");
                }
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END PRE-SAVE VERIFICATION =====");

                // Add user message
                // Only process image if a valid path exists
                string? imageDataUrl = null;
                if (!string.IsNullOrWhiteSpace(_selectedImagePath))
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Processing image from path: {_selectedImagePath}");
                    imageDataUrl = await GetImageDataUrlAsync(_selectedImagePath);
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== CREATING USER MESSAGE OBJECT =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Reading CurrentConversation.Id for message assignment: {CurrentConversation.Id}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation.ObjectId: {CurrentConversation.GetHashCode()}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation object SAME as at conversation creation: {_currentConversationObjectId == CurrentConversation.GetHashCode()}");

                var userMessage = new ChatMessage
                {
                    ConversationId = CurrentConversation.Id,
                    Role = MessageRole.User,
                    Content = effectiveUserMessage,
                    ImageDataUrl = imageDataUrl,
                    Timestamp = DateTime.UtcNow
                };

                System.Diagnostics.Debug.WriteLine($"[SendMessage] User message object created:");
                System.Diagnostics.Debug.WriteLine($"[SendMessage]   userMessage.ConversationId = {userMessage.ConversationId} (assigned from CurrentConversation.Id)");
                System.Diagnostics.Debug.WriteLine($"[SendMessage]   userMessage object reference: 0x{userMessage.GetHashCode():X8}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage]   Message details - Role={userMessage.Role}, ContentLength={userMessage.Content?.Length ?? 0}, HasImage={userMessage.ImageDataUrl != null}");

                if (userMessage.ConversationId <= 0)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL ERROR: Attempting to save message with invalid ConversationId: {userMessage.ConversationId}! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** This message will be orphaned in the database! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CurrentConversation.Id: {CurrentConversation?.Id ?? -1} ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** Conversation was {(CurrentConversation?.Id > 0 ? "created successfully" : "NOT created successfully")}! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CurrentConversation state: {(CurrentConversation != null ? $"Id={CurrentConversation.Id}, Title='{CurrentConversation.Title}'" : "NULL")} ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CurrentConversation reference: 0x{(CurrentConversation?.GetHashCode() ?? 0):X8} ***");
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] ConversationId is VALID ({userMessage.ConversationId}), proceeding with message save...");
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== SAVING USER MESSAGE TO DB =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Calling AddMessageAsync(userMessage) where userMessage.ConversationId={userMessage.ConversationId}");

                int userMessageId = await _chatRepository.AddMessageAsync(userMessage);

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== USER MESSAGE SAVE RESULT =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] User message saved with DB ID: {userMessageId}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Save result check: {(userMessageId > 0 ? "SUCCESS - Message persisted to DB" : "FAILED - ID <= 0, message NOT saved!")}");

                if (userMessageId <= 0)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL: User message save FAILED! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** The message was displayed in UI but NOT saved to database! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** Checking if conversation still exists... ***");
                    var convCheck = await _chatRepository.GetConversationAsync(CurrentConversation!.Id);
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation exists after failed save: {(convCheck != null ? $"YES (Id={convCheck.Id})" : "NO - CONVERSATION LOST!")}");
                }

                // Critical: Immediately verify the message can be retrieved from DB
                if (userMessageId > 0)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== VERIFYING USER MESSAGE IN DB =====");
                    var messagesAfterSave = await _chatRepository.GetMessagesAsync(CurrentConversation!.Id);
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] GetMessagesAsync({CurrentConversation!.Id}) returned: {messagesAfterSave.Count} messages");
                    var foundMessage = messagesAfterSave.FirstOrDefault(m => m.Id == userMessageId);
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] User message {userMessageId} found in DB: {(foundMessage != null ? "YES" : "NO - DB INTEGRITY ISSUE!")}");

                    if (foundMessage != null)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Retrieved message details:");
                        System.Diagnostics.Debug.WriteLine($"[SendMessage]   foundMessage.Id = {foundMessage.Id}");
                        System.Diagnostics.Debug.WriteLine($"[SendMessage]   foundMessage.ConversationId = {foundMessage.ConversationId} (expected: {userMessage.ConversationId})");
                        System.Diagnostics.Debug.WriteLine($"[SendMessage]   ConversationId MATCH: {(foundMessage.ConversationId == userMessage.ConversationId ? "YES" : "NO - MISMATCH!")}");
                        System.Diagnostics.Debug.WriteLine($"[SendMessage]   Content MATCH: {(foundMessage.Content == userMessage.Content ? "YES" : "NO")}");
                    }

                    if (messagesAfterSave.Count == 0)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL ERROR: Message saved with ID {userMessageId} but GetMessagesAsync returns 0 messages! ***");
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] *** This suggests the message was saved with WRONG ConversationId! ***");
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Dumping ALL messages in DB to investigate...");
                        var allMessages = await _chatRepository.GetAllMessagesAsync();
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Total messages in DB (all conversations): {allMessages.Count}");
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Last 10 messages in DB:");
                        foreach (var m in allMessages.TakeLast(10))
                        {
                            System.Diagnostics.Debug.WriteLine($"[SendMessage]   DB MsgId={m.Id}, ConvId={m.ConversationId}, Role={m.Role}, Content={(m.Content?.Length > 30 ? m.Content.Substring(0, 30) + "..." : m.Content ?? "null")}");
                        }
                    }
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END USER MESSAGE SAVE VERIFICATION =====");

                var userMessageVm = CreateMessageViewModel(userMessage);
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    Messages.Add(userMessageVm);
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] User message added to UI. Total messages in UI: {Messages.Count}");
                });

                // Clear input (but keep image preview visible until user manually clears it)
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    UserMessage = "";
                    ClearTextAttachment();
                    // NOTE: We DON'T clear _selectedImagePath and SelectedImage here
                    // so the user can see what image they attached. They can manually clear it with the X button.
                    System.Diagnostics.Debug.WriteLine("[SendMessage] Input text cleared.");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Image preview state BEFORE refresh: Path='{_selectedImagePath}', SelectedImage={(SelectedImage == null ? "null" : "set")}, CachedFileImageSource={(_cachedFileImageSource == null ? "null" : "set")}, HasImage={HasImage}");

                    // Ensure the image preview persists using the cached FileImageSource
                    if (_cachedFileImageSource != null)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Restoring image from cached FileImageSource");
                        SelectedImage = _cachedFileImageSource;
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Image restored from cache, SelectedImage={(SelectedImage == null ? "null" : "set")}, HasImage={HasImage}");
                    }
                    else if (!string.IsNullOrEmpty(_selectedImagePath) && File.Exists(_selectedImagePath))
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Cache miss - creating new FileImageSource from: {_selectedImagePath}");
                        var fileImageSource = new FileImageSource { File = _selectedImagePath };
                        _cachedFileImageSource = fileImageSource;
                        SelectedImage = fileImageSource;
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] New FileImageSource created and cached");
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] No image to refresh: Path is {(string.IsNullOrEmpty(_selectedImagePath) ? "empty" : "set")}");
                    }

                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Image preview state AFTER refresh: Path='{_selectedImagePath}', SelectedImage={(SelectedImage == null ? "null" : "set")}, Cached={(_cachedFileImageSource == null ? "null" : "set")}, HasImage={HasImage}");
                });

                // Create assistant message for streaming
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== CREATING ASSISTANT MESSAGE OBJECT =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation.Id before creating assistant message: {CurrentConversation!.Id}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation object reference: 0x{CurrentConversation.GetHashCode():X8}");

                var assistantMessage = new ChatMessage
                {
                    ConversationId = CurrentConversation.Id,
                    Role = MessageRole.Assistant,
                    Content = "",
                    Timestamp = DateTime.UtcNow
                };

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Assistant message object created:");
                System.Diagnostics.Debug.WriteLine($"[SendMessage]   assistantMessage.ConversationId = {assistantMessage.ConversationId} (assigned from CurrentConversation.Id)");
                System.Diagnostics.Debug.WriteLine($"[SendMessage]   assistantMessage object reference: 0x{assistantMessage.GetHashCode():X8}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage]   CurrentConversation.Id STILL: {CurrentConversation.Id} (verify hasn't changed)");

                if (assistantMessage.ConversationId <= 0)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL ERROR: Attempting to save assistant message with invalid ConversationId: {assistantMessage.ConversationId}! ***");
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] ConversationId is VALID ({assistantMessage.ConversationId}), proceeding with save...");
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== ASSISTANT MESSAGE WILL BE SAVED AFTER STREAMING =====");

                var assistantVm = CreateMessageViewModel(assistantMessage);
                assistantVm.IsStreaming = true;
                MainThread.BeginInvokeOnMainThread(() => Messages.Add(assistantVm));

                // Build conversation history (all messages except the one we just added, up to a reasonable limit)
                var conversationHistory = new List<ChatApiMessage>();
                var historyMessages = Messages
                    .Take(Messages.Count - 1) // Exclude the assistant message we just added
                    .Where(m => m.Role != MessageRole.System) // Exclude system messages
                    .ToList();

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== BUILDING HISTORY =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Total UI messages: {Messages.Count}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] History messages (excl. system & current assistant): {historyMessages.Count}");

                int historyIdx = 0;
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
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] History[{historyIdx}]: Role={apiMsg.Role}, ContentLength={msg.Content?.Length ?? 0}, First50='{msg.Content?.Substring(0, Math.Min(50, msg.Content?.Length ?? 0))}...'");
                        historyIdx++;
                    }
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Final history to API: {conversationHistory.Count} messages");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Current prompt: '{userMessage.Content?.Substring(0, Math.Min(50, userMessage.Content?.Length ?? 0))}...'");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END HISTORY =====");

                // Check if image is present - streaming doesn't support images yet, fall back to non-streaming
                var assistantContentBuilder = new StringBuilder();
                string? streamError = null;

                // Set on the agent path when the model emitted a reasoning trace. Preferred over the
                // view model's own accumulated value at save time because it is derived from the
                // finished, trimmed answer rather than from the stream of deltas.
                string? agentThinkingContent = null;

                // Agent branch. This is the default path whenever any lane can serve the turn, which
                // now includes a chat-only local model: `TryRunAgentAsync` hands a non-command to
                // the chat lane, so routing through here is how on-device chat is reached at all.
                // See `TryRunAgentAsync` for how the answer gets to the UI.
                var agentRun = canUseAgent
                    ? await TryRunAgentAsync(effectiveUserMessage, conversationHistory, assistantVm)
                    : null;

                if (agentRun is not null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Agent finished: {agentRun.Status}");

                    // Split the finished answer too, not just the deltas. The agent's Answer is the
                    // model's raw text, reasoning included, and it is what gets persisted — so
                    // without this the reasoning the delta path just moved into the thinking section
                    // would come straight back into the reply.
                    //
                    // The split is idempotent with the streaming splitter: both recover the same two
                    // halves, so re-setting both fields cannot duplicate or drop text.
                    var finalSplitter = new ThinkingStreamSplitter();
                    var (agentThinking, streamedAnswer) = finalSplitter.Push(agentRun.Answer);
                    var (tailThinking, tailAnswer) = finalSplitter.Flush();
                    agentThinking += tailThinking;
                    var agentAnswer = streamedAnswer + tailAnswer;

                    if (agentThinking.Length > 0 && !finalSplitter.ClosedThinking)
                    {
                        // The turn ended inside the reasoning block — the model ran out of tokens
                        // before it wrote an answer. Leaving this split would show an empty reply,
                        // so the text stays visible as the answer. Suppressing the reasoning in the
                        // prompt is the real fix; this is the honest fallback when it still happens.
                        System.Diagnostics.Debug.WriteLine(
                            $"[SendMessage] Reasoning never closed ({agentThinking.Length} chars); "
                            + "showing it as the answer rather than an empty message.");
                        agentAnswer = agentThinking;
                        agentThinking = string.Empty;
                    }

                    agentThinkingContent = agentThinking.Length > 0 ? agentThinking : null;

                    assistantContentBuilder.Append(agentAnswer);

                    // Replace, do not append. Deltas have already been streamed into the view, so
                    // appending the finished answer would duplicate it. The finished answer is also
                    // authoritative in two ways the stream is not: it is trimmed, and on a tool path
                    // that produced no usable text it falls back to the tool's own output — which
                    // never streamed at all.
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        assistantVm.ReplaceContent(agentAnswer);
                        if (agentThinkingContent is not null)
                        {
                            assistantVm.UpdateThinkingContent(agentThinkingContent);
                        }
                        assistantVm.CompleteStreaming();
                    });
                }
                else if (!string.IsNullOrEmpty(userMessage.ImageDataUrl))
                {
                    System.Diagnostics.Debug.WriteLine("[SendMessage] Using non-streaming for image message");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] ImageDataUrl length: {userMessage.ImageDataUrl.Length}");

                    // Use AnalyzeImageAsync for vision models
                    var response = await _aiService.AnalyzeImageAsync(
                        provider: _settingsService.AiProvider,
                        apiKey: apiKey,
                        model: SelectedModel!.Id,
                        prompt: userMessage.Content ?? string.Empty,
                        imageUrl: userMessage.ImageDataUrl,
                        conversationHistory: conversationHistory);

                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Vision response received, length: {response?.Length ?? 0}");

                    if (!string.IsNullOrEmpty(response))
                    {
                        assistantContentBuilder.Append(response);
                    }
                    else
                    {
                        streamError = "Empty response from vision request.";
                    }

                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        assistantVm.UpdateContent(response ?? string.Empty);
                        assistantVm.CompleteStreaming();
                    });
                }
                else
                {
                    // Stream response (off UI thread to avoid NetworkOnMainThreadException on Android)
                    System.Diagnostics.Debug.WriteLine("[SendMessage] Starting streaming response");

                    await Task.Run(async () =>
                    {
                        int chunkCount = 0;

                        await foreach (var chunk in _aiService.GenerateTextStreamAsync(
                            provider: _settingsService.AiProvider,
                            apiKey: apiKey,
                            model: SelectedModel!.Id,
                            prompt: userMessage.Content ?? string.Empty,
                            conversationHistory: conversationHistory))
                        {
                            chunkCount++;
                            System.Diagnostics.Debug.WriteLine($"[SendMessage] Chunk #{chunkCount}: IsComplete={chunk.IsComplete}, HasError={chunk.Error != null}, ContentLength={chunk.Content?.Length ?? 0}");

                            // Check for error
                            if (!string.IsNullOrEmpty(chunk.Error))
                            {
                                System.Diagnostics.Debug.WriteLine($"[SendMessage] Error in stream: {chunk.Error}");
                                streamError = chunk.Error;
                                assistantContentBuilder.Append($"Error: {chunk.Error}");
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
                                assistantContentBuilder.Append(chunk.Content);
                                MainThread.BeginInvokeOnMainThread(() => assistantVm.UpdateContent(chunk.Content));
                            }
                        }

                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Total chunks received: {chunkCount}");
                    });
                }

                // CRITICAL: Verify CurrentConversation hasn't changed during streaming
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== POST-STREAMING CONVERSATION CHECK =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation.Id: {CurrentConversation?.Id ?? -1}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] CurrentConversation.ObjectId: {CurrentConversation?.GetHashCode() ?? 0}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ObjectId matches at creation? {_currentConversationObjectId == CurrentConversation?.GetHashCode()}");
                if (_currentConversationObjectId != CurrentConversation?.GetHashCode())
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL: CurrentConversation object changed during streaming! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** Original ObjectId: {_currentConversationObjectId} ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** Current ObjectId: {CurrentConversation?.GetHashCode() ?? 0} ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** This will cause messages to be saved with wrong ConversationId! ***");
                }

                // Save final assistant message once streaming completes
                System.Diagnostics.Debug.WriteLine("[SendMessage] ===== SAVING FINAL ASSISTANT MESSAGE =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Content length: {assistantVm.Content?.Length ?? 0}, Thinking content length: {assistantVm.ThinkingContent?.Length ?? 0}");

                if (assistantContentBuilder.Length == 0 && !string.IsNullOrEmpty(streamError))
                {
                    assistantContentBuilder.Append($"Error: {streamError}");
                }
                else if (assistantContentBuilder.Length == 0)
                {
                    assistantContentBuilder.Append("Empty response from provider.");
                }

                assistantMessage.Content = assistantContentBuilder.ToString();
                // The agent's own split wins when there is one: it comes from the finished answer,
                // whereas the view model's copy is whatever the deltas happened to accumulate (and
                // is null entirely on the cloud path, which has no reasoning channel).
                assistantMessage.ThinkingContent = !string.IsNullOrEmpty(agentThinkingContent)
                    ? agentThinkingContent
                    : assistantVm.ThinkingContent;
                int assistantMessageId = await _chatRepository.AddMessageAsync(assistantMessage);
                if (assistantMessage.Id <= 0 && assistantMessageId > 0)
                {
                    assistantMessage.Id = assistantMessageId;
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Assistant message saved with DB ID: {assistantMessageId}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Save result: {(assistantMessageId > 0 ? "SUCCESS" : "FAILED - ID <= 0")}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END ASSISTANT MESSAGE SAVE =====");

                // Update conversation metadata
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== UPDATING CONVERSATION METADATA =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Updating Conversation ID={CurrentConversation!.Id} - setting UpdatedAt to {DateTime.UtcNow:HH:mm:ss.fff}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] PRE-UPDATE: Conversation state - Id={CurrentConversation.Id}, Title='{CurrentConversation.Title}', Messages.Count should be ~{Messages.Count}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] PRE-UPDATE: CurrentConversation object reference hash: {CurrentConversation.GetHashCode()}");

                // CRITICAL: Snapshot state before update
                var preUpdateTitle = CurrentConversation.Title;
                var preUpdateId = CurrentConversation.Id;

                CurrentConversation.UpdatedAt = DateTime.UtcNow;
                bool conversationUpdateResult = await _chatRepository.UpdateConversationAsync(CurrentConversation);

                System.Diagnostics.Debug.WriteLine($"[SendMessage] POST-UPDATE: Comparing conversation object state...");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] POST-UPDATE: Same Id? {CurrentConversation.Id == preUpdateId} (expected: true)");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] POST-UPDATE: Same Title? {CurrentConversation.Title == preUpdateTitle} (expected: true)");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] POST-UPDATE: Object reference same? {CurrentConversation.GetHashCode()} (expected: same as before)");
                if (CurrentConversation.Id != preUpdateId)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL: Conversation.Id changed from {preUpdateId} to {CurrentConversation.Id} during update! ***");
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation update result: {(conversationUpdateResult ? "SUCCESS" : "FAILED")}");
                if (!conversationUpdateResult)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL: Conversation update FAILED! Conversation might not be saved! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** This could mean: 1) Conversation was deleted, 2) DB connection issue, 3) Concurrent modification ***");
                }

                // Verify the conversation still exists in DB
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Verifying conversation {CurrentConversation.Id} still exists in DB after update...");
                var verifyConversation = await _chatRepository.GetConversationAsync(CurrentConversation.Id);
                if (verifyConversation != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] VERIFIED: Conversation {CurrentConversation.Id} exists in DB with title '{verifyConversation.Title}'");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] VERIFIED: Conversation UpdatedAt in DB: {verifyConversation.UpdatedAt:HH:mm:ss.fff}");
                    int msgCount = await _chatRepository.GetMessageCountAsync(CurrentConversation.Id);
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] VERIFIED: Conversation {CurrentConversation.Id} has {msgCount} messages in DB");
                    if (msgCount == 0)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL: Conversation exists but has 0 messages! Messages are not being saved! ***");
                    }
                    else if (msgCount < Messages.Count)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] *** WARNING: DB has {msgCount} messages but UI has {Messages.Count} - some messages not saved! ***");
                    }
                    else if (msgCount > Messages.Count)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] *** UNUSUAL: DB has MORE messages ({msgCount}) than UI ({Messages.Count})! ***");
                    }

                    // Verify each message from UI exists in DB
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Verifying each UI message exists in DB...");
                    int uiMsgIndex = 0;
                    foreach (var uiMsg in Messages)
                    {
                        var foundInDb = await _chatRepository.GetMessagesAsync(CurrentConversation.Id);
                        var dbMsg = foundInDb.FirstOrDefault(m => m.Id == uiMsg.Id);
                        System.Diagnostics.Debug.WriteLine($"[SendMessage]   UI[{uiMsgIndex}] MsgId={uiMsg.Id}, Role={uiMsg.Role} -> Found in DB: {(dbMsg != null ? "YES" : "NO - MISSING!")}");
                        if (dbMsg != null && uiMsg.Role != MessageRole.System)
                        {
                            System.Diagnostics.Debug.WriteLine($"[SendMessage]     DB ContentLength={dbMsg.Content?.Length ?? 0}, UI ContentLength={uiMsg.Content?.Length ?? 0}, Match={(dbMsg.Content == uiMsg.Content ? "YES" : "NO")}");
                        }
                        uiMsgIndex++;
                    }
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** WARNING: Conversation {CurrentConversation.Id} NOT FOUND in DB after update! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** This means the conversation was lost! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** Checking if ANY conversations exist in DB... ***");
                    var allConvs = await _chatRepository.GetConversationSummariesAsync();
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Total conversations in DB: {allConvs.Count}");
                    if (allConvs.Count > 0)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Available conversation IDs: {string.Join(", ", allConvs.Select(c => c.Id))}");
                    }
                }
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END CONVERSATION UPDATE =====");

                // FINAL VERIFICATION: Confirm everything was saved
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== FINAL VERIFICATION =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Checking if all data was persisted to DB...");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation ID: {CurrentConversation.Id}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation Title: '{CurrentConversation.Title}'");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Messages in UI: {Messages.Count}");

                // Dump entire database state for debugging
                await _chatRepository.DumpDatabaseStateAsync();

                // Verify conversation exists in DB
                var finalConvCheck = await _chatRepository.GetConversationAsync(CurrentConversation.Id);
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation exists in DB: {(finalConvCheck != null ? "YES" : "NO")}");

                if (finalConvCheck != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation in DB - Title: '{finalConvCheck.Title}'");
                }

                // Verify message count in DB
                var finalMsgCount = await _chatRepository.GetMessageCountAsync(CurrentConversation.Id);
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Messages in DB: {finalMsgCount}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Data integrity check: {(finalMsgCount == Messages.Count ? "PASS" : "FAIL - UI count != DB count")}");

                // Also get ALL messages to check if any have wrong conversation IDs
                var allMessagesInDb = await _chatRepository.GetAllMessagesAsync();
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ALL messages in DB (all conversations): {allMessagesInDb.Count}");

                var orphanedMessages = allMessagesInDb.Where(m => m.ConversationId <= 0).ToList();
                if (orphanedMessages.Any())
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** WARNING: Found {orphanedMessages.Count} messages with invalid ConversationId! ***");
                    foreach (var orphan in orphanedMessages)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage] Orphan: MsgId={orphan.Id}, ConvId={orphan.ConversationId}, Role={orphan.Role}");
                    }
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END FINAL VERIFICATION =====");

                // CRITICAL: Test if conversation appears in history list (what user sees)
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== HISTORY VISIBILITY TEST =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Testing if conversation will appear in history list...");
                var allSummaries = await _chatRepository.GetConversationSummariesAsync();
                System.Diagnostics.Debug.WriteLine($"[SendMessage] GetConversationSummariesAsync returned: {allSummaries.Count} conversations");
                var foundInHistory = allSummaries.FirstOrDefault(s => s.Id == CurrentConversation.Id);
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation {CurrentConversation.Id} found in history: {(foundInHistory != null ? "YES" : "NO - USER WON'T SEE IT!")}");
                if (foundInHistory != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] History entry: Title='{foundInHistory.Title}', MessageCount={foundInHistory.MessageCount}");
                    var position = allSummaries.IndexOf(foundInHistory);
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] History position: {position + 1} of {allSummaries.Count} (should be 1 if most recent)");
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL: Conversation NOT in history list! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** This means user will lose this conversation when navigating away! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** Dumping all history entries for debugging: ***");
                    foreach (var s in allSummaries)
                    {
                        System.Diagnostics.Debug.WriteLine($"[SendMessage]   HistoryConv Id={s.Id}, Title='{s.Title}', MsgCount={s.MessageCount}");
                    }
                }
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END HISTORY VISIBILITY TEST =====");

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== FINAL SUMMARY =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation ID: {CurrentConversation.Id}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Conversation Title: '{CurrentConversation.Title}'");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Messages in UI: {Messages.Count} (user + assistant pairs)");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Messages in DB: {finalMsgCount}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] History check: {(foundInHistory != null ? "VISIBLE in history list" : "NOT VISIBLE in history list - user won't see it!")}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Data Integrity: {(finalMsgCount == Messages.Count ? "PASS - UI matches DB" : "FAIL - UI count != DB count!")}");

                if (foundInHistory == null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL: Conversation will NOT appear in history! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** User will lose this conversation! ***");
                }

                if (finalMsgCount == 0)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** CRITICAL: NO messages saved to database! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** Conversation exists but is empty! ***");
                }
                else if (finalMsgCount < Messages.Count)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** WARNING: Not all messages were saved! ***");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] *** UI shows {Messages.Count} but DB has {finalMsgCount}! ***");
                }

                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== END FINAL SUMMARY =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Completed successfully at {DateTime.UtcNow:HH:mm:ss.fff}");

                // Read back from the message list rather than from a local, so this works the same on
                // every path that produced an answer: the agent's one-shot reply, the streamed reply,
                // and a reply the user continued. One place, one source of truth.
                answerToSpeak = Messages.LastOrDefault(m => m.Role == MessageRole.Assistant)?.Content;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== EXCEPTION =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] EXCEPTION: {ex.GetType().Name}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Message: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] InnerException: {ex.InnerException.Message}");
                    System.Diagnostics.Debug.WriteLine($"[SendMessage] InnerException StackTrace: {ex.InnerException.StackTrace}");
                }
                AddSystemMessage($"Error: {ex.Message}");
            }
            finally
            {
                // Cleared here rather than only on the agent's `Done` stage, because the agent's own
                // catches turn a mid-turn exception into a returned run — so `Done` may never have
                // been reported and the line would stay on screen after the turn ended. This is the
                // one place that runs on every exit path, including the outer catch above.
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    IsBusy = false;
                    AgentStatusText = string.Empty;
                });

                // Started after IsBusy is cleared and deliberately not awaited: a turn is finished when
                // the answer is on screen, not when the phone has finished reading it. Awaiting would
                // hold the turn open for the length of the answer, and a user who wants to ask the next
                // question should not have to wait for the audio.
                if (_settingsService.TtsAutoSpeak && !string.IsNullOrWhiteSpace(answerToSpeak))
                {
                    _ = SpeakSafelyAsync(answerToSpeak!, reportErrors: false);
                }
                System.Diagnostics.Debug.WriteLine($"[SendMessage] IsBusy set to false");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] FINAL STATE: CurrentConversation={(CurrentConversation == null ? "NULL" : $"Id={CurrentConversation.Id}" )}, Messages.Count={Messages.Count}");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ===== SendMessage COMPLETED at {DateTime.UtcNow:HH:mm:ss.fff} =====");
                System.Diagnostics.Debug.WriteLine($"[SendMessage] ====================================================================================");
            }
        }

        [RelayCommand]
        public async Task NewConversation()
        {
            System.Diagnostics.Debug.WriteLine($"[NewConversation] ====================================================================================");
            System.Diagnostics.Debug.WriteLine("[NewConversation] ===== START =====");
            System.Diagnostics.Debug.WriteLine("[NewConversation] CALLED FROM: Clearing current conversation state (no DB entry created until first message)");
            System.Diagnostics.Debug.WriteLine($"[NewConversation] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
            System.Diagnostics.Debug.WriteLine($"[NewConversation] IsMainThread={MainThread.IsMainThread}");
            System.Diagnostics.Debug.WriteLine($"[NewConversation] IMPORTANT: This should only be called explicitly by user action (New Conversation button), NOT automatically on navigation!");
            System.Diagnostics.Debug.WriteLine($"[NewConversation] Current state before clear: CurrentConversation={(CurrentConversation == null ? "NULL" : $"Id={CurrentConversation.Id}")}, Messages.Count={Messages.Count}");
            System.Diagnostics.Debug.WriteLine($"[NewConversation] CALL STACK (who called this?):");
            System.Diagnostics.Debug.WriteLine($"[NewConversation] {System.Environment.StackTrace}");

            // CRITICAL: If there was an existing conversation with messages, warn about potential data loss
            if (CurrentConversation != null && CurrentConversation.Id > 0 && Messages.Count > 0)
            {
                System.Diagnostics.Debug.WriteLine($"[NewConversation] *** WARNING: Discarding conversation {CurrentConversation.Id} with {Messages.Count} messages! ***");
                System.Diagnostics.Debug.WriteLine($"[NewConversation] *** This is expected behavior if user clicked 'New Conversation' ***");
                System.Diagnostics.Debug.WriteLine($"[NewConversation] *** However, if this was called automatically (not by user action), this is a BUG! ***");
            }

            await Task.CompletedTask; // Keep as async for command compatibility
            MainThread.BeginInvokeOnMainThread(() =>
            {
                CurrentConversation = null!;
                Messages.Clear();
                System.Diagnostics.Debug.WriteLine("[NewConversation] UI updated: CurrentConversation set to null, Messages cleared");
                System.Diagnostics.Debug.WriteLine($"[NewConversation] New state after clear: CurrentConversation={(CurrentConversation == null ? "NULL" : $"Id={CurrentConversation.Id}")}, Messages.Count={Messages.Count}");
            });
            System.Diagnostics.Debug.WriteLine("[NewConversation] ===== END =====");
            System.Diagnostics.Debug.WriteLine($"[NewConversation] ====================================================================================");
        }

        [RelayCommand]
        public async Task LoadConversation(int conversationId)
        {
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] ====================================================================================");
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] ===== START =====");
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] Loading conversation {conversationId}");
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] Current state BEFORE load: CurrentConversation={(CurrentConversation == null ? "null" : $"Id={CurrentConversation.Id}")}, Messages.Count={Messages.Count}");
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] IsMainThread={MainThread.IsMainThread}");
            MainThread.BeginInvokeOnMainThread(() => IsBusy = true);
            try
            {
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] Calling GetConversationAsync with conversationId={conversationId}...");
                var conversation = await _chatRepository.GetConversationAsync(conversationId);

                System.Diagnostics.Debug.WriteLine($"[LoadConversation] ===== GET CONVERSATION RESULT =====");
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] Conversation retrieved: Id={conversation?.Id ?? -1}, Title={conversation?.Title ?? "null"}, MessageCount={conversation?.Messages?.Count ?? -1}");
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] Conversation object hash: {conversation?.GetHashCode() ?? -1}");

                // Verify with direct DB query
                if (conversation != null)
                {
                    var actualCount = await _chatRepository.GetMessageCountAsync(conversationId);
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Direct DB query returns {actualCount} messages for conversation {conversationId}");
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] conversation.Id={conversation.Id}, requestedId={conversationId}, Match={conversation.Id == conversationId}");

                    if (actualCount == 0)
                    {
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] *** CRITICAL: DB says 0 messages but conversation exists! ***");
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] This means messages were never saved or were deleted!");

                        // Dump all messages in DB to see what's there
                        var allMessages = await _chatRepository.GetAllMessagesAsync();
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] ALL messages in DB (for debugging): {allMessages.Count} total");
                        foreach (var msg in allMessages.Take(10))
                        {
                            System.Diagnostics.Debug.WriteLine($"[LoadConversation]   MsgId={msg.Id}, ConvId={msg.ConversationId}, Role={msg.Role}, Content={(msg.Content?.Length > 50 ? msg.Content.Substring(0, 50) + "..." : msg.Content ?? "null")}");
                        }
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] *** VERIFICATION PASSED: {actualCount} messages found in DB ***");
                    }
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] *** CRITICAL: Conversation is NULL! ***");
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Conversation {conversationId} does not exist in the database!");

                    // Check if ANY conversations exist
                    var allConvs = await _chatRepository.GetConversationSummariesAsync();
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Total conversations in DB: {allConvs.Count}");
                    if (allConvs.Count > 0)
                    {
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] Available conversation IDs: {string.Join(", ", allConvs.Select(c => c.Id))}");
                    }
                }

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] ===== UPDATING UI (On Main Thread) =====");
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Before assignment: CurrentConversation={(CurrentConversation == null ? "null" : $"Id={CurrentConversation.Id}")}");
                    CurrentConversation = conversation!;
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] After assignment: CurrentConversation={(CurrentConversation == null ? "null" : $"Id={CurrentConversation.Id}")}");
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Assigned conversation object hash: {conversation?.GetHashCode() ?? -1}");
                    Messages.Clear();
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Messages cleared, count={Messages.Count}");

                    if (conversation?.Messages != null)
                    {
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] conversation.Messages collection has {conversation.Messages.Count} items");
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] Adding {conversation.Messages.Count} messages to UI collection");
                        int msgIndex = 0;
                        foreach (var msg in conversation.Messages)
                        {
                            var msgVm = CreateMessageViewModel(msg);
                            Messages.Add(msgVm);
                            System.Diagnostics.Debug.WriteLine($"[LoadConversation] [{msgIndex}] Added to UI: Role={msg.Role}, ContentLength={msg.Content?.Length ?? 0}, HasImage={msg.ImageDataUrl != null}, MsgId={msg.Id}, ConvId={msg.ConversationId}");
                            msgIndex++;
                        }
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"[LoadConversation] WARNING: conversation.Messages is null or conversation is null!");
                        if (conversation == null)
                        {
                            System.Diagnostics.Debug.WriteLine($"[LoadConversation] conversation is NULL - cannot load messages!");
                        }
                        else if (conversation.Messages == null)
                        {
                            System.Diagnostics.Debug.WriteLine($"[LoadConversation] conversation is NOT null but conversation.Messages IS NULL!");
                        }
                    }

                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] Final UI Messages.Count = {Messages.Count}");
                    //System.Diagnostics.Debug.WriteLine($"[LoadConversation] Expected {actualCount} messages from DB, UI has {Messages.Count} messages");
                    //System.Diagnostics.Debug.WriteLine($"[LoadConversation] Messages count match: {(actualCount == Messages.Count ? "YES" : $"NO - DB={actualCount}, UI={Messages.Count}")}");
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] ===== ERROR =====");
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] {ex.GetType().Name}: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[LoadConversation] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] InnerException: {ex.InnerException.Message}");
                    System.Diagnostics.Debug.WriteLine($"[LoadConversation] InnerException StackTrace: {ex.InnerException.StackTrace}");
                }
            }
            finally
            {
                MainThread.BeginInvokeOnMainThread(() => IsBusy = false);
            }
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] ===== END =====");
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] Final state AFTER load: CurrentConversation={(CurrentConversation == null ? "null" : $"Id={CurrentConversation.Id}")}, Messages.Count={Messages.Count}");
            System.Diagnostics.Debug.WriteLine($"[LoadConversation] ====================================================================================");
        }

        [RelayCommand]
        public async Task DeleteCurrentConversation()
        {
            if (CurrentConversation == null) return;

            await _chatRepository.DeleteConversationAsync(CurrentConversation.Id);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                CurrentConversation = null!;
                Messages.Clear();
            });
        }

        private MessageViewModel CreateMessageViewModel(ChatMessage message)
        {
            var vm = new MessageViewModel(
                message,
                _clipboardService,
                DeleteMessageFromMenuAsync,
                RegenerateMessageFromMenuAsync,
                ContinueMessageFromMenuAsync,
                BranchMessageFromMenuAsync,
                EditMessageFromMenuAsync,
                SpeakMessageFromMenuAsync);
            vm.SearchTerm = SearchQuery ?? string.Empty;
            ApplyColorScheme(vm);
            return vm;
        }

        /// <summary>
        /// Stops any speech in progress. Called when the chat page goes away.
        ///
        /// Never throws: it runs from a teardown path, where an exception would mask whatever the real
        /// reason for leaving was. A device with no engine has nothing to stop, which is not a problem
        /// worth reporting.
        /// </summary>
        public async Task StopSpeakingAsync()
        {
            try
            {
                await _ttsService.StopAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ChatViewModel] Stopping speech failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Reads one message aloud, on request.
        ///
        /// Deliberately not gated on <c>IsBusy</c> like the mutating menu actions are: speaking reads
        /// the transcript and touches nothing, so wanting to hear the previous answer while the next
        /// one streams is a reasonable thing to want.
        /// </summary>
        private Task SpeakMessageFromMenuAsync(MessageViewModel messageVm)
        {
            if (messageVm is null || string.IsNullOrWhiteSpace(messageVm.Content))
            {
                return Task.CompletedTask;
            }

            // A second request replaces the first rather than queueing behind it: the router's
            // backends flush, and waiting to hear an answer you have moved on from is the behaviour
            // nobody wants.
            return SpeakSafelyAsync(messageVm.Content, reportErrors: true);
        }

        /// <summary>
        /// Speaks text without letting speech failures reach the chat.
        ///
        /// Two reasons for the guard, and both are real. <c>AsyncRelayCommand</c> drops unobserved
        /// exceptions, so an error thrown here on the menu path would simply vanish and the button
        /// would look broken. And on the automatic path there is no user action to attach an error
        /// to at all — a device with no voice must not turn into a chat error on every answer.
        /// </summary>
        private async Task SpeakSafelyAsync(string text, bool reportErrors)
        {
            try
            {
                // Markdown is stripped before it is spoken: the answer was written for a screen, and
                // every backend here reads characters literally.
                var speakable = SpeechText.Clean(text);

                if (string.IsNullOrEmpty(speakable))
                {
                    // Reachable when an answer is nothing but a code block. Saying nothing is better
                    // than reading punctuation aloud, but silence with no explanation looks like a
                    // broken button — so this case is worth a word on screen.
                    if (reportErrors)
                    {
                        MainThread.BeginInvokeOnMainThread(() =>
                            AgentStatusText = "There is nothing to read aloud in that message.");
                    }

                    return;
                }

                await _ttsService.SpeakAsync(speakable);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ChatViewModel] Speech failed: {ex.Message}");

                if (reportErrors)
                {
                    MainThread.BeginInvokeOnMainThread(() =>
                        AgentStatusText = $"Could not read that aloud: {ex.Message}");
                }
            }
        }

        private async Task DeleteMessageFromMenuAsync(MessageViewModel messageVm)
        {
            if (messageVm == null || CurrentConversation == null || IsBusy)
            {
                return;
            }

            IsBusy = true;
            try
            {
                var snapshot = Messages.ToList();
                var selectedIndex = snapshot.IndexOf(messageVm);
                if (selectedIndex < 0)
                {
                    return;
                }

                var toDelete = new List<MessageViewModel> { messageVm };
                if (messageVm.Role == MessageRole.User
                    && selectedIndex + 1 < snapshot.Count
                    && snapshot[selectedIndex + 1].Role == MessageRole.Assistant)
                {
                    toDelete.Add(snapshot[selectedIndex + 1]);
                }

                foreach (var vm in toDelete.Distinct())
                {
                    if (vm.Id > 0)
                    {
                        await _chatRepository.DeleteMessageAsync(vm.Id);
                    }
                }

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    foreach (var vm in toDelete.Distinct())
                    {
                        Messages.Remove(vm);
                    }
                });

                await UpdateConversationTimestampAsync();
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task RegenerateMessageFromMenuAsync(MessageViewModel messageVm)
        {
            if (messageVm == null || CurrentConversation == null || IsBusy)
            {
                return;
            }

            if (SelectedModel == null)
            {
                AddSystemMessage("Please select a model first.");
                return;
            }

            IsBusy = true;
            try
            {
                var snapshot = Messages.ToList();
                var selectedIndex = snapshot.IndexOf(messageVm);
                if (selectedIndex < 0)
                {
                    return;
                }

                int userIndex;
                int removeFromIndex;
                if (messageVm.Role == MessageRole.User)
                {
                    userIndex = selectedIndex;
                    removeFromIndex = userIndex + 1;
                }
                else
                {
                    var assistantIndex = selectedIndex;
                    userIndex = FindPreviousIndex(snapshot, assistantIndex - 1, MessageRole.User);
                    if (userIndex < 0)
                    {
                        AddSystemMessage("Could not find the user prompt for this response.");
                        return;
                    }

                    removeFromIndex = assistantIndex;
                }

                var prompt = snapshot[userIndex].Content ?? string.Empty;
                if (string.IsNullOrWhiteSpace(prompt))
                {
                    AddSystemMessage("Cannot regenerate an empty prompt.");
                    return;
                }

                var history = BuildConversationHistory(snapshot.Take(userIndex));
                var tail = snapshot.Skip(removeFromIndex).ToList();

                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    foreach (var vm in tail)
                    {
                        Messages.Remove(vm);
                    }
                });

                foreach (var vm in tail)
                {
                    if (vm.Id > 0)
                    {
                        await _chatRepository.DeleteMessageAsync(vm.Id);
                    }
                }

                var assistantEntity = new ChatMessage
                {
                    ConversationId = CurrentConversation.Id,
                    Role = MessageRole.Assistant,
                    Content = string.Empty,
                    Timestamp = DateTime.UtcNow
                };
                var assistantVm = CreateMessageViewModel(assistantEntity);
                assistantVm.IsStreaming = true;
                await MainThread.InvokeOnMainThreadAsync(() => Messages.Add(assistantVm));

                await StreamResponseIntoAsync(assistantVm, prompt, history, prependNewLine: false);

                int assistantMessageId = await _chatRepository.AddMessageAsync(assistantEntity);
                if (assistantEntity.Id <= 0 && assistantMessageId > 0)
                {
                    assistantEntity.Id = assistantMessageId;
                }
                else if (assistantEntity.Id <= 0)
                {
                    AddSystemMessage("Failed to save regenerated assistant response.");
                }

                await UpdateConversationTimestampAsync();
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task ContinueMessageFromMenuAsync(MessageViewModel messageVm)
        {
            if (messageVm == null || CurrentConversation == null || IsBusy)
            {
                return;
            }

            if (messageVm.Role != MessageRole.Assistant)
            {
                AddSystemMessage("Continue is only available for assistant messages.");
                return;
            }

            if (SelectedModel == null)
            {
                AddSystemMessage("Please select a model first.");
                return;
            }

            IsBusy = true;
            try
            {
                var snapshot = Messages.ToList();
                var assistantIndex = snapshot.IndexOf(messageVm);
                if (assistantIndex < 0)
                {
                    return;
                }

                var history = BuildConversationHistory(snapshot.Take(assistantIndex + 1));
                const string continuePrompt = "Continue your previous response from where it left off. Do not repeat prior text.";

                messageVm.IsStreaming = true;
                await StreamResponseIntoAsync(messageVm, continuePrompt, history, prependNewLine: true);

                if (messageVm.Id > 0)
                {
                    var updated = await _chatRepository.UpdateMessageAsync(messageVm.GetEntity());
                    if (!updated)
                    {
                        AddSystemMessage("Failed to save continued assistant response.");
                    }
                }
                else
                {
                    int insertedId = await _chatRepository.AddMessageAsync(messageVm.GetEntity());
                    if (insertedId > 0)
                    {
                        messageVm.GetEntity().Id = insertedId;
                    }
                    else
                    {
                        AddSystemMessage("Failed to save continued assistant response.");
                    }
                }

                await UpdateConversationTimestampAsync();
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task BranchMessageFromMenuAsync(MessageViewModel messageVm)
        {
            if (messageVm == null || CurrentConversation == null || IsBusy)
            {
                return;
            }

            IsBusy = true;
            try
            {
                var snapshot = Messages.ToList();
                var branchIndex = snapshot.IndexOf(messageVm);
                if (branchIndex < 0)
                {
                    return;
                }

                var branchSourceMessages = snapshot
                    .Take(branchIndex + 1)
                    .Where(m => m.Role == MessageRole.User || m.Role == MessageRole.Assistant)
                    .ToList();

                if (branchSourceMessages.Count == 0)
                {
                    AddSystemMessage("No branchable messages found at this point.");
                    return;
                }

                var branchedConversation = new Conversation
                {
                    Title = BuildBranchTitle(CurrentConversation.Title),
                    ModelUsed = CurrentConversation.ModelUsed,
                    Provider = CurrentConversation.Provider,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                var branchConversationId = await _chatRepository.CreateConversationAsync(branchedConversation);
                if (branchConversationId <= 0 || branchedConversation.Id <= 0)
                {
                    AddSystemMessage("Failed to create branch conversation.");
                    return;
                }

                foreach (var sourceVm in branchSourceMessages)
                {
                    var source = sourceVm.GetEntity();
                    var clonedMessage = new ChatMessage
                    {
                        ConversationId = branchedConversation.Id,
                        Role = source.Role,
                        Content = source.Content,
                        ThinkingContent = source.ThinkingContent,
                        Timestamp = source.Timestamp,
                        TokenCount = source.TokenCount,
                        ImageDataUrl = source.ImageDataUrl,
                        IsStreamed = source.IsStreamed
                    };

                    var newMessageId = await _chatRepository.AddMessageAsync(clonedMessage);
                    if (newMessageId <= 0 || clonedMessage.Id <= 0)
                    {
                        AddSystemMessage("Failed while copying messages to branch conversation.");
                        return;
                    }
                }

                await LoadConversation(branchedConversation.Id);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task EditMessageFromMenuAsync(MessageViewModel messageVm)
        {
            if (messageVm == null || messageVm.Role == MessageRole.System || IsBusy)
            {
                return;
            }

            var edited = await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                var title = messageVm.Role == MessageRole.User ? "Edit user message" : "Edit assistant message";
                return await (Application.Current?.Windows?.FirstOrDefault()?.Page?.DisplayPromptAsync(
                    title,
                    "Update message content:",
                    accept: "Save",
                    cancel: "Cancel",
                    initialValue: messageVm.Content,
                    maxLength: 2000000)
                    ?? Task.FromResult<string?>(null));
            });

            if (edited == null)
            {
                return;
            }

            messageVm.ReplaceContent(edited);
            if (messageVm.Id > 0)
            {
                var ok = await _chatRepository.UpdateMessageAsync(messageVm.GetEntity());
                if (!ok)
                {
                    AddSystemMessage("Failed to save edited message.");
                    return;
                }
            }

            await UpdateConversationTimestampAsync();
            RaiseTokenDisplayChanged();
            RefreshSearchMatches();
        }

        /// <summary>
        /// Raised when an on-device action needs approval before it is applied.
        ///
        /// The page owns the dialog, matching how the rest of this app does user prompts. With no
        /// subscriber the action is <b>refused</b> rather than applied — an unattended write to the
        /// user's records is the one failure mode this whole path exists to prevent, so the default
        /// has to be "no".
        /// </summary>
        public Func<AgentRun, Task<bool>>? ConfirmationRequested { get; set; }

        /// <summary>
        /// Runs one turn on the agent, or returns null when the caller should fall back to the cloud
        /// path.
        ///
        /// Answer text is streamed into <paramref name="assistantVm"/> as it arrives, so a turn the
        /// model answers renders token by token instead of appearing all at once. This matters more
        /// than it looks: the agent is now the default path even for cloud, so without it enabling
        /// tool calling would have silently cost every reply its streaming.
        ///
        /// The agent's tool-selection turn is deliberately not forwarded. Its output is a tool call,
        /// and on the local path that is raw JSON — forwarding it would print the call into the chat.
        /// </summary>
        /// <summary>
        /// The provider and model to record for the turn about to be sent.
        ///
        /// Asks the router which backend would serve the request rather than reading the provider
        /// setting, because the two disagree exactly when it matters. Measured on the X663B: a
        /// conversation answered entirely by llama.cpp, with the device in airplane mode, was
        /// persisted as <c>Provider=Chutes, ModelUsed=google/gemma-4-31B-turbo-TEE</c> — the model
        /// picker's stale cloud selection, which is also what the picker button displayed while
        /// the local model was the one actually running.
        ///
        /// On the local backend the cloud model picker is not what produced the answer, so naming
        /// it would be a fabrication; the local catalogue's display name is the accurate label.
        ///
        /// ⚠ Reports the <b>chat lane</b>. With the agent lane pointed at a different backend, a
        /// command answered by a cloud agent is still labelled with the local chat model. The
        /// alternative — labelling by the agent lane — would misname the common case instead of the
        /// rare one, and a conversation records a single provider however many lanes served it.
        /// </summary>
        private (string Provider, string ModelUsed) DescribeActiveBackend()
        {
            if (!_agentService.ActiveBackendIsLocal)
            {
                return (_settingsService.AiProvider, SelectedModel?.DisplayName ?? "Unknown");
            }

            var local = LocalModelCatalog.FindById(_settingsService.LocalLlmModelId);
            return ("Local", local?.DisplayName ?? "Local model");
        }

        private async Task<AgentRun?> TryRunAgentAsync(
            string prompt,
            IReadOnlyList<ChatApiMessage> conversationHistory,
            MessageViewModel assistantVm)
        {
            try
            {
                // The history already ends with the current user turn, and RunAsync re-adds the
                // prompt. Passing it twice would duplicate the question and spend prefill on it.
                var history = conversationHistory.Count > 0
                    && string.Equals(conversationHistory[^1].Role, "user", StringComparison.OrdinalIgnoreCase)
                        ? conversationHistory.Take(conversationHistory.Count - 1).ToList()
                        : conversationHistory;

                // Appended on the UI thread, matching how the direct cloud stream updates this same
                // view model. BeginInvokeOnMainThread queues in order, so the final replace below
                // cannot overtake a delta.
                //
                // The local backend streams its chain-of-thought on the same channel as its answer,
                // so the raw deltas have to be sorted before they reach the view. Stateful rather
                // than a post-hoc regex because the tags can be split across deltas — see
                // ThinkingStreamSplitter.
                var splitter = new ThinkingStreamSplitter();

                void OnAnswerDelta(string delta)
                {
                    var (thinking, answer) = splitter.Push(delta);

                    if (thinking.Length > 0)
                    {
                        MainThread.BeginInvokeOnMainThread(() => assistantVm.AppendThinkingContent(thinking));
                    }

                    if (answer.Length > 0)
                    {
                        MainThread.BeginInvokeOnMainThread(() => assistantVm.UpdateContent(answer));
                    }
                }

                // The answer only starts streaming after the tool round, and the first thing in that
                // round is a prefill measured in tens of seconds on this device — so without this the
                // turn looks like a freeze. Only the stage is reported; the selection turn's *output*
                // is still never forwarded (see the class comment above).
                var progress = new AgentStageProgress(text => AgentStatusText = text);

                var run = await _agentService.RunAsync(
                    prompt,
                    ToLlmHistory(history),
                    progress: progress,
                    onAnswerDelta: OnAnswerDelta);

                if (run.Status != AgentStatus.AwaitingConfirmation || run.ProposedAction is null)
                {
                    return run;
                }

                var approved = ConfirmationRequested is not null
                    && await ConfirmationRequested(run);

                if (!approved)
                {
                    return AgentRun.Simple(
                        $"Cancelled — nothing was changed. ({run.ProposedAction.Describe()})");
                }

                return await _agentService.ConfirmAsync(
                    run, progress: progress, onAnswerDelta: OnAnswerDelta);
            }
            catch (LlmBackendUnavailableException ex)
            {
                // Whichever backend was selected cannot run — local not compiled in or missing its
                // model, cloud with no key or no model id. Reported rather than silently issuing a
                // request against a backend the user did not choose. The message is backend-neutral
                // because the agent now runs on both, and `ex.Message` already names the real cause.
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Agent unavailable: {ex.Message}");
                return AgentRun.Simple($"The assistant could not run: {ex.Message}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SendMessage] Agent failed: {ex}");
                return AgentRun.Simple($"The request failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Bridges the agent's stage reports to the status line.
        ///
        /// Deliberately <b>not</b> <see cref="Progress{T}"/>: that captures whichever
        /// <see cref="System.Threading.SynchronizationContext"/> was current when it was constructed,
        /// so "does this reach the UI thread?" would depend on where the object happened to be built.
        /// That is true today and would silently stop being true if this were ever constructed off
        /// the UI thread. An explicit hop matches how every other update in this class reaches the
        /// view, and cannot change behaviour if the construction site moves.
        /// </summary>
        private sealed class AgentStageProgress : IProgress<AgentStage>
        {
            private readonly Action<string> _setText;

            public AgentStageProgress(Action<string> setText) => _setText = setText;

            public void Report(AgentStage value)
            {
                var text = AgentStageText.Describe(value) ?? string.Empty;
                MainThread.BeginInvokeOnMainThread(() => _setText(text));
            }
        }

        /// <summary>
        /// Converts chat history to the agent's message type.
        ///
        /// System messages are dropped: the agent supplies its own, and carrying a cloud system
        /// prompt into an on-device turn would spend prefill on instructions written for a
        /// different model.
        /// </summary>
        private static List<LlmMessage> ToLlmHistory(IReadOnlyList<ChatApiMessage> history) =>
            history
                // Content is object-typed because it may hold a multimodal content array. Only
                // plain text can be replayed to the local model, so anything else is dropped rather
                // than stringified into nonsense.
                .Select(m => (Role: m.Role, Text: m.Content as string))
                .Where(m => !string.IsNullOrWhiteSpace(m.Text))
                .Select(m => string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                    ? LlmMessage.Assistant(m.Text!)
                    : LlmMessage.User(m.Text!))
                .ToList();

        private async Task StreamResponseIntoAsync(
            MessageViewModel targetMessage,
            string prompt,
            List<ChatApiMessage> conversationHistory,
            bool prependNewLine)
        {
            string apiKey = GetCurrentProviderApiKey();
            string? streamError = null;
            var streamedContent = new StringBuilder();
            var shouldInsertNewline = prependNewLine
                && !string.IsNullOrEmpty(targetMessage.Content)
                && !targetMessage.Content.EndsWith('\n');

            if (shouldInsertNewline)
            {
                MainThread.BeginInvokeOnMainThread(() => targetMessage.UpdateContent("\n"));
            }

            await Task.Run(async () =>
            {
                await foreach (var chunk in _aiService.GenerateTextStreamAsync(
                    provider: _settingsService.AiProvider,
                    apiKey: apiKey,
                    model: SelectedModel!.Id,
                    prompt: prompt,
                    conversationHistory: conversationHistory))
                {
                    if (!string.IsNullOrEmpty(chunk.Error))
                    {
                        streamError = chunk.Error;
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            targetMessage.UpdateContent($"Error: {chunk.Error}");
                            targetMessage.CompleteStreaming();
                        });
                        break;
                    }

                    if (chunk.IsComplete)
                    {
                        MainThread.BeginInvokeOnMainThread(() => targetMessage.CompleteStreaming());
                        break;
                    }

                    if (!string.IsNullOrEmpty(chunk.Content))
                    {
                        streamedContent.Append(chunk.Content);
                        MainThread.BeginInvokeOnMainThread(() => targetMessage.UpdateContent(chunk.Content));
                    }
                }
            });

            if (streamedContent.Length == 0 && !string.IsNullOrEmpty(streamError))
            {
                return;
            }

            if (streamedContent.Length == 0)
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    targetMessage.UpdateContent("Empty response from provider.");
                    targetMessage.CompleteStreaming();
                });
            }

            if (targetMessage.IsStreaming)
            {
                MainThread.BeginInvokeOnMainThread(() => targetMessage.CompleteStreaming());
            }
        }

        private List<ChatApiMessage> BuildConversationHistory(IEnumerable<MessageViewModel> sourceMessages)
        {
            var history = new List<ChatApiMessage>();
            foreach (var msg in sourceMessages)
            {
                if (msg.Role == MessageRole.System || string.IsNullOrWhiteSpace(msg.Content))
                {
                    continue;
                }

                history.Add(new ChatApiMessage
                {
                    Role = msg.Role == MessageRole.User ? "user" : "assistant",
                    Content = msg.Content
                });
            }

            return history;
        }

        private string GetCurrentProviderApiKey()
        {
            return (_settingsService.AiProvider switch
            {
                "OpenAIProxy" => _settingsService.OpenAiProxyApiKey?.Trim(),
                "ZAI" => _settingsService.ZaiApiKey?.Trim(),
                "Chutes" => _settingsService.ChutesApiKey?.Trim(),
                _ => _settingsService.OpenRouterApiKey?.Trim()
            }) ?? string.Empty;
        }

        private static int FindPreviousIndex(IReadOnlyList<MessageViewModel> messages, int startIndex, MessageRole role)
        {
            for (int i = Math.Min(startIndex, messages.Count - 1); i >= 0; i--)
            {
                if (messages[i].Role == role)
                {
                    return i;
                }
            }

            return -1;
        }

        private static int FindNextIndex(IReadOnlyList<MessageViewModel> messages, int startIndex, MessageRole role)
        {
            for (int i = Math.Max(0, startIndex); i < messages.Count; i++)
            {
                if (messages[i].Role == role)
                {
                    return i;
                }
            }

            return -1;
        }

        private async Task UpdateConversationTimestampAsync()
        {
            if (CurrentConversation == null)
            {
                return;
            }

            CurrentConversation.UpdatedAt = DateTime.UtcNow;
            await _chatRepository.UpdateConversationAsync(CurrentConversation);
            RaiseTokenDisplayChanged();
        }

        private static string BuildBranchTitle(string sourceTitle)
        {
            var baseTitle = string.IsNullOrWhiteSpace(sourceTitle) ? "New Conversation" : sourceTitle.Trim();
            const string suffix = " (Branch)";
            if (baseTitle.EndsWith(suffix, StringComparison.Ordinal))
            {
                return baseTitle;
            }

            var candidate = baseTitle + suffix;
            return candidate.Length <= 200 ? candidate : candidate[..200];
        }

        private void UpdateSearchStatus()
        {
            if (_searchHits.Count == 0 || _searchCursor < 0)
            {
                if (string.IsNullOrWhiteSpace(SearchQuery))
                {
                    SearchStatusText = string.Empty;
                    return;
                }

                SearchStatusText = _searchHits.Count == 0
                    ? "No matches"
                    : $"{_searchHits.Count} matches (use arrows)";
                return;
            }

            var hit = _searchHits[_searchCursor];
            SearchStatusText = $"{_searchCursor + 1} / {_searchHits.Count} (msg {hit.MessageIndex + 1}, {hit.Source}, pos {hit.CharIndex + 1})";
        }

        private void AddSearchHitsForText(List<SearchHit> target, int messageIndex, string sourceText, string source, string query)
        {
            if (string.IsNullOrEmpty(sourceText) || string.IsNullOrEmpty(query))
            {
                return;
            }

            int currentIndex = 0;
            while (currentIndex < sourceText.Length)
            {
                var found = sourceText.IndexOf(query, currentIndex, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                {
                    break;
                }

                target.Add(new SearchHit(messageIndex, found, source));
                currentIndex = found + Math.Max(1, query.Length);
            }
        }

        private void AddSearchHitsForText(int messageIndex, string sourceText, string source, string query)
        {
            AddSearchHitsForText(_searchHits, messageIndex, sourceText, source, query);
        }

        private void ApplySearchTermToAllMessages()
        {
            var term = SearchQuery ?? string.Empty;
            foreach (var message in Messages)
            {
                message.SearchTerm = term;
            }
        }

        private async Task ApplySearchQueryWithDebounceAsync(string? value)
        {
            _searchDebounceCts?.Cancel();
            _searchDebounceCts?.Dispose();
            _searchDebounceCts = new CancellationTokenSource();
            var token = _searchDebounceCts.Token;

            if (string.IsNullOrWhiteSpace(value))
            {
                ApplySearchTermToAllMessages();
                RefreshSearchMatches(selectFirstMatch: false);
                return;
            }

            try
            {
                await Task.Delay(SearchDebounceMilliseconds, token);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                // Run search hit scanning on a background thread to avoid blocking the UI
                string query = value!.Trim();
                List<SearchHit> hits = await Task.Run(() =>
                {
                    var results = new List<SearchHit>();
                    // Snapshot messages on main thread before background work
                    var snapshot = MainThread.InvokeOnMainThreadAsync(() => Messages.ToList()).GetAwaiter().GetResult();
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        if (token.IsCancellationRequested) break;
                        var message = snapshot[i];
                        AddSearchHitsForText(results, i, message.Content ?? string.Empty, "content", query);
                        AddSearchHitsForText(results, i, message.ThinkingContent ?? string.Empty, "thinking", query);
                    }
                    return results;
                }, token);

                if (token.IsCancellationRequested)
                {
                    return;
                }

                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    _searchHits.Clear();
                    foreach (var hit in hits)
                    {
                        _searchHits.Add(hit);
                    }
                    _searchCursor = _searchHits.Count > 0 ? 0 : -1;
                    UpdateSearchStatus();
                    ApplyActiveSearchHitToAllMessages();
                    ApplySearchTermToAllMessages();
                });
            }
            catch (TaskCanceledException)
            {
                // expected when user keeps typing
            }
        }

        private void ApplyActiveSearchHitToAllMessages()
        {
            SearchHit? activeHit = (_searchCursor >= 0 && _searchCursor < _searchHits.Count)
                ? _searchHits[_searchCursor]
                : null;

            for (int i = 0; i < Messages.Count; i++)
            {
                var message = Messages[i];
                if (activeHit.HasValue && activeHit.Value.MessageIndex == i)
                {
                    message.ActiveSearchSource = activeHit.Value.Source;
                    message.ActiveSearchCharIndex = activeHit.Value.CharIndex;
                }
                else
                {
                    message.ActiveSearchSource = string.Empty;
                    message.ActiveSearchCharIndex = -1;
                }
            }
        }

        private static SearchNavigationTarget ToNavigationTarget(SearchHit hit)
            => new(hit.MessageIndex, hit.CharIndex, hit.Source);

        private void ApplyColorSchemeToAllMessages()
        {
            foreach (var message in Messages)
            {
                ApplyColorScheme(message);
            }
        }

        private void ApplyColorScheme(MessageViewModel messageVm)
        {
            var palette = GetActiveColorPalette();
            if (messageVm.Role == MessageRole.User)
            {
                messageVm.BubbleBackgroundColor = palette.UserBubble;
                messageVm.MessageTextColor = palette.UserText;
                messageVm.HeaderTextColor = palette.UserText;
                messageVm.TimestampTextColor = palette.UserTimestamp;
                messageVm.ThinkingBackgroundColor = palette.ThinkingBackground;
            }
            else
            {
                messageVm.BubbleBackgroundColor = palette.AssistantBubble;
                messageVm.MessageTextColor = palette.AssistantText;
                messageVm.HeaderTextColor = palette.AssistantText;
                messageVm.TimestampTextColor = palette.AssistantTimestamp;
                messageVm.ThinkingBackgroundColor = palette.ThinkingBackground;
            }
        }

        private ChatColorPalette GetActiveColorPalette()
        {
            var scheme = (_settingsService.ChatColorScheme ?? "classic").Trim().ToLowerInvariant();
            return scheme switch
            {
                "forest" => new ChatColorPalette(
                    Color.FromArgb("#1B5E20"),
                    Colors.White,
                    Color.FromArgb("#E8F5E9"),
                    Color.FromArgb("#1B4332"),
                    Color.FromArgb("#C8E6C9"),
                    Colors.White.WithAlpha(0.8f),
                    Color.FromArgb("#2D6A4F").WithAlpha(0.8f)),
                "sunset" => new ChatColorPalette(
                    Color.FromArgb("#E65100"),
                    Colors.White,
                    Color.FromArgb("#FFF3E0"),
                    Color.FromArgb("#4E342E"),
                    Color.FromArgb("#FFE0B2"),
                    Colors.White.WithAlpha(0.8f),
                    Color.FromArgb("#6D4C41").WithAlpha(0.8f)),
                "mono" => new ChatColorPalette(
                    Color.FromArgb("#212121"),
                    Colors.White,
                    Color.FromArgb("#F5F5F5"),
                    Color.FromArgb("#212121"),
                    Color.FromArgb("#E0E0E0"),
                    Colors.White.WithAlpha(0.75f),
                    Color.FromArgb("#616161").WithAlpha(0.75f)),
                _ => new ChatColorPalette(
                    Color.FromArgb("#007AFF"),
                    Colors.White,
                    Color.FromArgb("#E5E5EA"),
                    Colors.Black,
                    Color.FromArgb("#FFF9C4"),
                    Colors.White.WithAlpha(0.8f),
                    Colors.Black.WithAlpha(0.6f))
            };
        }

        private static int EstimateTokens(string? content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return 0;
            }

            return Math.Max(1, content.Length / 4);
        }

        private void RaiseTokenDisplayChanged()
        {
            OnPropertyChanged(nameof(TotalConversationTokens));
            OnPropertyChanged(nameof(TotalConversationTokensText));
        }

        private static string NormalizeExportFormat(string? format)
        {
            var normalized = (format ?? "json").Trim().ToLowerInvariant();
            return normalized == "md" ? "md" : "json";
        }

        private static string BuildSafeFileName(string? title)
        {
            var raw = string.IsNullOrWhiteSpace(title) ? "conversation" : title.Trim();
            var invalid = Path.GetInvalidFileNameChars();
            var sanitized = new string(raw.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            return string.IsNullOrWhiteSpace(sanitized) ? "conversation" : sanitized;
        }

        private static string BuildMarkdownExport(ConversationExportDocument exportDoc)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Conversation Export");
            sb.AppendLine();
            sb.AppendLine($"- Title: {exportDoc.Conversation?.Title}");
            sb.AppendLine($"- Provider: {exportDoc.Conversation?.Provider}");
            sb.AppendLine($"- Model: {exportDoc.Conversation?.ModelUsed}");
            sb.AppendLine($"- ExportedAtUtc: {DateTime.UtcNow:O}");
            sb.AppendLine();
            sb.AppendLine("```json");
            sb.AppendLine(JsonSerializer.Serialize(exportDoc, new JsonSerializerOptions { WriteIndented = true }));
            sb.AppendLine("```");
            return sb.ToString();
        }

        private static ConversationExportDocument? ParseMarkdownImport(string markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown))
            {
                return null;
            }

            var match = Regex.Match(markdown, "```json\\s*(?<payload>[\\s\\S]*?)\\s*```", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                return null;
            }

            return JsonSerializer.Deserialize<ConversationExportDocument>(match.Groups["payload"].Value);
        }

        private static bool TryValidateImport(ConversationExportDocument doc, out string? error)
        {
            if (doc.Version <= 0)
            {
                error = "Unsupported export version.";
                return false;
            }

            if (doc.Messages == null || doc.Messages.Count == 0)
            {
                error = "No messages found in import.";
                return false;
            }

            foreach (var msg in doc.Messages)
            {
                if (string.IsNullOrWhiteSpace(msg.Role))
                {
                    error = "Message role is missing.";
                    return false;
                }

                var roleNormalized = msg.Role.Trim().ToLowerInvariant();
                if (roleNormalized != "user" && roleNormalized != "assistant" && roleNormalized != "system")
                {
                    error = $"Unsupported message role '{msg.Role}'.";
                    return false;
                }

                if (msg.Content == null)
                {
                    error = "Message content cannot be null.";
                    return false;
                }
            }

            error = null;
            return true;
        }

        private void AddSystemMessage(string content)
        {
            var message = new ChatMessage
            {
                Role = MessageRole.System,
                Content = content,
                Timestamp = DateTime.UtcNow
            };
            MainThread.BeginInvokeOnMainThread(() => Messages.Add(CreateMessageViewModel(message)));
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

        private string BuildEffectiveUserMessage(string typedMessage)
        {
            if (!HasTextAttachment)
            {
                return typedMessage;
            }

            var builder = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(typedMessage))
            {
                builder.AppendLine(typedMessage.TrimEnd());
                builder.AppendLine();
            }

            builder.AppendLine($"[Attached file: {AttachedTextFileName}]");
            builder.Append(AttachedTextContent);
            return builder.ToString();
        }

        private sealed class ConversationExportDocument
        {
            public int Version { get; set; }
            public ConversationExportMeta? Conversation { get; set; }
            public List<ConversationExportMessage> Messages { get; set; } = new();
        }

        private sealed class ConversationExportMeta
        {
            public string Title { get; set; } = string.Empty;
            public string Provider { get; set; } = string.Empty;
            public string ModelUsed { get; set; } = string.Empty;
            public DateTime CreatedAtUtc { get; set; }
            public DateTime UpdatedAtUtc { get; set; }
        }

        private sealed class ConversationExportMessage
        {
            public string Role { get; set; } = string.Empty;
            public string Content { get; set; } = string.Empty;
            public string? ThinkingContent { get; set; }
            public DateTime TimestampUtc { get; set; }
            public string? ImageDataUrl { get; set; }
            public bool IsStreamed { get; set; }
            public int TokenCount { get; set; }
        }

        public readonly record struct SearchNavigationTarget(int MessageIndex, int CharIndex, string Source);
        private readonly record struct SearchHit(int MessageIndex, int CharIndex, string Source);
        private readonly record struct ChatColorPalette(
            Color UserBubble,
            Color UserText,
            Color AssistantBubble,
            Color AssistantText,
            Color ThinkingBackground,
            Color UserTimestamp,
            Color AssistantTimestamp);
    }
}
