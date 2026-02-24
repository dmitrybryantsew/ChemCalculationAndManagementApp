using ChemCalculationAndManagementApp.Models;
using SQLite;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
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
            Debug.WriteLine($"[ChatRepository] ===== CONSTRUCTOR =====");
            Debug.WriteLine($"[ChatRepository] ChatRepository instantiated");
            Debug.WriteLine($"[ChatRepository] DatabaseService reference: {(_databaseService != null ? "SET" : "NULL - CRITICAL!")}");
            Debug.WriteLine($"[ChatRepository] ===== CONSTRUCTOR END =====");
        }

        private SQLiteAsyncConnection Database
        {
            get
            {
                Debug.WriteLine($"[ChatRepository] ===== DATABASE PROPERTY ACCESS =====");
                Debug.WriteLine($"[ChatRepository] Accessing Database property, _databaseService is {(_databaseService != null ? "NOT NULL" : "NULL - CRITICAL!")}");
                var db = _databaseService.Database;
                Debug.WriteLine($"[ChatRepository] Database connection returned: {(db != null ? "NOT NULL" : "NULL - CRITICAL!")}");

                if (db == null)
                {
                    Debug.WriteLine($"[ChatRepository] *** CRITICAL: Database connection is NULL! All database operations will FAIL! ***");
                    Debug.WriteLine($"[ChatRepository] *** DatabaseService state check: ***");
                    Debug.WriteLine($"[ChatRepository] DatabaseService.DatabasePath: {_databaseService?.DatabasePath ?? "NULL"}");
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] Database connection healthy - ready for operations");
                }

                return db;
            }
        }

        // Conversation Operations

        public async Task<List<ConversationSummary>> GetConversationSummariesAsync()
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] ===== GetConversationSummariesAsync START =====");
                Debug.WriteLine($"[ChatRepository] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");

                // Pre-check: Count total conversations and messages
                var totalConvCount = await Database.Table<Conversation>().CountAsync();
                var totalMsgCount = await Database.Table<ChatMessage>().CountAsync();
                Debug.WriteLine($"[ChatRepository] PRE-CHECK: Total conversations in DB: {totalConvCount}");
                Debug.WriteLine($"[ChatRepository] PRE-CHECK: Total messages in DB: {totalMsgCount}");

                var conversations = await Database.Table<Conversation>()
                    .OrderByDescending(c => c.UpdatedAt)
                    .ToListAsync();

                Debug.WriteLine($"[ChatRepository] GetConversationSummariesAsync: Found {conversations.Count} conversations");

                if (conversations.Count == 0)
                {
                    Debug.WriteLine($"[ChatRepository] *** WARNING: NO CONVERSATIONS FOUND IN DATABASE! ***");
                    Debug.WriteLine($"[ChatRepository] This means conversations are either:");
                    Debug.WriteLine($"[ChatRepository]   1. Never created/inserted");
                    Debug.WriteLine($"[ChatRepository]   2. Created but later deleted");
                    Debug.WriteLine($"[ChatRepository]   3. Database file is empty or corrupted");
                }

                var summaries = new List<ConversationSummary>();
                foreach (var c in conversations)
                {
                    // Derive message count from actual messages (no longer cached)
                    var actualCount = await Database.Table<ChatMessage>()
                        .Where(m => m.ConversationId == c.Id)
                        .CountAsync();

                    Debug.WriteLine($"[ChatRepository] GetConversationSummariesAsync: Id={c.Id}, Title='{c.Title}', MessageCount={actualCount}, CreatedAt={c.CreatedAt:HH:mm:ss.fff}");

                    if (actualCount == 0)
                    {
                        Debug.WriteLine($"[ChatRepository] *** WARNING: Conversation {c.Id} has 0 messages! ***");
                    }

                    summaries.Add(new ConversationSummary
                    {
                        Id = c.Id,
                        Title = c.Title,
                        ModelUsed = c.ModelUsed,
                        Provider = c.Provider,
                        CreatedAt = c.CreatedAt,
                        UpdatedAt = c.UpdatedAt,
                        MessageCount = actualCount
                    });
                }

                Debug.WriteLine($"[ChatRepository] GetConversationSummariesAsync: Returning {summaries.Count} summaries");
                Debug.WriteLine($"[ChatRepository] ===== GetConversationSummariesAsync END =====");
                return summaries;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] ===== GetConversationSummariesAsync ERROR =====");
                Debug.WriteLine($"[ChatRepository] {ex.GetType().Name}: {ex.Message}");
                Debug.WriteLine($"[ChatRepository] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    Debug.WriteLine($"[ChatRepository] InnerException: {ex.InnerException.Message}");
                }
                return new List<ConversationSummary>();
            }
        }

        public async Task<Conversation?> GetConversationAsync(int conversationId)
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] ===== GetConversationAsync START =====");
                Debug.WriteLine($"[ChatRepository] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
                Debug.WriteLine($"[ChatRepository] Fetching conversation {conversationId}");

                // Check total conversations first
                var totalConvs = await Database.Table<Conversation>().CountAsync();
                Debug.WriteLine($"[ChatRepository] Total conversations in DB: {totalConvs}");

                var conversation = await Database.Table<Conversation>()
                    .Where(c => c.Id == conversationId)
                    .FirstOrDefaultAsync();

                if (conversation != null)
                {
                    Debug.WriteLine($"[ChatRepository] GetConversationAsync: Found conversation '{conversation.Title}'");
                    Debug.WriteLine($"[ChatRepository] Conversation details - Id={conversation.Id}, Model={conversation.ModelUsed}, Provider={conversation.Provider}");
                    Debug.WriteLine($"[ChatRepository] Now calling GetMessagesAsync for conversation {conversationId}...");

                    conversation.Messages = await GetMessagesAsync(conversationId);

                    Debug.WriteLine($"[ChatRepository] GetConversationAsync: Loaded {conversation.Messages.Count} messages into conversation.Messages");

                    if (conversation.Messages.Count == 0)
                    {
                        Debug.WriteLine($"[ChatRepository] *** CRITICAL: Conversation {conversationId} exists but has NO MESSAGES! ***");
                        Debug.WriteLine($"[ChatRepository] This suggests messages were either:");
                        Debug.WriteLine($"[ChatRepository]   1. Never saved with this ConversationId");
                        Debug.WriteLine($"[ChatRepository]   2. Saved but later deleted");
                        Debug.WriteLine($"[ChatRepository]   3. Saved with incorrect ConversationId");
                    }
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] GetConversationAsync: Conversation {conversationId} not found!");
                    Debug.WriteLine($"[ChatRepository] This is the root cause - conversation doesn't exist in DB");

                    // Dump all conversations to help debug
                    var allConvs = await Database.Table<Conversation>().ToListAsync();
                    Debug.WriteLine($"[ChatRepository] All conversations in DB (for reference):");
                    foreach (var c in allConvs)
                    {
                        Debug.WriteLine($"[ChatRepository]   ConvId={c.Id}, Title='{c.Title}'");
                    }
                }

                Debug.WriteLine($"[ChatRepository] ===== GetConversationAsync END =====");
                return conversation;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] ===== GetConversationAsync ERROR =====");
                Debug.WriteLine($"[ChatRepository] Error getting conversation {conversationId}: {ex.Message}");
                Debug.WriteLine($"[ChatRepository] Exception type: {ex.GetType().Name}");
                Debug.WriteLine($"[ChatRepository] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    Debug.WriteLine($"[ChatRepository] InnerException: {ex.InnerException.Message}");
                }
                return null;
            }
        }

        public async Task<int> CreateConversationAsync(Conversation conversation)
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] ===== CREATE CONVERSATION START =====");
                Debug.WriteLine($"[ChatRepository] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
                Debug.WriteLine($"[ChatRepository] Input conversation - Title='{conversation.Title}', Model={conversation.ModelUsed}, Provider={conversation.Provider}");
                Debug.WriteLine($"[ChatRepository] CreatedAt={conversation.CreatedAt:HH:mm:ss.fff}, UpdatedAt={conversation.UpdatedAt:HH:mm:ss.fff}");
                Debug.WriteLine($"[ChatRepository] conversation.Id BEFORE InsertAsync: {conversation.Id}");
                Debug.WriteLine($"[ChatRepository] conversation object hash code: {conversation.GetHashCode()}");
                Debug.WriteLine($"[ChatRepository] ===== END CREATE CONVERSATION PRE-INSERT =====");

                var rowsAffected = await Database.InsertAsync(conversation);
                var conversationId = conversation.Id;

                Debug.WriteLine($"[ChatRepository] ===== POST-INSERT ANALYSIS =====");
                Debug.WriteLine($"[ChatRepository] InsertAsync rows affected: {rowsAffected}");
                Debug.WriteLine($"[ChatRepository] conversation.Id AFTER InsertAsync: {conversation.Id}");
                Debug.WriteLine($"[ChatRepository] conversation.Id was updated by InsertAsync: {conversationId > 0}");

                Debug.WriteLine($"[ChatRepository] Inserted conversation ID: {conversationId}");
                Debug.WriteLine($"[ChatRepository] conversation.Id AFTER InsertAsync: {conversation.Id}");
                Debug.WriteLine($"[ChatRepository] Result validation: {(conversationId > 0 ? "SUCCESS - Valid ID" : "FAILED - ID <= 0")}");

                // Verify the conversation was actually inserted
                if (conversationId > 0)
                {
                    Debug.WriteLine($"[ChatRepository] InsertAsync returned success, verifying conversation {conversationId} exists in database...");
                    var verifyConv = await Database.Table<Conversation>()
                        .Where(c => c.Id == conversationId)
                        .FirstOrDefaultAsync();

                    if (verifyConv != null)
                    {
                        Debug.WriteLine($"[ChatRepository] VERIFIED: Conversation {conversationId} exists in DB with title '{verifyConv.Title}', Id={verifyConv.Id}");
                    }
                    else
                    {
                        Debug.WriteLine($"[ChatRepository] *** CRITICAL: InsertAsync returned ID {conversationId} but conversation NOT FOUND in DB! ***");
                        Debug.WriteLine($"[ChatRepository] *** This indicates a serious database integrity issue! ***");
                    }
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] *** CRITICAL: InsertAsync did not produce a valid conversation ID, conversation was NOT saved! ***");
                }

                Debug.WriteLine($"[ChatRepository] ===== CREATE CONVERSATION END =====");

                // Debug: Count ALL conversations in database after creation
                var totalConvCount = await Database.Table<Conversation>().CountAsync();
                Debug.WriteLine($"[ChatRepository] DEBUG: Total conversations in database after creation: {totalConvCount}");

                // Debug: List all conversations to show their IDs
                var allConvs = await Database.Table<Conversation>().ToListAsync();
                Debug.WriteLine($"[ChatRepository] DEBUG: All conversation IDs in DB: {string.Join(", ", allConvs.Select(c => c.Id))}");
                Debug.WriteLine($"[ChatRepository] DEBUG: Returning conversation ID: {conversationId}");
                Debug.WriteLine($"[ChatRepository] ===== CREATE CONVERSATION COMPLETE =====");

                return conversationId;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] ===== CREATE CONVERSATION ERROR =====");
                Debug.WriteLine($"[ChatRepository] {ex.GetType().Name}: {ex.Message}");
                Debug.WriteLine($"[ChatRepository] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    Debug.WriteLine($"[ChatRepository] InnerException: {ex.InnerException.Message}");
                }
                return -1;
            }
        }

        public async Task<bool> UpdateConversationAsync(Conversation conversation)
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] ===== UPDATE CONVERSATION START =====");
                Debug.WriteLine($"[ChatRepository] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
                Debug.WriteLine($"[ChatRepository] Updating conversation ID={conversation.Id}, Title='{conversation.Title}'");
                Debug.WriteLine($"[ChatRepository] Current UpdatedAt: {conversation.UpdatedAt:HH:mm:ss.fff}");

                // Pre-flight check: verify conversation exists
                var preCheckConv = await Database.Table<Conversation>()
                    .Where(c => c.Id == conversation.Id)
                    .FirstOrDefaultAsync();
                Debug.WriteLine($"[ChatRepository] PRE-FLIGHT: Conversation {conversation.Id} exists: {(preCheckConv != null ? "YES" : "NO - UPDATE WILL FAIL!")}");

                conversation.UpdatedAt = DateTime.UtcNow;
                Debug.WriteLine($"[ChatRepository] Setting UpdatedAt to: {conversation.UpdatedAt:HH:mm:ss.fff}");

                var result = await Database.UpdateAsync(conversation);

                Debug.WriteLine($"[ChatRepository] UpdateAsync result: {result} rows affected");
                Debug.WriteLine($"[ChatRepository] Update result: {(result > 0 ? "SUCCESS" : "FAILED - No rows updated")}");

                // Verify the update
                if (result > 0)
                {
                    var verifyConv = await Database.Table<Conversation>()
                        .Where(c => c.Id == conversation.Id)
                        .FirstOrDefaultAsync();

                    if (verifyConv != null)
                    {
                        Debug.WriteLine($"[ChatRepository] VERIFIED: Conversation {conversation.Id} exists in DB after update");
                        Debug.WriteLine($"[ChatRepository] VERIFIED: UpdatedAt in DB: {verifyConv.UpdatedAt:HH:mm:ss.fff}");
                        Debug.WriteLine($"[ChatRepository] VERIFIED: UpdatedAt matches: {(verifyConv.UpdatedAt == conversation.UpdatedAt ? "YES" : "NO - TIMESTAMP MISMATCH!")}");
                    }
                    else
                    {
                        Debug.WriteLine($"[ChatRepository] *** WARNING: Conversation {conversation.Id} NOT FOUND in DB after update! ***");
                    }
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] *** WARNING: Update returned 0 rows affected! ***");
                }

                Debug.WriteLine($"[ChatRepository] ===== UPDATE CONVERSATION END =====");
                return result > 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] ===== UPDATE CONVERSATION ERROR =====");
                Debug.WriteLine($"[ChatRepository] {ex.GetType().Name}: {ex.Message}");
                Debug.WriteLine($"[ChatRepository] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    Debug.WriteLine($"[ChatRepository] InnerException: {ex.InnerException.Message}");
                }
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
                Debug.WriteLine($"[ChatRepository] *********************************************************************************");
                Debug.WriteLine($"[ChatRepository] ===== GetMessagesAsync START =====");
                Debug.WriteLine($"[ChatRepository] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
                Debug.WriteLine($"[ChatRepository] Fetching messages for conversation {conversationId}");
                Debug.WriteLine($"[ChatRepository] SQL equivalent: SELECT * FROM ChatMessage WHERE ConversationId = {conversationId} ORDER BY Timestamp");

                // Pre-check: verify conversation exists
                var convExists = await Database.Table<Conversation>()
                    .Where(c => c.Id == conversationId)
                    .CountAsync();
                Debug.WriteLine($"[ChatRepository] PRE-CHECK: Conversation {conversationId} exists in DB: {(convExists > 0 ? "YES" : "NO - CRITICAL!")}");

                // Check ALL messages in DB (not filtered)
                var allMsgsCount = await Database.Table<ChatMessage>().CountAsync();
                Debug.WriteLine($"[ChatRepository] PRE-CHECK: Total messages in entire database: {allMsgsCount}");

                // Check messages with this conversation ID specifically
                var countForConv = await Database.Table<ChatMessage>()
                    .Where(m => m.ConversationId == conversationId)
                    .CountAsync();
                Debug.WriteLine($"[ChatRepository] PRE-CHECK: Messages with ConversationId={conversationId}: {countForConv}");

                if (countForConv == 0 && allMsgsCount > 0)
                {
                    Debug.WriteLine($"[ChatRepository] *** WARNING: Requested conversation {conversationId} has 0 messages but {allMsgsCount} messages exist in DB! ***");
                    Debug.WriteLine($"[ChatRepository] *** This indicates messages were saved with DIFFERENT ConversationId! ***");

                    // Dump all messages to see what conversation IDs they have
                    var allMessages = await Database.Table<ChatMessage>().ToListAsync();
                    Debug.WriteLine($"[ChatRepository] ALL messages in DB (dump for debugging):");
                    var convGroups = allMessages.GroupBy(m => m.ConversationId);
                    foreach (var group in convGroups)
                    {
                        Debug.WriteLine($"[ChatRepository]   ConversationId={group.Key}: {group.Count()} messages");
                        foreach (var m in group.Take(3))
                        {
                            Debug.WriteLine($"[ChatRepository]     MsgId={m.Id}, Role={m.Role}, Content={(m.Content?.Length > 30 ? m.Content.Substring(0, 30) + "..." : m.Content ?? "null")}");
                        }
                        if (group.Count() > 3)
                        {
                            Debug.WriteLine($"[ChatRepository]     ... and {group.Count() - 3} more");
                        }
                    }
                }

                var messages = await Database.Table<ChatMessage>()
                    .Where(m => m.ConversationId == conversationId)
                    .OrderBy(m => m.Timestamp)
                    .ToListAsync();

                Debug.WriteLine($"[ChatRepository] GetMessagesAsync: Found {messages.Count} messages for conversation {conversationId}");

                foreach (var msg in messages)
                {
                    Debug.WriteLine($"[ChatRepository]   MsgId={msg.Id}, Role={msg.Role}, ContentLength={msg.Content?.Length ?? 0}, HasImage={msg.ImageDataUrl != null}");
                }

                Debug.WriteLine($"[ChatRepository] ===== GetMessagesAsync END =====");
                Debug.WriteLine($"[ChatRepository] *********************************************************************************");
                return messages;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] ===== GetMessagesAsync ERROR =====");
                Debug.WriteLine($"[ChatRepository] Error getting messages for conversation {conversationId}: {ex.Message}");
                Debug.WriteLine($"[ChatRepository] Exception type: {ex.GetType().Name}");
                Debug.WriteLine($"[ChatRepository] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    Debug.WriteLine($"[ChatRepository] InnerException: {ex.InnerException.Message}");
                }
                return new List<ChatMessage>();
            }
        }

        /// <summary>
        /// Gets all messages in the database (across all conversations) for debugging.
        /// </summary>
        public async Task<List<ChatMessage>> GetAllMessagesAsync()
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] GetAllMessagesAsync: Fetching ALL messages in database");
                var allMessages = await Database.Table<ChatMessage>().ToListAsync();
                Debug.WriteLine($"[ChatRepository] GetAllMessagesAsync: Found {allMessages.Count} total messages");
                return allMessages;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error getting all messages: {ex.Message}");
                return new List<ChatMessage>();
            }
        }

        public async Task<int> AddMessageAsync(ChatMessage message)
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] *********************************************************************************");
                Debug.WriteLine($"[ChatRepository] ===== AddMessageAsync START =====");
                Debug.WriteLine($"[ChatRepository] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
                Debug.WriteLine($"[ChatRepository] Message object reference: 0x{message.GetHashCode():X8}");
                Debug.WriteLine($"[ChatRepository] Saving message - Role={message.Role}, ContentLength={message.Content?.Length ?? 0}, HasImage={message.ImageDataUrl != null}");
                Debug.WriteLine($"[ChatRepository] *** CRITICAL INSPECT: message.ConversationId = {message.ConversationId} ***");
                Debug.WriteLine($"[ChatRepository] *** CRITICAL INSPECT: message.Id (before insert) = {message.Id} ***");
                Debug.WriteLine($"[ChatRepository] Database connection state: {(Database != null ? "CONNECTED" : "NULL - CRITICAL!")}");

                if (Database == null)
                {
                    Debug.WriteLine($"[ChatRepository] *** CRITICAL: Database connection is NULL! Cannot save message! ***");
                    return -1;
                }

                // Pre-flight check: verify conversation exists before inserting message
                Debug.WriteLine($"[ChatRepository] ===== PRE-FLIGHT CONVERSATION CHECK =====");
                Debug.WriteLine($"[ChatRepository] Checking if conversation {message.ConversationId} exists in DB...");
                var preCheckConv = await Database.Table<Conversation>()
                    .Where(c => c.Id == message.ConversationId)
                    .FirstOrDefaultAsync();
                Debug.WriteLine($"[ChatRepository] PRE-FLIGHT: Conversation {message.ConversationId} exists: {(preCheckConv != null ? $"YES (Title='{preCheckConv.Title}', Id={preCheckConv.Id})" : "NO - MESSAGE WILL BE ORPHANED!")}");

                if (preCheckConv == null)
                {
                    Debug.WriteLine($"[ChatRepository] *** CRITICAL: Conversation {message.ConversationId} does NOT exist in database! ***");
                    Debug.WriteLine($"[ChatRepository] *** Message will be saved with invalid ConversationId and will be orphaned! ***");
                    Debug.WriteLine($"[ChatRepository] *** This usually means the conversation was not saved properly before trying to save messages! ***");

                    // Dump all conversations to help debug
                    var allConvs = await Database.Table<Conversation>().ToListAsync();
                    Debug.WriteLine($"[ChatRepository] Available conversation IDs in DB: {string.Join(", ", allConvs.Select(c => c.Id))}");
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] *** PRE-FLIGHT PASSED: Conversation {message.ConversationId} exists in DB! ***");
                }

                Debug.WriteLine($"[ChatRepository] ===== CALLING InsertAsync =====");
                Debug.WriteLine($"[ChatRepository] Message object hash: 0x{message.GetHashCode()}");
                Debug.WriteLine($"[ChatRepository] Message.ConversationId value AT InsertAsync call: {message.ConversationId}");

                var rowsAffected = await Database.InsertAsync(message);
                var messageId = message.Id;

                Debug.WriteLine($"[ChatRepository] ===== POST-INSERT ANALYSIS =====");
                Debug.WriteLine($"[ChatRepository] InsertAsync rows affected: {rowsAffected}");
                Debug.WriteLine($"[ChatRepository] message.Id AFTER InsertAsync: {message.Id}");
                Debug.WriteLine($"[ChatRepository] SQLite auto-updated message.Id: {(messageId > 0 ? "YES" : "NO")}");
                Debug.WriteLine($"[ChatRepository] Message save result: {(messageId > 0 ? "SUCCESS - Message persisted to database" : "FAILED - ID <= 0, message NOT saved!")}");

                if (messageId <= 0)
                {
                    Debug.WriteLine($"[ChatRepository] *** CRITICAL: InsertAsync FAILED! Message was NOT saved to database! ***");
                    return messageId;
                }

                // Verify the message was actually saved WITH CORRECT ConversationId
                Debug.WriteLine($"[ChatRepository] ===== VERIFYING SAVED MESSAGE =====");
                Debug.WriteLine($"[ChatRepository] Fetching message {messageId} from database to verify ConversationId...");
                var verifyMsg = await Database.Table<ChatMessage>()
                    .Where(m => m.Id == messageId)
                    .FirstOrDefaultAsync();
                Debug.WriteLine($"[ChatRepository] VERIFICATION: Message {messageId} {(verifyMsg != null ? "EXISTS in database" : "NOT FOUND - database integrity issue!")}");

                if (verifyMsg != null)
                {
                    Debug.WriteLine($"[ChatRepository] VERIFICATION: Retrieved message details:");
                    Debug.WriteLine($"[ChatRepository]   verifyMsg.Id = {verifyMsg.Id}");
                    Debug.WriteLine($"[ChatRepository]   verifyMsg.ConversationId = {verifyMsg.ConversationId}");
                    Debug.WriteLine($"[ChatRepository]   Expected ConversationId = {message.ConversationId}");
                    Debug.WriteLine($"[ChatRepository]   ConversationId MATCH: {(verifyMsg.ConversationId == message.ConversationId ? "YES - CORRECT" : $"NO - WRONG! Saved as {verifyMsg.ConversationId} instead of {message.ConversationId}")}");
                    Debug.WriteLine($"[ChatRepository]   verifyMsg.Role = {verifyMsg.Role}");
                    Debug.WriteLine($"[ChatRepository]   verifyMsg.ContentLength = {verifyMsg.Content?.Length ?? 0}");

                    if (verifyMsg.ConversationId != message.ConversationId)
                    {
                        Debug.WriteLine($"[ChatRepository] *** CRITICAL BUG DETECTED: Message saved with WRONG ConversationId! ***");
                        Debug.WriteLine($"[ChatRepository] *** This explains why conversation shows 0 messages! ***");
                    }
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] *** CRITICAL: InsertAsync returned ID {messageId} but message NOT FOUND in database! ***");
                }

                // Debug: Count ALL messages in database (not filtered by conversation)
                var allMessagesCount = await Database.Table<ChatMessage>().CountAsync();
                Debug.WriteLine($"[ChatRepository] DEBUG: Total messages in entire database (all conversations): {allMessagesCount}");

                // CRITICAL: Verify conversation appears in history list (what user sees)
                Debug.WriteLine($"[ChatRepository] ===== HISTORY APPEARANCE CHECK =====");
                Debug.WriteLine($"[ChatRepository] Checking if conversation {message.ConversationId} will appear in history list...");
                var allConversations = await Database.Table<Conversation>()
                    .OrderByDescending(c => c.UpdatedAt)
                    .ToListAsync();
                Debug.WriteLine($"[ChatRepository] Total conversations in DB: {allConversations.Count}");
                var foundInHistory = allConversations.FirstOrDefault(c => c.Id == message.ConversationId);
                Debug.WriteLine($"[ChatRepository] Conversation {message.ConversationId} in history: {(foundInHistory != null ? "YES - User will see it" : "NO - User WON'T see it!")}");
                if (foundInHistory != null)
                {
                    Debug.WriteLine($"[ChatRepository] History entry position: {allConversations.IndexOf(foundInHistory) + 1} of {allConversations.Count}");
                }
                Debug.WriteLine($"[ChatRepository] ===== END HISTORY CHECK =====");

                // Update the conversation's updated timestamp
                Debug.WriteLine($"[ChatRepository] ===== UPDATING CONVERSATION TIMESTAMP =====");
                Debug.WriteLine($"[ChatRepository] Message ID {messageId} was just saved, now updating conversation {message.ConversationId} timestamp...");
                var conversation = await Database.Table<Conversation>()
                    .Where(c => c.Id == message.ConversationId)
                    .FirstOrDefaultAsync();

                if (conversation != null)
                {
                    Debug.WriteLine($"[ChatRepository] Conversation {message.ConversationId} found in DB, updating UpdatedAt...");
                    var oldUpdatedAt = conversation.UpdatedAt;
                    conversation.UpdatedAt = DateTime.UtcNow;
                    var updateResult = await Database.UpdateAsync(conversation);
                    Debug.WriteLine($"[ChatRepository] Updated conversation {conversation.Id} - UpdatedAt: {oldUpdatedAt:HH:mm:ss.fff} -> {conversation.UpdatedAt:HH:mm:ss.fff}, rows={updateResult}");

                    // Verify the count (MessageCount is now derived, not stored)
                    var actualCount = await Database.Table<ChatMessage>()
                        .Where(m => m.ConversationId == message.ConversationId)
                        .CountAsync();
                    Debug.WriteLine($"[ChatRepository] VERIFICATION: Actual message count in DB for conversation {conversation.Id} = {actualCount}");

                    if (actualCount == 0)
                    {
                        Debug.WriteLine($"[ChatRepository] *** CRITICAL: After saving message, conversation still shows 0 messages! ***");
                        Debug.WriteLine($"[ChatRepository] *** This confirms the message was saved with WRONG ConversationId! ***");
                    }
                    else
                    {
                        Debug.WriteLine($"[ChatRepository] *** SUCCESS: Message save verified - conversation now has {actualCount} messages in DB ***");
                    }

                    // CRITICAL: Final sanity check - ensure conversation still exists in DB after message save
                    var finalConvCheck = await Database.Table<Conversation>()
                        .Where(c => c.Id == conversation.Id)
                        .FirstOrDefaultAsync();
                    Debug.WriteLine($"[ChatRepository] FINAL SANITY: Conversation {conversation.Id} exists: {(finalConvCheck != null ? "YES" : "NO - CONVERSATION LOST!")}");
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] *** WARNING: Conversation {message.ConversationId} not found for timestamp update! ***");
                }

                Debug.WriteLine($"[ChatRepository] ===== AddMessageAsync END =====");
                Debug.WriteLine($"[ChatRepository] *********************************************************************************");
                return messageId;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] ===== AddMessageAsync ERROR =====");
                Debug.WriteLine($"[ChatRepository] {ex.GetType().Name}: {ex.Message}");
                Debug.WriteLine($"[ChatRepository] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    Debug.WriteLine($"[ChatRepository] InnerException: {ex.InnerException.Message}");
                }
                return -1;
            }
        }

        public async Task<bool> UpdateMessageAsync(ChatMessage message)
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] ===== UPDATE MESSAGE START =====");
                Debug.WriteLine($"[ChatRepository] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");
                Debug.WriteLine($"[ChatRepository] Updating message ID={message.Id}, ConversationId={message.ConversationId}");
                Debug.WriteLine($"[ChatRepository] Content length: {message.Content?.Length ?? 0}, ThinkingContent length: {message.ThinkingContent?.Length ?? 0}");

                // Pre-flight check: verify message exists before updating
                var preCheckMsg = await Database.Table<ChatMessage>()
                    .Where(m => m.Id == message.Id)
                    .FirstOrDefaultAsync();
                Debug.WriteLine($"[ChatRepository] PRE-FLIGHT: Message {message.Id} exists: {(preCheckMsg != null ? "YES" : "NO - UPDATE WILL FAIL!")}");

                if (preCheckMsg != null)
                {
                    Debug.WriteLine($"[ChatRepository] PRE-FLIGHT: Current content length in DB: {preCheckMsg.Content?.Length ?? 0}");
                }

                var result = await Database.UpdateAsync(message);

                Debug.WriteLine($"[ChatRepository] UpdateAsync result: {result} rows affected");
                Debug.WriteLine($"[ChatRepository] Update result: {(result > 0 ? "SUCCESS" : "FAILED - No rows updated")}");

                // Verify the update
                var verifyMsg = await Database.Table<ChatMessage>()
                    .Where(m => m.Id == message.Id)
                    .FirstOrDefaultAsync();

                if (verifyMsg != null)
                {
                    Debug.WriteLine($"[ChatRepository] VERIFIED: Message {message.Id} exists in DB after update");
                    Debug.WriteLine($"[ChatRepository] VERIFIED: Content length in DB: {verifyMsg.Content?.Length ?? 0}");
                    Debug.WriteLine($"[ChatRepository] VERIFIED: Content matches: {(verifyMsg.Content == message.Content ? "YES" : "NO - CONTENT MISMATCH!")}");
                }
                else
                {
                    Debug.WriteLine($"[ChatRepository] *** WARNING: Message {message.Id} NOT FOUND in DB after update! ***");
                }

                Debug.WriteLine($"[ChatRepository] ===== UPDATE MESSAGE END =====");
                return result > 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] ===== UPDATE MESSAGE ERROR =====");
                Debug.WriteLine($"[ChatRepository] {ex.GetType().Name}: {ex.Message}");
                Debug.WriteLine($"[ChatRepository] StackTrace: {ex.StackTrace}");
                if (ex.InnerException != null)
                {
                    Debug.WriteLine($"[ChatRepository] InnerException: {ex.InnerException.Message}");
                }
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

                    // Update the conversation's updated timestamp
                    var conversation = await Database.Table<Conversation>()
                        .Where(c => c.Id == message.ConversationId)
                        .FirstOrDefaultAsync();

                    if (conversation != null)
                    {
                        conversation.UpdatedAt = DateTime.UtcNow;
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

                var summaries = new List<ConversationSummary>();
                foreach (var c in conversations)
                {
                    // Derive message count from actual messages
                    var actualCount = await Database.Table<ChatMessage>()
                        .Where(m => m.ConversationId == c.Id)
                        .CountAsync();

                    summaries.Add(new ConversationSummary
                    {
                        Id = c.Id,
                        Title = c.Title,
                        ModelUsed = c.ModelUsed,
                        Provider = c.Provider,
                        CreatedAt = c.CreatedAt,
                        UpdatedAt = c.UpdatedAt,
                        MessageCount = actualCount
                    });
                }

                return summaries;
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

        /// <summary>
        /// Debug method to dump all data in the database for troubleshooting.
        /// </summary>
        public async Task<string> DumpDatabaseStateAsync()
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] ===== DATABASE DUMP START =====");
                Debug.WriteLine($"[ChatRepository] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");

                // Check database file status
                var dbPath = _databaseService.DatabasePath;
                Debug.WriteLine($"[ChatRepository] Database file path: {dbPath}");
                Debug.WriteLine($"[ChatRepository] Database file exists: {File.Exists(dbPath)}");
                if (File.Exists(dbPath))
                {
                    var fileInfo = new FileInfo(dbPath);
                    Debug.WriteLine($"[ChatRepository] Database file size: {fileInfo.Length} bytes");
                    Debug.WriteLine($"[ChatRepository] Database last modified: {fileInfo.LastWriteTime:HH:mm:ss.fff}");
                }

                var allConversations = await Database.Table<Conversation>().ToListAsync();
                var allMessages = await Database.Table<ChatMessage>().ToListAsync();

                Debug.WriteLine($"[ChatRepository] DATABASE DUMP: {allConversations.Count} conversations, {allMessages.Count} total messages");

                foreach (var conv in allConversations)
                {
                    var msgCount = allMessages.Count(m => m.ConversationId == conv.Id);
                    Debug.WriteLine($"[ChatRepository] CONV[{conv.Id}]: Title='{conv.Title}', Model={conv.ModelUsed}, Provider={conv.Provider}, MessagesInDB={msgCount}");
                }

                foreach (var msg in allMessages)
                {
                    Debug.WriteLine($"[ChatRepository] MSG[{msg.Id}]: ConvId={msg.ConversationId}, Role={msg.Role}, ContentLength={msg.Content?.Length ?? 0}, HasImage={msg.ImageDataUrl != null}");
                }

                // Check for orphaned messages (messages with invalid conversation IDs)
                var orphanedMessages = allMessages.Where(m => m.ConversationId <= 0).ToList();
                if (orphanedMessages.Any())
                {
                    Debug.WriteLine($"[ChatRepository] *** WARNING: Found {orphanedMessages.Count} orphaned messages (invalid ConversationId) ***");
                    foreach (var orphan in orphanedMessages)
                    {
                        Debug.WriteLine($"[ChatRepository] ORPHAN: MsgId={orphan.Id}, ConvId={orphan.Id}, Role={orphan.Role}");
                    }
                }

                // Check for messages pointing to non-existent conversations
                var validConvIds = allConversations.Select(c => c.Id).ToHashSet();
                var danglingMessages = allMessages.Where(m => !validConvIds.Contains(m.ConversationId)).ToList();
                if (danglingMessages.Any())
                {
                    Debug.WriteLine($"[ChatRepository] *** WARNING: Found {danglingMessages.Count} dangling messages (ConversationId doesn't exist) ***");
                    foreach (var dangling in danglingMessages)
                    {
                        Debug.WriteLine($"[ChatRepository] DANGLING: MsgId={dangling.Id}, ConvId={dangling.ConversationId}, Role={dangling.Role}");
                    }
                }

                Debug.WriteLine($"[ChatRepository] ===== DATABASE DUMP END =====");
                return $"Conversations: {allConversations.Count}, Messages: {allMessages.Count}";
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] DATABASE DUMP ERROR: {ex.Message}");
                if (ex.InnerException != null)
                {
                    Debug.WriteLine($"[ChatRepository] DATABASE DUMP INNER ERROR: {ex.InnerException.Message}");
                }
                return $"Error: {ex.Message}";
            }
        }

        /// <summary>
        /// Deletes conversations that have no messages.
        /// Returns the number of conversations deleted.
        /// </summary>
        public async Task<int> DeleteEmptyConversationsAsync()
        {
            try
            {
                Debug.WriteLine($"[ChatRepository] DeleteEmptyConversationsAsync: START");
                Debug.WriteLine($"[ChatRepository] Thread={Thread.CurrentThread.ManagedThreadId}, IsThreadPoolThread={Thread.CurrentThread.IsThreadPoolThread}");

                // Get all conversations (need full objects since SQLite.NET doesn't support Select)
                var allConversations = await Database.Table<Conversation>().ToListAsync();

                if (allConversations.Count == 0)
                {
                    Debug.WriteLine($"[ChatRepository] No conversations to check");
                    return 0;
                }

                Debug.WriteLine($"[ChatRepository] Checking {allConversations.Count} conversations for emptiness");
                Debug.WriteLine($"[ChatRepository] Conversation IDs to check: {string.Join(", ", allConversations.Select(c => c.Id))}");

                // First, let's get all messages to see the overall picture
                var allMessages = await Database.Table<ChatMessage>().ToListAsync();
                Debug.WriteLine($"[ChatRepository] Total messages in DB: {allMessages.Count}");
                Debug.WriteLine($"[ChatRepository] Message ConversationIds: {string.Join(", ", allMessages.Select(m => m.ConversationId).Distinct())}");

                var emptyConversationIds = new List<int>();
                foreach (var conversation in allConversations)
                {
                    // Check if conversation has any messages
                    var messageCount = await Database.Table<ChatMessage>()
                        .Where(m => m.ConversationId == conversation.Id)
                        .CountAsync();

                    Debug.WriteLine($"[ChatRepository] Conversation {conversation.Id} ('{conversation.Title}'): {messageCount} messages");

                    if (messageCount == 0)
                    {
                        Debug.WriteLine($"[ChatRepository] *** Conversation {conversation.Id} is empty (0 messages) - WILL BE DELETED ***");
                        Debug.WriteLine($"[ChatRepository] *** This conversation was created but no messages were saved to it! ***");
                        emptyConversationIds.Add(conversation.Id);
                    }
                }

                Debug.WriteLine($"[ChatRepository] Empty conversations to delete: {string.Join(", ", emptyConversationIds)}");

                // Delete empty conversations
                int deletedCount = 0;
                foreach (var conversationId in emptyConversationIds)
                {
                    var result = await Database.DeleteAsync<Conversation>(conversationId);
                    if (result > 0)
                    {
                        deletedCount++;
                        Debug.WriteLine($"[ChatRepository] Deleted empty conversation {conversationId}");
                    }
                }

                Debug.WriteLine($"[ChatRepository] DeleteEmptyConversationsAsync: Deleted {deletedCount} empty conversations");

                // Final state check
                var remainingConvCount = await Database.Table<Conversation>().CountAsync();
                var remainingMsgCount = await Database.Table<ChatMessage>().CountAsync();
                Debug.WriteLine($"[ChatRepository] Final state: {remainingConvCount} conversations, {remainingMsgCount} messages");

                return deletedCount;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ChatRepository] Error deleting empty conversations: {ex.Message}");
                return 0;
            }
        }
    }
}
