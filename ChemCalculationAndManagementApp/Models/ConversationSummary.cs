using System;

namespace ChemCalculationAndManagementApp.Models
{
    /// <summary>
    /// Lightweight DTO for displaying conversations in a list view.
    /// Used to avoid loading full message history when just showing the conversation list.
    /// </summary>
    public class ConversationSummary
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
        public string ModelUsed { get; set; } = string.Empty;
        public string Provider { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public int MessageCount { get; set; }

        /// <summary>
        /// Human-readable time since last update (e.g., "2 hours ago")
        /// </summary>
        public string TimeAgo
        {
            get
            {
                var span = DateTime.UtcNow - UpdatedAt;
                if (span.TotalMinutes < 1)
                    return "Just now";
                if (span.TotalMinutes < 60)
                    return $"{(int)span.TotalMinutes}m ago";
                if (span.TotalHours < 24)
                    return $"{(int)span.TotalHours}h ago";
                if (span.TotalDays < 7)
                    return $"{(int)span.TotalDays}d ago";
                return UpdatedAt.ToString("MMM dd, yyyy");
            }
        }
    }
}
