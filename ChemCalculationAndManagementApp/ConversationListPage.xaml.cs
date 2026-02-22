using ChemCalculationAndManagementApp.ViewModels;
using System.Diagnostics;

namespace ChemCalculationAndManagementApp
{
    public partial class ConversationListPage : ContentPage
    {
        public ConversationListViewModel ViewModel => (ConversationListViewModel)BindingContext;

        public ConversationListPage(ConversationListViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = viewModel;
        }

        protected override void OnAppearing()
        {
            Debug.WriteLine("[ConversationListPage] ===== ONAPPEARING START =====");
            Debug.WriteLine($"[ConversationListPage] Thread={Thread.CurrentThread.ManagedThreadId}, IsMainThread={MainThread.IsMainThread}");
            Debug.WriteLine("[ConversationListPage] Loading conversations to refresh MessageCount display");
            base.OnAppearing();
            // Load conversations every time the page appears to refresh MessageCount
            _ = ViewModel.LoadConversationsAsync();
            Debug.WriteLine("[ConversationListPage] ===== ONAPPEARING END =====");
        }

        private async void OnBackClicked(object sender, EventArgs e)
        {
            await Shell.Current.GoToAsync("..");
        }

        private async void OnConversationSelected(object sender, SelectionChangedEventArgs e)
        {
            if (e.CurrentSelection.FirstOrDefault() is Models.ConversationSummary selectedConversation)
            {
                Debug.WriteLine($"[ConversationListPage] OnConversationSelected: Conversation {selectedConversation.Id} ('{selectedConversation.Title}') with MessageCount={selectedConversation.MessageCount}");

                // Navigate back to ChatPage with conversationId as query parameter
                // This triggers the QueryProperty attribute on ChatPage to load the conversation
                await Shell.Current.GoToAsync($"..?conversationId={selectedConversation.Id}");
            }
        }
    }
}
