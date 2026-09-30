namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// How a turn ended. The UI needs this because each case deserves a different reaction —
    /// a proposal needs a confirm button, a failure needs the raw text, an answer needs nothing.
    /// </summary>
    public enum AgentStatus
    {
        /// <summary>Plain answer, no tool involved.</summary>
        Answered,

        /// <summary>A tool ran and its result is the answer.</summary>
        ToolCompleted,

        /// <summary>A write was proposed and is waiting for the user to confirm it.</summary>
        AwaitingConfirmation,

        /// <summary>The model produced a call that failed validation. Nothing was executed.</summary>
        InvalidToolCall,

        /// <summary>The tool ran and reported failure. Nothing was changed.</summary>
        ToolFailed
    }

    /// <summary>
    /// The complete record of one agent turn: what was decided, what ran, what came back.
    ///
    /// Returning a record rather than a bare string is deliberate. A local agent on a phone fails
    /// in ways a user can act on — a missing model, a misread title, a tool that found nothing —
    /// and collapsing all of that into one string of text throws away the information needed to
    /// offer the right next step.
    /// </summary>
    public sealed class AgentRun
    {
        public required AgentStatus Status { get; init; }

        /// <summary>Text to show the user. Always populated, even on failure.</summary>
        public required string Answer { get; init; }

        /// <summary>Set when <see cref="Status"/> is <see cref="AgentStatus.AwaitingConfirmation"/>.</summary>
        public LlmToolInvocation? ProposedAction { get; init; }

        /// <summary>
        /// What the proposed action would actually do, resolved against stored data — the resolved
        /// record and its current value, not the model's wording.
        ///
        /// Null when the tool cannot preview itself (see <see cref="IResolvableLlmTool"/>), in which
        /// case <see cref="ProposedAction"/> is the only description available. Kept alongside the
        /// invocation rather than replacing it: showing both lets a user notice a mismatch between
        /// what the model asked for and what would happen, which is precisely the failure this
        /// guards against.
        /// </summary>
        public string? ProposedDescription { get; init; }

        /// <summary>The tool that produced <see cref="Answer"/>, when one ran.</summary>
        public LlmToolResult? ToolResult { get; init; }

        /// <summary>Which tool ran, for logging and the diagnostics panel.</summary>
        public string? ToolName { get; init; }

        /// <summary>
        /// Technical detail for the "why did it do that" case — the validation error, or the raw
        /// model output. Shown only behind a disclosure in the UI.
        /// </summary>
        public string? Diagnostic { get; init; }

        /// <summary>True when this turn went down the tool path at all.</summary>
        public bool UsedTools { get; init; }

        /// <summary>
        /// The conversation state after this turn, so a confirmation can be resumed without
        /// re-running the model. Storing it avoids a second prefill just to re-derive the same call.
        /// </summary>
        public IReadOnlyList<LlmMessage>? ResumeMessages { get; init; }

        public static AgentRun Simple(string answer, string? diagnostic = null) =>
            new() { Status = AgentStatus.Answered, Answer = answer, Diagnostic = diagnostic };
    }
}
