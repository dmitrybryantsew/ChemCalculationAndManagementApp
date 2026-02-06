using ChemCalculationAndManagementApp.ViewModels;
using ChemCalculationAndManagementApp.Converters;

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

        // Refresh image preview after cache clearing in OnDisappearing
        if (BindingContext is ChatViewModel chatViewModel)
        {
            chatViewModel.RefreshImageCommand.Execute(null);
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        // Unsubscribe from events
        ConversationListPage.ConversationSelected -= OnConversationSelected;

        // NOTE: Don't clear cache here anymore - it was causing the selected image preview to disappear
        // The image preview will be refreshed in OnAppearing via RefreshImageCommand
        // StringToImageSourceConverter.ClearCache();
        System.Diagnostics.Debug.WriteLine("[ChatPage] OnDisappearing: Cache clearing disabled to preserve image preview");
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
