using SQLite;
using System;

namespace ChemCalculationAndManagementApp.Models
{
    /// <summary>
    /// Represents a single message in a conversation.
    /// Stores the message content, role, and optional thinking/reasoning content.
    /// </summary>
    public class ChatMessage
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public int ConversationId { get; set; }

        /// <summary>
        /// The role of the message sender (user, assistant, system)
        /// </summary>
        public MessageRole Role { get; set; }

        /// <summary>
        /// The main content of the message
        /// </summary>
        [MaxLength(2000000)]
        public string Content { get; set; } = string.Empty;

        /// <summary>
        /// Optional thinking/reasoning content from models that support it
        /// </summary>
        [MaxLength(8000)]
        public string? ThinkingContent { get; set; }

        /// <summary>
        /// Timestamp when the message was created
        /// </summary>
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Number of tokens in this message (for usage tracking)
        /// </summary>
        public int TokenCount { get; set; }

        /// <summary>
        /// Optional image data URL for vision messages
        /// </summary>
        [MaxLength(2000000)]
        public string? ImageDataUrl { get; set; }

        /// <summary>
        /// Whether this message was streamed token-by-token
        /// </summary>
        public bool IsStreamed { get; set; }
    }
}
