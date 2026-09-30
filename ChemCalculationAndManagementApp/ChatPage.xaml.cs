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

        // The page owns the confirmation dialog for on-device writes, matching how the rest of
        // this app does user prompts. The ViewModel refuses the action if this is not wired up, so
        // a missing handler fails safe rather than writing without consent.
        viewModel.ConfirmationRequested = ConfirmAgentActionAsync;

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

    /// <summary>
    /// Asks the user to approve an on-device write before it is applied.
    ///
    /// Shows both the resolved effect and the raw call. The resolved line is the one that matters —
    /// "Set 'Dune' from page 10 to page 120 of 412" is what will change, whereas the invocation is
    /// only what the model asked for, using whatever name it happened to produce. Keeping both lets
    /// the user spot a divergence between the two, which is exactly the failure a small quantized
    /// model misreading a title would produce.
    /// </summary>
    private async Task<bool> ConfirmAgentActionAsync(Services.Llm.Agent.AgentRun run)
    {
        var action = run.ProposedAction;
        if (action is null)
        {
            return false;
        }

        var body = string.IsNullOrWhiteSpace(run.ProposedDescription)
            ? action.Describe()
            : $"{run.ProposedDescription}\n\n(model proposed: {action.Describe()})";

        return await DisplayAlert(
            "Confirm action",
            $"The on-device model wants to:\n\n{body}\n\nApply it?",
            "Apply",
            "Cancel");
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

        // Leaving the page stops the voice. Without this, an answer being read aloud follows the user
        // into the next screen with no visible control that would stop it — which, with auto-speak on,
        // is the state the app spends most of its time in after a reply.
        if (BindingContext is ChatViewModel viewModel)
        {
            _ = viewModel.StopSpeakingAsync();
        }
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

    private int _lastScrolledSearchMessageIndex = -1;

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

        bool thinkingExpanded = false;
        if (string.Equals(target.Value.Source, "thinking", StringComparison.Ordinal) &&
            vm.Messages[index].HasThinkingContent &&
            !vm.Messages[index].IsThinkingExpanded)
        {
            vm.Messages[index].IsThinkingExpanded = true;
            thinkingExpanded = true;
        }

        bool sameMessage = index == _lastScrolledSearchMessageIndex;

        if (thinkingExpanded)
        {
            await Task.Delay(80);
        }

        if (!sameMessage || thinkingExpanded)
        {
            _lastScrolledSearchMessageIndex = index;

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                MessagesCollectionView.ScrollTo(index, position: ScrollToPosition.MakeVisible, animate: animate);
            });
        }

        await ScrollToCharPositionAsync(target.Value, animate);
    }

    private async Task ScrollToCharPositionAsync(ChatViewModel.SearchNavigationTarget target, bool animate)
    {
        try
        {
#if WINDOWS
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                // Small delay to ensure layout is complete after ScrollTo
                await Task.Delay(50);
                if (BindingContext is not ChatViewModel vm) return;

                var platformView = MessagesCollectionView?.Handler?.PlatformView as Microsoft.UI.Xaml.Controls.ItemsRepeater;
                if (platformView == null) return;

                // Try to find the Label with FormattedText in the realized item
                var element = platformView.TryGetElement(target.MessageIndex);
                if (element == null) return;

                string? textToMatch = target.Source == "thinking"
                    ? vm.Messages[target.MessageIndex].ThinkingContent
                    : vm.Messages[target.MessageIndex].Content;
                if (string.IsNullOrEmpty(textToMatch)) return;

                // Find the TextBlock for the source text, then bring the active highlight into view.
                var textBlocks = FindVisualChildren<Microsoft.UI.Xaml.Controls.TextBlock>(element);
                foreach (var tb in textBlocks)
                {
                    if (tb.Inlines == null ||
                        tb.Inlines.Count == 0 ||
                        !string.Equals(GetInlineText(tb.Inlines), textToMatch, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var scrollViewer =
                        FindVisualParent<Microsoft.UI.Xaml.Controls.ScrollViewer>(platformView) ??
                        FindVisualChild<Microsoft.UI.Xaml.Controls.ScrollViewer>(platformView);
                    if (scrollViewer != null && tb.ActualHeight > 0)
                    {
                        var point = tb.TransformToVisual(scrollViewer).TransformPoint(new Windows.Foundation.Point(0, 0));
                        var ratio = Math.Clamp((double)target.CharIndex / Math.Max(1, textToMatch.Length), 0, 1);
                        var targetY = point.Y + (tb.ActualHeight * ratio);
                        var offset = scrollViewer.VerticalOffset + targetY - (scrollViewer.ViewportHeight * 0.4);
                        offset = Math.Clamp(offset, 0, scrollViewer.ScrollableHeight);
                        scrollViewer.ChangeView(null, offset, null, disableAnimation: !animate);
                    }
                    else
                    {
                        tb.StartBringIntoView(new Microsoft.UI.Xaml.BringIntoViewOptions
                        {
                            VerticalAlignmentRatio = 0.5,
                            AnimationDesired = animate
                        });
                    }
                    return;
                }
            });
#elif ANDROID
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                await Task.Delay(50);
                if (BindingContext is not ChatViewModel vm) return;

                var recyclerView = MessagesCollectionView?.Handler?.PlatformView as AndroidX.RecyclerView.Widget.RecyclerView;
                if (recyclerView == null) return;

                var holder = recyclerView.FindViewHolderForAdapterPosition(target.MessageIndex);
                if (holder?.ItemView == null) return;

                string? textToMatch = target.Source == "thinking"
                    ? vm.Messages[target.MessageIndex].ThinkingContent
                    : vm.Messages[target.MessageIndex].Content;
                if (string.IsNullOrEmpty(textToMatch)) return;

                // Find the TextView for the source text and scroll to the active match line.
                var textViews = FindAndroidTextViews(holder.ItemView);
                foreach (var tv in textViews)
                {
                    if (!string.Equals(tv.Text, textToMatch, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    // MAUI Label uses SpannableString internally; cast via Java type check
                    if (tv.TextFormatted is Android.Text.ISpanned spanned)
                    {
                        var spanStart = Math.Clamp(target.CharIndex, 0, Math.Max(0, textToMatch.Length - 1));
                        var bgSpans = spanned.GetSpans(spanStart, spanStart + 1, Java.Lang.Class.ForName("android.text.style.BackgroundColorSpan"));
                        if (bgSpans != null && bgSpans.Length > 0)
                        {
                            // Calculate approximate line offset and smooth scroll
                            var layout = tv.Layout;
                            if (layout != null)
                            {
                                int textLength = tv.Text?.Length ?? 0;
                                int line = layout.GetLineForOffset(Math.Clamp(target.CharIndex, 0, Math.Max(0, textLength - 1)));
                                int lineTop = layout.GetLineTop(line);
                                int targetY = GetRelativeTop(tv, recyclerView) + lineTop;
                                int offset = targetY - (int)(recyclerView.Height * 0.4);
                                recyclerView.SmoothScrollBy(0, offset);
                            }
                            return;
                        }
                    }
                }
            });
#endif
        }
        catch
        {
            // Non-critical: if intra-message scroll fails, message-level scroll already succeeded
        }
    }

