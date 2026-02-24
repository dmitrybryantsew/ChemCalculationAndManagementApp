using ChemCalculationAndManagementApp.ViewModels;
using ChemCalculationAndManagementApp.Converters;

namespace ChemCalculationAndManagementApp;

[QueryProperty(nameof(ConversationId), "conversationId")]
public partial class ChatPage : ContentPage
{
	private int _conversationId;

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
}
