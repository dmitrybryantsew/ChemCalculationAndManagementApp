using ChemCalculationAndManagementApp.ViewModels;
using ChemCalculationAndManagementApp.Converters;
using ChemCalculationAndManagementApp.Services;
using CommunityToolkit.Maui.Views;
using System.Collections.Specialized;

namespace ChemCalculationAndManagementApp;

[QueryProperty(nameof(ConversationId), "conversationId")]
public partial class ChatPage : ContentPage
{
	private int _conversationId;
#if WINDOWS
    private Microsoft.UI.Xaml.Controls.TextBox? _windowsEditor;
#endif
#if ANDROID
    private Android.Widget.EditText? _androidEditor;
    private Android.Views.View.IOnKeyListener? _androidKeyListener;
#endif

	// This property is set by MAUI navigation when navigating with ?conversationId=X
	public int ConversationId
	{
		set
		{
			System.Diagnostics.Debug.WriteLine($"[ChatPage] ====================================================================================");
			System.Diagnostics.Debug.WriteLine($"[ChatPage] ===== ConversationId PROPERTY SETTER =====");
			System.Diagnostics.Debug.WriteLine($"[ChatPage] MAUI Navigation triggered: ConversationId property being set");
			System.Diagnostics.Debug.WriteLine($"[ChatPage] Navigation parameter: conversationId={value}");
			System.Diagnostics.Debug.WriteLine($"[ChatPage] Thread={Thread.CurrentThread.ManagedThreadId}, IsMainThread={MainThread.IsMainThread}");
			System.Diagnostics.Debug.WriteLine($"[ChatPage] Mode: {(value == -1 ? "NEW CONVERSATION (no DB entry yet)" : $"LOAD EXISTING CONVERSATION {value}")}");
			System.Diagnostics.Debug.WriteLine($"[ChatPage] Calling LoadConversationAsync...");
			_ = LoadConversationAsync(value);
			System.Diagnostics.Debug.WriteLine($"[ChatPage] LoadConversationAsync initiated (fire-and-forget)");
			System.Diagnostics.Debug.WriteLine($"[ChatPage] ===== ConversationId PROPERTY SETTER END =====");
			System.Diagnostics.Debug.WriteLine($"[ChatPage] ====================================================================================");
		}
	}

	public ChatPage(ChatViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
        AttachEditorKeyHandling();
        viewModel.Messages.CollectionChanged += OnMessagesCollectionChanged;

        if (Resources.TryGetValue("MessageTemplateSelector", out var selectorObj) &&
            selectorObj is ChemCalculationAndManagementApp.Converters.MessageTemplateSelector selector)
        {
            if (selector.UserTemplate == null &&
                Resources.TryGetValue("UserMessageTemplate", out var userTemplateObj) &&
                userTemplateObj is DataTemplate userTemplate)
            {
                selector.UserTemplate = userTemplate;
            }

            if (selector.AssistantTemplate == null &&
                Resources.TryGetValue("AssistantMessageTemplate", out var assistantTemplateObj) &&
                assistantTemplateObj is DataTemplate assistantTemplate)
            {
                selector.AssistantTemplate = assistantTemplate;
            }

            if (selector.SystemTemplate == null &&
                Resources.TryGetValue("SystemTemplate", out var systemTemplateObj) &&
                systemTemplateObj is DataTemplate systemTemplate)
            {
                selector.SystemTemplate = systemTemplate;
            }

            if (MessagesCollectionView != null)
            {
                MessagesCollectionView.ItemTemplate = selector;
            }
        }
	}

    private async Task SendFromEditorAsync()
    {
        if (BindingContext is not ChatViewModel vm || vm.IsBusy)
        {
            return;
        }

        await vm.SendMessageCommand.ExecuteAsync(null);
    }

    private async void OnLoadTextFileClicked(object sender, EventArgs e)
    {
        try
        {
            var fileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                { DevicePlatform.WinUI, new[] { ".txt", ".md", ".log", ".json", ".csv", ".xml" } },
                { DevicePlatform.Android, new[] { "text/*", "application/json", "application/xml" } },
                { DevicePlatform.iOS, new[] { "public.plain-text", "net.daringfireball.markdown" } },
                { DevicePlatform.MacCatalyst, new[] { "public.plain-text", "net.daringfireball.markdown" } }
            });

