namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// Turns an <see cref="AgentStage"/> into the line the chat shows while a turn is running.
    ///
    /// <b>Why the line exists.</b> The agent used to be a silent wait. The answer only starts
    /// streaming <i>after</i> the tool round, and the first thing in that round is a prefill of the
    /// tool schema plus the whole conversation — measured in tens of seconds on this device. So
    /// without a status line the app looks frozen for the entire selection turn, and a user who does
    /// not know what is happening concludes it has hung.
    ///
    /// <b>Why it lives here rather than in the view model.</b> <c>ChatViewModel</c> has MAUI
    /// dependencies and is excluded from the test project, so wording kept there cannot be pinned.
    /// This is pure string mapping with no UI types — which is exactly the part worth testing.
    /// </summary>
    public static class AgentStageText
    {
        /// <summary>
        /// The line for a stage, or <c>null</c> when nothing should be shown.
        ///
        /// Two stages deliberately show nothing. <see cref="AgentStage.Routing"/> is rule-based and
        /// instant, so anything shown for it would be a flash of text appearing and vanishing within
        /// the same frame. <see cref="AgentStage.Done"/> means the wait is over — and by then the
        /// answer is either already streaming or already on screen.
        ///
        /// The wording is plain prose, never internal vocabulary: the user is waiting, not
        /// debugging. "Working out what to do…" rather than "Selecting tool…", which is what the
        /// stage is called here. <c>AgentStageTextTests</c> pins that.
        /// </summary>
        public static string? Describe(AgentStage stage) => stage switch
        {
            AgentStage.SelectingTool => "Working out what to do…",

            // Covers both a read and a write. The stage is shared: a search runs here, and so does
            // an approved write. Anything more specific would be wrong for one of them.
            AgentStage.RunningTool => "Working on it…",

            AgentStage.Phrasing => "Writing the answer…",

            _ => null
        };
    }
}
