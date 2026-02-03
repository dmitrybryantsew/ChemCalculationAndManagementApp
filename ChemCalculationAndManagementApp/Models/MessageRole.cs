namespace ChemCalculationAndManagementApp.Models
{
    /// <summary>
    /// Defines the role of a message sender in a conversation.
    /// </summary>
    public enum MessageRole
    {
        /// <summary>
        /// Message from the user
        /// </summary>
        User = 0,

        /// <summary>
        /// Message from the AI assistant
        /// </summary>
        Assistant = 1,

        /// <summary>
        /// System message (for context/instructions)
        /// </summary>
        System = 2
    }
}