            var result = await FilePicker.PickAsync(new PickOptions
            {
                PickerTitle = "Select a text file",
                FileTypes = fileTypes
            });

            if (result == null || string.IsNullOrWhiteSpace(result.FullPath))
            {
                return;
            }

            var fileContent = await File.ReadAllTextAsync(result.FullPath);
            if (BindingContext is ChatViewModel vm)
            {
                vm.SetTextAttachment(result.FileName, fileContent);
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Load File Error", ex.Message, "OK");
        }
    }

    private void OnUserMessageEditorHandlerChanged(object? sender, EventArgs e)
    {
        AttachEditorKeyHandling();
    }

    private void AttachEditorKeyHandling()
    {
#if WINDOWS
        AttachWindowsEditorKeyHandling();
#endif
#if ANDROID
        AttachAndroidEditorKeyHandling();
#endif
    }

#if WINDOWS
    private void AttachWindowsEditorKeyHandling()
    {
        if (UserMessageEditor?.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.TextBox editor)
        {
            return;
        }

        if (_windowsEditor != null)
        {
            _windowsEditor.PreviewKeyDown -= OnWindowsEditorKeyDown;
        }

        _windowsEditor = editor;
        _windowsEditor.AcceptsReturn = true;
        _windowsEditor.TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap;
        Microsoft.UI.Xaml.Controls.ScrollViewer.SetVerticalScrollBarVisibility(
            _windowsEditor,
            Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Auto);
        _windowsEditor.PreviewKeyDown += OnWindowsEditorKeyDown;
    }

    private async void OnWindowsEditorKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        bool isCtrlPressed = Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (isCtrlPressed && e.Key == Windows.System.VirtualKey.F)
        {
            e.Handled = true;
            ToggleSearchPanelAndFocus();
            return;
        }

        if (e.Key != Windows.System.VirtualKey.Enter)
        {
            return;
        }

        if (isCtrlPressed)
        {
            return;
        }

        e.Handled = true;
        await SendFromEditorAsync();
    }
#endif

#if ANDROID
    private sealed class EnterKeyListener : Java.Lang.Object, Android.Views.View.IOnKeyListener
    {
        private readonly ChatPage _page;

        public EnterKeyListener(ChatPage page)
        {
            _page = page;
        }

        public bool OnKey(Android.Views.View? v, [Android.Runtime.GeneratedEnum] Android.Views.Keycode keyCode, Android.Views.KeyEvent? e)
        {
            if (keyCode == Android.Views.Keycode.F && e?.Action == Android.Views.KeyEventActions.Down && e.IsCtrlPressed)
            {
                MainThread.BeginInvokeOnMainThread(() => _page.ToggleSearchPanelAndFocus());
                return true;
            }

            if (keyCode != Android.Views.Keycode.Enter || e?.Action != Android.Views.KeyEventActions.Down)
            {
                return false;
            }

            if (e.IsCtrlPressed)
            {
                return false;
            }

            MainThread.BeginInvokeOnMainThread(async () => await _page.SendFromEditorAsync());
            return true;
        }
    }

    private void AttachAndroidEditorKeyHandling()
    {
        if (UserMessageEditor?.Handler?.PlatformView is not Android.Widget.EditText editor)
        {
            return;
        }

        _androidEditor = editor;
        _androidEditor.SetHorizontallyScrolling(false);
        _androidEditor.VerticalScrollBarEnabled = true;
        _androidEditor.OverScrollMode = Android.Views.OverScrollMode.Always;
        _androidKeyListener ??= new EnterKeyListener(this);
        _androidEditor.SetOnKeyListener(_androidKeyListener);
    }
