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
		set => _ = LoadConversationAsync(value);
	}

	public ChatPage(ChatViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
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
        System.Diagnostics.Debug.WriteLine($"[ChatPage] LoadConversationAsync called with conversationId={conversationId}");
        if (BindingContext is ChatViewModel chatViewModel)
        {
            // Special case: conversationId=-1 means "start fresh" (no DB entry until first message)
            // Conversation will be created automatically when user sends their first message
            if (conversationId == -1)
            {
                System.Diagnostics.Debug.WriteLine($"[ChatPage] Starting fresh conversation (no DB entry yet - will be created on first message)");
                // No-op: UI starts fresh, conversation created in SendMessage when first message is sent
            }
            else
            {
                await chatViewModel.LoadConversationCommand.ExecuteAsync(conversationId);
            }
        }
    }

    private async void OnShowHistoryClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(ConversationListPage));
    }
}
