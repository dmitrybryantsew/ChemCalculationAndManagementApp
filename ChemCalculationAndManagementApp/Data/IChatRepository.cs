using ChemCalculationAndManagementApp.Models;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Data
{
    /// <summary>
    /// Repository interface for chat data persistence operations.
    /// Provides abstraction for database operations on conversations and messages.
    /// </summary>
    public interface IChatRepository
    {
        // Conversation Operations

        /// <summary>
        /// Gets all conversation summaries (without loading full message history).
        /// </summary>
        Task<List<ConversationSummary>> GetConversationSummariesAsync();

        /// <summary>
        /// Gets a full conversation by ID with all its messages.
        /// </summary>
        Task<Conversation?> GetConversationAsync(int conversationId);

        /// <summary>
        /// Creates a new conversation.
        /// </summary>
        Task<int> CreateConversationAsync(Conversation conversation);

        /// <summary>
        /// Updates an existing conversation's metadata.
        /// </summary>
        Task<bool> UpdateConversationAsync(Conversation conversation);

        /// <summary>
        /// Deletes a conversation and all its messages.
        /// </summary>
        Task<bool> DeleteConversationAsync(int conversationId);

        // Message Operations

        /// <summary>
        /// Gets all messages for a specific conversation.
        /// </summary>
        Task<List<ChatMessage>> GetMessagesAsync(int conversationId);

        /// <summary>
        /// Adds a message to a conversation.
        /// </summary>
        Task<int> AddMessageAsync(ChatMessage message);

        /// <summary>
        /// Updates a message (e.g., for streaming completion or thinking content).
        /// </summary>
        Task<bool> UpdateMessageAsync(ChatMessage message);

        /// <summary>
        /// Deletes a specific message.
        /// </summary>
        Task<bool> DeleteMessageAsync(int messageId);

        // Utility Operations

        /// <summary>
        /// Searches conversations by title.
        /// </summary>
        Task<List<ConversationSummary>> SearchConversationsAsync(string searchText);

        /// <summary>
        /// Gets the total number of conversations.
        /// </summary>
        Task<int> GetConversationCountAsync();
    }
}