#if WINDOWS
    private static IEnumerable<T> FindVisualChildren<T>(Microsoft.UI.Xaml.DependencyObject parent) where T : Microsoft.UI.Xaml.DependencyObject
    {
        if (parent == null) yield break;
        int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T typed) yield return typed;
            foreach (var descendant in FindVisualChildren<T>(child))
                yield return descendant;
        }
    }

    private static T? FindVisualParent<T>(Microsoft.UI.Xaml.DependencyObject child) where T : Microsoft.UI.Xaml.DependencyObject
    {
        var current = child;
        while (current != null)
        {
            current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current);
            if (current is T typed)
            {
                return typed;
            }
        }

        return null;
    }

    private static T? FindVisualChild<T>(Microsoft.UI.Xaml.DependencyObject parent) where T : Microsoft.UI.Xaml.DependencyObject
    {
        int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                return typed;
            }

            var descendant = FindVisualChild<T>(child);
            if (descendant != null)
            {
                return descendant;
            }
        }

        return null;
    }

    private static string GetInlineText(Microsoft.UI.Xaml.Documents.InlineCollection inlines)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var inline in inlines)
        {
            if (inline is Microsoft.UI.Xaml.Documents.Run run)
            {
                builder.Append(run.Text);
            }
        }

        return builder.ToString();
    }
#endif

#if ANDROID
    private static int GetRelativeTop(Android.Views.View child, Android.Views.View ancestor)
    {
        int top = 0;
        var current = child;
        while (current != ancestor && current.Parent is Android.Views.View parent)
        {
            top += current.Top;
            current = parent;
        }

        return top;
    }

    private static System.Collections.Generic.List<Android.Widget.TextView> FindAndroidTextViews(Android.Views.View view)
    {
        var result = new System.Collections.Generic.List<Android.Widget.TextView>();
        if (view is Android.Widget.TextView tv) result.Add(tv);
        if (view is Android.Views.ViewGroup vg)
        {
            for (int i = 0; i < vg.ChildCount; i++)
            {
                result.AddRange(FindAndroidTextViews(vg.GetChildAt(i)!));
            }
        }
        return result;
    }
#endif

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