#endif

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Auto-load models when entering page
        if (BindingContext is ChatViewModel vm && vm.AvailableModels.Count == 0)
        {
            vm.LoadModelsCommand.Execute(null);
        }

        // Refresh image preview after cache clearing in OnDisappearing
        if (BindingContext is ChatViewModel chatViewModel)
        {
            chatViewModel.RefreshImageCommand.Execute(null);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        // NOTE: Don't clear cache here anymore - it was causing the selected image preview to disappear
        // The image preview will be refreshed in OnAppearing via RefreshImageCommand
        // StringToImageSourceConverter.ClearCache();
        System.Diagnostics.Debug.WriteLine("[ChatPage] OnDisappearing: Cache clearing disabled to preserve image preview");
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();

        if (BindingContext is ChatViewModel vm)
        {
            vm.Messages.CollectionChanged -= OnMessagesCollectionChanged;
            vm.Messages.CollectionChanged += OnMessagesCollectionChanged;
        }
    }

    private async Task LoadConversationAsync(int conversationId)
    {
        System.Diagnostics.Debug.WriteLine($"[ChatPage] ====================================================================================");
        System.Diagnostics.Debug.WriteLine($"[ChatPage] ===== LoadConversationAsync START =====");
        System.Diagnostics.Debug.WriteLine($"[ChatPage] LoadConversationAsync called with conversationId={conversationId}");
        System.Diagnostics.Debug.WriteLine($"[ChatPage] Thread={Thread.CurrentThread.ManagedThreadId}, IsMainThread={MainThread.IsMainThread}");
        System.Diagnostics.Debug.WriteLine($"[ChatPage] BindingContext type: {BindingContext?.GetType().Name ?? "null"}");
        if (BindingContext is ChatViewModel chatViewModel)
        {
            System.Diagnostics.Debug.WriteLine($"[ChatPage] ChatViewModel state before load:");
            System.Diagnostics.Debug.WriteLine($"[ChatPage]   CurrentConversation: {(chatViewModel.CurrentConversation == null ? "null" : $"Id={chatViewModel.CurrentConversation.Id}")}");
            System.Diagnostics.Debug.WriteLine($"[ChatPage]   Messages.Count: {chatViewModel.Messages.Count}");

            // Special case: conversationId=-1 means "start fresh" (no DB entry until first message)
            // Conversation will be created automatically when user sends their first message
            if (conversationId == -1)
            {
                System.Diagnostics.Debug.WriteLine($"[ChatPage] ----- NEW CONVERSATION MODE (conversationId=-1) -----");
                System.Diagnostics.Debug.WriteLine($"[ChatPage] Starting fresh conversation (no DB entry yet - will be created on first message)");
                System.Diagnostics.Debug.WriteLine($"[ChatPage] Clearing UI state for new conversation");
                System.Diagnostics.Debug.WriteLine($"[ChatPage] Current flow: User types message -> SendMessage creates conversation -> Messages saved");
                // No-op: UI starts fresh, conversation created in SendMessage when first message is sent
                System.Diagnostics.Debug.WriteLine($"[ChatPage] UI state: Ready for new conversation - awaiting first message");
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"[ChatPage] ----- EXISTING CONVERSATION MODE (conversationId={conversationId}) -----");
                System.Diagnostics.Debug.WriteLine($"[ChatPage] Loading existing conversation {conversationId} from database");
                System.Diagnostics.Debug.WriteLine($"[ChatPage] Calling LoadConversationCommand.ExecuteAsync...");
                await chatViewModel.LoadConversationCommand.ExecuteAsync(conversationId);
                System.Diagnostics.Debug.WriteLine($"[ChatPage] LoadConversationCommand.ExecuteAsync completed");
                System.Diagnostics.Debug.WriteLine($"[ChatPage] ChatViewModel state after load:");
                System.Diagnostics.Debug.WriteLine($"[ChatPage]   CurrentConversation: {(chatViewModel.CurrentConversation == null ? "null" : $"Id={chatViewModel.CurrentConversation.Id}")}");
                System.Diagnostics.Debug.WriteLine($"[ChatPage]   Messages.Count: {chatViewModel.Messages.Count}");

                if (chatViewModel.Messages.Count == 0)
                {
                    System.Diagnostics.Debug.WriteLine($"[ChatPage] *** WARNING: Loaded conversation but Messages.Count is 0! ***");
                    System.Diagnostics.Debug.WriteLine($"[ChatPage] This indicates messages are not being retrieved from the database!");
                    System.Diagnostics.Debug.WriteLine($"[ChatPage] Possible causes:");
                    System.Diagnostics.Debug.WriteLine($"[ChatPage]   1. Conversation exists but has no messages (never sent or all deleted)");
                    System.Diagnostics.Debug.WriteLine($"[ChatPage]   2. Messages were saved with wrong ConversationId");
                    System.Diagnostics.Debug.WriteLine($"[ChatPage]   3. GetMessagesAsync query is not finding the messages");
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[ChatPage] SUCCESS: {chatViewModel.Messages.Count} messages loaded into UI");
                    await ScrollToLastMessageAsync(animate: false);
                }
            }
        }
        else
        {
            System.Diagnostics.Debug.WriteLine($"[ChatPage] ERROR: BindingContext is not a ChatViewModel!");
            System.Diagnostics.Debug.WriteLine($"[ChatPage] BindingContext is: {BindingContext?.GetType().FullName ?? "null"}");
        }
        System.Diagnostics.Debug.WriteLine($"[ChatPage] ===== LoadConversationAsync END =====");
        System.Diagnostics.Debug.WriteLine($"[ChatPage] ====================================================================================");
    }

    private async void OnShowHistoryClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(ConversationListPage));
    }

    private async void OnToggleSearchClicked(object sender, EventArgs e)
    {
        ToggleSearchPanelAndFocus();
        if (BindingContext is ChatViewModel vm && vm.IsSearchPanelVisible)
        {
            vm.RefreshSearchMatches(selectFirstMatch: false);
        }
    }

    private async void OnSearchNextClicked(object sender, EventArgs e)
    {
        if (BindingContext is not ChatViewModel vm)
        {
            return;
        }

        var target = vm.MoveSearchNext();
        await ScrollToSearchTargetAsync(target, animate: true);
    }

    private async void OnSearchPreviousClicked(object sender, EventArgs e)
    {
        if (BindingContext is not ChatViewModel vm)
        {
            return;
        }

        var target = vm.MoveSearchPrevious();
        await ScrollToSearchTargetAsync(target, animate: true);
    }

    private async void OnMessagesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Reset)
        {
            await ScrollToLastMessageAsync(animate: true);
        }
    }

    private async Task ScrollToLastMessageAsync(bool animate)
    {
        if (BindingContext is not ChatViewModel vm || vm.Messages.Count == 0 || MessagesCollectionView == null)
        {
            return;
        }

        await Task.Delay(30);
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            var lastIndex = vm.Messages.Count - 1;
            MessagesCollectionView.ScrollTo(lastIndex, position: ScrollToPosition.End, animate: animate);
        });
    }

    private async Task ScrollToSearchTargetAsync(ChatViewModel.SearchNavigationTarget? target, bool animate)
    {
        if (target == null || MessagesCollectionView == null || BindingContext is not ChatViewModel vm)
        {
            return;
        }

        var index = target.Value.MessageIndex;
        if (index < 0 || index >= vm.Messages.Count)
        {
            return;
        }

        if (string.Equals(target.Value.Source, "thinking", StringComparison.Ordinal) &&
            vm.Messages[index].HasThinkingContent &&
            !vm.Messages[index].IsThinkingExpanded)
        {
            vm.Messages[index].IsThinkingExpanded = true;
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            MessagesCollectionView.ScrollTo(index, position: ScrollToPosition.Center, animate: animate);
        });
    }

    private void ToggleSearchPanelAndFocus()
    {
        if (BindingContext is not ChatViewModel vm)
        {
            return;
        }

        vm.ToggleSearchPanelCommand.Execute(null);
        if (vm.IsSearchPanelVisible)
        {
            MainThread.BeginInvokeOnMainThread(() => SearchEntry?.Focus());
        }
    }

    private async void OnOpenModelPickerClicked(object sender, EventArgs e)
    {
        if (BindingContext is not ChatViewModel vm) return;

        try
        {
            var modelService = Application.Current?.Handler?.MauiContext?.Services?.GetService<AiModelService>();
            if (modelService == null)
            {
                await DisplayAlert("Error", "Could not access model service.", "OK");
                return;
            }

            var items = await modelService.GetAllModelsGroupedAsync();
            if (items == null || items.Count == 0)
            {
                await DisplayAlert("No Models", "No models available. Check your API keys in Settings.", "OK");
                return;
            }

            var popup = new ModelPickerPopup(items);
            await this.ShowPopupAsync(popup);

            if (popup.SelectedModel != null)
            {
                vm.SelectedModel = popup.SelectedModel;
            }
        }
        catch (Exception ex)
        {
            await DisplayAlert("Error", $"Failed to open model picker: {ex.Message}", "OK");
        }
    }
}
