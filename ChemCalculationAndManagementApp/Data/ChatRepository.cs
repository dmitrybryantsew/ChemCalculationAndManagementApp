using ChemCalculationAndManagementApp.Models;
using SQLite;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Data
{
    /// <summary>
    /// SQLite-based implementation of the chat repository.
    /// Handles all database operations for conversations and messages.
    /// </summary>
    public class ChatRepository : IChatRepository
    {
        private readonly DatabaseService _databaseService;

        public ChatRepository(DatabaseService databaseService)
        {
            _databaseService = databaseService;
        }

        private SQLiteAsyncConnection Database => _databaseService.Database;

        // Conversation Operations

        public async Task<List<ConversationSummary>> GetConversationSummariesAsync()
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] GetConversationSummariesAsync: START");
                var conversations = await Database.Table<Conversation>()
                    .OrderByDescending(c => c.UpdatedAt)
                    .ToListAsync();

                Debug.WriteLine($"[ChatRepository] GetConversationSummariesAsync: Found {conversations.Count} conversations");

                var summaries = new List<ConversationSummary>();
                foreach (var c in conversations)
                {
                    // Verify the actual message count vs cached count
                    var actualCount = await Database.Table<ChatMessage>()
                        .Where(m => m.ConversationId == c.Id)
                        .CountAsync();

                    Debug.WriteLine($"[ChatRepository] GetConversationSummariesAsync: Id={c.Id}, Title='{c.Title}', CachedCount={c.MessageCount}, ActualCount={actualCount}");

                    summaries.Add(new ConversationSummary
                    {
                        Id = c.Id,
                        Title = c.Title,
                        ModelUsed = c.ModelUsed,
                        Provider = c.Provider,
                        CreatedAt = c.CreatedAt,
                        UpdatedAt = c.UpdatedAt,
                        MessageCount = actualCount  // Use actual count instead of cached
                    });
                }

                return summaries;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error getting conversation summaries: {ex.Message}");
                return new List<ConversationSummary>();
            }
        }

        public async Task<Conversation?> GetConversationAsync(int conversationId)
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] GetConversationAsync: Fetching conversation {conversationId}");
                var conversation = await Database.Table<Conversation>()
                    .Where(c => c.Id == conversationId)
                    .FirstOrDefaultAsync();

                if (conversation != null)
                {
                    Debug.WriteLine($"[ChatRepository] GetConversationAsync: Found conversation '{conversation.Title}' with MessageCount={conversation.MessageCount}");
                    conversation.Messages = await GetMessagesAsync(conversationId);
                    Debug.WriteLine($"[ChatRepository] GetConversationAsync: Loaded {conversation.Messages.Count} messages into conversation.Messages");
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] GetConversationAsync: Conversation {conversationId} not found!");
                }

                return conversation;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error getting conversation {conversationId}: {ex.Message}");
                return null;
            }
        }

        public async Task<int> CreateConversationAsync(Conversation conversation)
        {
            try
            {
                var result = await Database.InsertAsync(conversation);
                Debug.WriteLine($"[ChatRepository] Created conversation {result}: {conversation.Title}");
                return result;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error creating conversation: {ex.Message}");
                return -1;
            }
        }

        public async Task<bool> UpdateConversationAsync(Conversation conversation)
        {
            try
            {
                conversation.UpdatedAt = DateTime.UtcNow;
                var result = await Database.UpdateAsync(conversation);
                Debug.WriteLine($"[ChatRepository] Updated conversation {conversation.Id}");
                return result > 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error updating conversation {conversation.Id}: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> DeleteConversationAsync(int conversationId)
        {
            try
            {
                // First, delete all messages in the conversation
                await Database.ExecuteAsync($"DELETE FROM ChatMessage WHERE ConversationId = {conversationId}");

                // Then delete the conversation
                var result = await Database.DeleteAsync<Conversation>(conversationId);
                Debug.WriteLine($"[ChatRepository] Deleted conversation {conversationId}");
                return result > 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error deleting conversation {conversationId}: {ex.Message}");
                return false;
            }
        }

        // Message Operations

        public async Task<List<ChatMessage>> GetMessagesAsync(int conversationId)
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] GetMessagesAsync: Fetching messages for conversation {conversationId}");
                var messages = await Database.Table<ChatMessage>()
                    .Where(m => m.ConversationId == conversationId)
                    .OrderBy(m => m.Timestamp)
                    .ToListAsync();

                Debug.WriteLine($"[ChatRepository] GetMessagesAsync: Found {messages.Count} messages for conversation {conversationId}");

                foreach (var msg in messages)
                {
                    Debug.WriteLine($"[ChatRepository] GetMessagesAsync: Message Id={msg.Id}, Role={msg.Role}, ContentLength={msg.Content?.Length ?? 0}, HasImage={msg.ImageDataUrl != null}");
                }

                return messages;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error getting messages for conversation {conversationId}: {ex.Message}");
                return new List<ChatMessage>();
            }
        }

        public async Task<int> AddMessageAsync(ChatMessage message)
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] ===== AddMessageAsync START =====");
                Debug.WriteLine($"[ChatRepository] Saving message - Role={message.Role}, ContentLength={message.Content?.Length ?? 0}, HasImage={message.ImageDataUrl != null}, ConversationId={message.ConversationId}");
                var result = await Database.InsertAsync(message);
                Debug.WriteLine($"[ChatRepository] Message saved with ID={result}");

                // Verify the message was actually saved
                var verifyMsg = await Database.Table<ChatMessage>()
                    .Where(m => m.Id == result)
                    .FirstOrDefaultAsync();
                Debug.WriteLine($"[ChatRepository] Verification: Message {result} {(verifyMsg != null ? "EXISTS" : "NOT FOUND")} in DB");

                // Update the conversation's message count and updated timestamp
                var conversation = await Database.Table<Conversation>()
                    .Where(c => c.Id == message.ConversationId)
                    .FirstOrDefaultAsync();

                if (conversation != null)
                {
                    conversation.MessageCount++;
                    conversation.UpdatedAt = DateTime.UtcNow;
                    await Database.UpdateAsync(conversation);
                    Debug.WriteLine($"[ChatRepository] Updated conversation {conversation.Id} - MessageCount={conversation.MessageCount}");

                    // Verify the count
                    var actualCount = await Database.Table<ChatMessage>()
                        .Where(m => m.ConversationId == message.ConversationId)
                        .CountAsync();
                    Debug.WriteLine($"[ChatRepository] Verification: Actual message count in DB for conversation {conversation.Id} = {actualCount}");
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] WARNING - Conversation {message.ConversationId} not found!");
                }

                Debug.WriteLine($"[ChatRepository] ===== AddMessageAsync END =====");
                return result;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] ===== AddMessageAsync ERROR =====");
                Debug.WriteLine($"[ChatRepository] {ex.GetType().Name}: {ex.Message}");
                Debug.WriteLine($"[ChatRepository] StackTrace: {ex.StackTrace}");
                return -1;
            }
        }

        public async Task<bool> UpdateMessageAsync(ChatMessage message)
        {
            try
            {
                var result = await Database.UpdateAsync(message);
                Debug.WriteLine($"[ChatRepository] Updated message {message.Id}");
                return result > 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error updating message {message.Id}: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> DeleteMessageAsync(int messageId)
        {
            try
            {
                var message = await Database.Table<ChatMessage>()
                    .Where(m => m.Id == messageId)
                    .FirstOrDefaultAsync();

                if (message != null)
                {
                    var result = await Database.DeleteAsync(message);

                    // Update the conversation's message count
                    var conversation = await Database.Table<Conversation>()
                        .Where(c => c.Id == message.ConversationId)
                        .FirstOrDefaultAsync();

                    if (conversation != null && conversation.MessageCount > 0)
                    {
                        conversation.MessageCount--;
                        await Database.UpdateAsync(conversation);
                    }

                    Debug.WriteLine($"[ChatRepository] Deleted message {messageId}");
                    return result > 0;
                }

                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error deleting message {messageId}: {ex.Message}");
                return false;
            }
        }

        // Utility Operations

        public async Task<List<ConversationSummary>> SearchConversationsAsync(string searchText)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(searchText))
                    return await GetConversationSummariesAsync();

                var conversations = await Database.Table<Conversation>()
                    .Where(c => c.Title.Contains(searchText))
                    .OrderByDescending(c => c.UpdatedAt)
                    .ToListAsync();

                return conversations.Select(c => new ConversationSummary
                {
                    Id = c.Id,
                    Title = c.Title,
                    ModelUsed = c.ModelUsed,
                    Provider = c.Provider,
                    CreatedAt = c.CreatedAt,
                    UpdatedAt = c.UpdatedAt,
                    MessageCount = c.MessageCount
                }).ToList();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error searching conversations: {ex.Message}");
                return new List<ConversationSummary>();
            }
        }

        public async Task<int> GetConversationCountAsync()
        {
            try
            {
                return await Database.Table<Conversation>().CountAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error getting conversation count: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// Gets the actual message count directly from the database for a conversation.
        /// Use this to verify that messages were saved correctly.
        /// </summary>
        public async Task<int> GetMessageCountAsync(int conversationId)
        {
            try
            {
                var count = await Database.Table<ChatMessage>()
                    .Where(m => m.ConversationId == conversationId)
                    .CountAsync();

                Debug.WriteLine($"[ChatRepository] GetMessageCount: Conversation {conversationId} has {count} messages in DB");
                return count;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error getting message count for conversation {conversationId}: {ex.Message}");
                return -1;
            }
        }
    }
}
