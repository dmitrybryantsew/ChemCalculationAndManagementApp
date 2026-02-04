using ChemCalculationAndManagementApp.ViewModels;

namespace ChemCalculationAndManagementApp
{
    public partial class ConversationListPage : ContentPage
    {
        public ConversationListViewModel ViewModel => (ConversationListViewModel)BindingContext;

        // Static event to notify ChatPage when a conversation is selected
        public static event Action<int>? ConversationSelected;

        public ConversationListPage(ConversationListViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;

            // Load conversations when page appears
            Loaded += async (s, e) => await ViewModel.LoadConversationsAsync();
        }

        private async void OnBackClicked(object sender, EventArgs e)
        {
            await Shell.Current.GoToAsync("..");
        }

        private void OnConversationSelected(object sender, SelectionChangedEventArgs e)
        {
            if (e.CurrentSelection.FirstOrDefault() is Models.ConversationSummary selectedConversation)
            {
                // Notify subscribers (ChatPage) about the selected conversation
                ConversationSelected?.Invoke(selectedConversation.Id);

                // Navigate back to ChatPage
                Shell.Current.GoToAsync("..");
            }
        }
    }
}
