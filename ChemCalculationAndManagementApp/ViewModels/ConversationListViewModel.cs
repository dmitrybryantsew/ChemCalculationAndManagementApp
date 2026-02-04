using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;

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
            IsBusy = true;
            try
            {
                var summaries = await _chatRepository.GetConversationSummariesAsync();

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    Conversations.Clear();
                    foreach (var summary in summaries)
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
            // Create a new conversation
            var conversation = new Conversation
            {
                Title = "New Chat",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            // CreateConversationAsync returns the ID of the created conversation
            int conversationId = await _chatRepository.CreateConversationAsync(conversation);

            MainThread.BeginInvokeOnMainThread(() =>
            {
                var summary = new ConversationSummary
                {
                    Id = conversationId,
                    Title = conversation.Title,
                    ModelUsed = conversation.ModelUsed,
                    CreatedAt = conversation.CreatedAt,
                    UpdatedAt = conversation.UpdatedAt,
                    MessageCount = 0
                };
                Conversations.Insert(0, summary);
                SelectedConversation = summary;
            });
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
