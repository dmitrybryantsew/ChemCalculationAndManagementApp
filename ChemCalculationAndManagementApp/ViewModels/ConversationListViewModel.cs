using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using System.Diagnostics;

namespace ChemCalculationAndManagementApp.ViewModels
{
    public partial class ConversationListViewModel : ObservableObject
    {
        private readonly IChatRepository _chatRepository;

        [ObservableProperty] private bool isBusy;
        [ObservableProperty] private string searchText = string.Empty;
        [ObservableProperty] private ConversationSummary? selectedConversation;

        public ObservableCollection<ConversationSummary> Conversations { get; } = new();

        public ConversationListViewModel(IChatRepository chatRepository)
        {
            _chatRepository = chatRepository;
        }

        [RelayCommand]
        public async Task LoadConversationsAsync()
        {
            Debug.WriteLine("[ConversationListViewModel] LoadConversationsAsync: START");
            IsBusy = true;
            try
            {
                // Cleanup empty conversations before loading
                int deletedCount = await _chatRepository.DeleteEmptyConversationsAsync();
                Debug.WriteLine($"[ConversationListViewModel] LoadConversationsAsync: Cleaned up {deletedCount} empty conversations");

                var summaries = await _chatRepository.GetConversationSummariesAsync();
                Debug.WriteLine($"[ConversationListViewModel] LoadConversationsAsync: Retrieved {summaries.Count} summaries from repository");

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    Conversations.Clear();
                    int idx = 0;
                    foreach (var summary in summaries)
                    {
                        Conversations.Add(summary);
                        Debug.WriteLine($"[ConversationListViewModel] [{idx}] Id={summary.Id}, Title='{summary.Title}', MessageCount={summary.MessageCount}");
                        idx++;
                    }
                    Debug.WriteLine($"[ConversationListViewModel] LoadConversationsAsync: UI collection now has {Conversations.Count} items");
                });
            }
            finally
            {
                IsBusy = false;
                Debug.WriteLine("[ConversationListViewModel] LoadConversationsAsync: END");
            }
        }

        [RelayCommand]
        public async Task SearchConversationsAsync()
        {
            if (string.IsNullOrWhiteSpace(SearchText))
            {
                await LoadConversationsAsync();
                return;
            }

            IsBusy = true;
            try
            {
                var results = await _chatRepository.SearchConversationsAsync(SearchText);

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    Conversations.Clear();
                    foreach (var summary in results)
                    {
                        Conversations.Add(summary);
                    }
                });
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public async Task DeleteConversationAsync(int conversationId)
        {
            IsBusy = true;
            try
            {
                await _chatRepository.DeleteConversationAsync(conversationId);

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    var conversation = Conversations.FirstOrDefault(c => c.Id == conversationId);
                    if (conversation != null)
                    {
                        Conversations.Remove(conversation);
                    }
                });
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public async Task NewConversationAsync()
        {
            // Navigate to ChatPage without a conversationId parameter
            // ChatPage will start with a clean state (CurrentConversation = null)
            // The conversation will be created when the first message is sent
            Debug.WriteLine("[ConversationListViewModel] ===== NEW CONVERSATION =====");
            Debug.WriteLine("[ConversationListViewModel] Navigating to ChatPage with conversationId=-1 (no DB entry until first message)");
            await Shell.Current.GoToAsync($"..?conversationId=-1");
            Debug.WriteLine("[ConversationListViewModel] Navigation initiated");
            Debug.WriteLine("[ConversationListViewModel] ===== END NEW CONVERSATION =====");
        }

        partial void OnSearchTextChanged(string value)
        {
            // Debounce search to avoid excessive queries
            // In a real app, you might use a timer/debouncer here
            if (string.IsNullOrWhiteSpace(value))
            {
                Task.Run(() => LoadConversationsAsync());
            }
        }
    }
}
