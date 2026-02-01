using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp;

public partial class ChatPage : ContentPage
{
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
    }
}
