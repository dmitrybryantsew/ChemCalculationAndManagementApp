using SQLite;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ChemCalculationAndManagementApp.Models
{
    /// <summary>
    /// Represents a conversation containing multiple messages.
    /// </summary>
    public class Conversation
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        /// <summary>
        /// Title of the conversation (auto-generated from first message or user-set)
        /// </summary>
        [MaxLength(200)]
        public string Title { get; set; } = "New Conversation";

        /// <summary>
        /// The AI model used for this conversation (e.g., "gpt-4", "claude-3")
        /// </summary>
        [MaxLength(100)]
        public string ModelUsed { get; set; } = string.Empty;

        /// <summary>
        /// The AI provider used (e.g., "OpenRouter", "ZAI", "Chutes")
        /// </summary>
        [MaxLength(50)]
        public string Provider { get; set; } = string.Empty;

        /// <summary>
        /// Timestamp when the conversation was created
        /// </summary>
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Timestamp when the conversation was last updated
        /// </summary>
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Cached count of messages in this conversation
        /// </summary>
        public int MessageCount { get; set; }

        // Note: Messages are loaded separately via the repository to avoid circular loading
        // This property is not persisted to SQLite
        [Ignore]
        public List<ChatMessage>? Messages { get; set; }

        /// <summary>
        /// Generates a title from the first user message (max 50 chars)
        /// </summary>
        public static string GenerateTitleFromFirstMessage(string firstUserMessage)
        {
            if (string.IsNullOrWhiteSpace(firstUserMessage))
                return "New Conversation";

            var trimmed = firstUserMessage.Trim();
            return trimmed.Length > 50 ? trimmed.Substring(0, 47) + "..." : trimmed;
        }
    }
}
