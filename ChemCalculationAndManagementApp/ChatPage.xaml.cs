using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp;

public partial class ChatPage : ContentPage
{
	public ChatPage(ChatViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;

        // Subscribe to conversation selection events
        ConversationListPage.ConversationSelected += OnConversationSelected;
	}

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // Auto-load models when entering page
        if (BindingContext is ChatViewModel vm && vm.AvailableModels.Count == 0)
        {
            vm.LoadModelsCommand.Execute(null);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        // Unsubscribe from events
        ConversationListPage.ConversationSelected -= OnConversationSelected;
    }

    private async void OnConversationSelected(int conversationId)
    {
        if (BindingContext is ChatViewModel chatViewModel)
        {
            await chatViewModel.LoadConversationCommand.ExecuteAsync(conversationId);
        }
    }

    private async void OnShowHistoryClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(ConversationListPage));
    }
}
