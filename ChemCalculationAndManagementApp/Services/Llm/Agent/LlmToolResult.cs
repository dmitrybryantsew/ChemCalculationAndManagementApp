namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// What a tool produced.
    /// </summary>
    public sealed class LlmToolResult
    {
        private LlmToolResult(bool success, string content, bool isSelfContained, string? displayText)
        {
            Success = success;
            Content = content;
            IsSelfContained = isSelfContained;
            DisplayText = displayText;
        }

        public bool Success { get; }

        /// <summary>
        /// Text fed back to the model as the tool's reply. Should be short and factual — every
        /// token here is paid for again on the next prefill, which is the dominant latency term
        /// on this device.
        /// </summary>
        public string Content { get; }

        /// <summary>
        /// When true, <see cref="Content"/> is already the finished answer and the agent returns
        /// it without a second model round trip.
        ///
        /// This is worth more than it looks. A second call means a second prefill of the whole
        /// conversation plus the tool output, which on this device costs tens of seconds. For a
        /// lookup whose result is a fact the user asked for ("what page am I on?"), asking the
        /// model to re-phrase that fact buys nothing.
        /// </summary>
        public bool IsSelfContained { get; }

        /// <summary>Optional pre-rendered text for the UI, when the raw content is machine-shaped.</summary>
        public string? DisplayText { get; init; }

        public static LlmToolResult Ok(string content, bool selfContained = false) =>
            new(true, content, selfContained, null);

        public static LlmToolResult Fail(string message) =>
            new(false, message, true, null);
    }
}
