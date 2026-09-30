namespace ChemCalculationAndManagementApp.Services
{
    /// <summary>
    /// Interface for application settings.
    /// Enables dependency injection and testing without concrete dependencies.
    /// </summary>
    public interface ISettingsService
    {
        bool DebugEnabled { get; set; }
        string AiProvider { get; set; }
        string OpenRouterApiKey { get; set; }
        string OpenAiProxyApiKey { get; set; }
        string OpenAiProxyBaseUrl { get; set; }
        string ZaiApiKey { get; set; }
        bool ZaiSubscriptionMode { get; set; }
        string ChutesApiKey { get; set; }
        int PhotoQuality { get; set; }
        int MaxResolution { get; set; }
        bool CompactModelNames { get; set; }
        bool HideModelsOlderThanMaxAge { get; set; }
        int ModelMaxAgeDays { get; set; }
        bool ShowG4fProxyModels { get; set; }
        string HiddenModelIds { get; set; }
        string TranscriptionProvider { get; set; }
        string TranscriptionMultimodalModel { get; set; }
        string LocalWhisperEngine { get; set; }
        string TranscriptionLanguage { get; set; }
        string LocalWhisperModelPath { get; set; }
        string LocalWhisperGpuAdapter { get; set; }
        bool LocalWhisperFallbackToChutes { get; set; }
        Models.TextMode TranscriptionTextMode { get; set; }

        /// <summary>
        /// Which TTS backend to use: <c>Platform</c> (the OS voice) or <c>Sherpa</c> (a downloaded
        /// neural voice). Resolved through <c>TtsBuildOptions.EffectiveBackend</c>, because a build
        /// without the sherpa flag cannot honour a stored <c>Sherpa</c>.
        /// </summary>
        string TtsBackend { get; set; }

        /// <summary>
        /// Whether finished answers are spoken automatically. Off by default: a chat that starts
        /// talking unprompted is startling, and on a phone it is a public-space problem.
        /// </summary>
        bool TtsAutoSpeak { get; set; }

        /// <summary>
        /// Directory holding a sherpa-onnx voice model (one .onnx plus tokens.txt, optionally
        /// espeak-ng-data). Empty until a voice is downloaded.
        /// </summary>
        string TtsModelDirectory { get; set; }

        /// <summary>Speaking rate multiplier; 1.0 is the model's own pace.</summary>
        double TtsSpeed { get; set; }

        /// <summary>Speaker id for multi-speaker voices. Ignored by single-speaker models.</summary>
        int TtsSpeakerId { get; set; }
        string DefaultChatExportFormat { get; set; }
        bool ShowConversationTokenTotal { get; set; }
        string ChatColorScheme { get; set; }

        /// <summary>
        /// Which backend serves <b>conversation</b>: "Cloud", "Local", or "LocalWithCloudFallback".
        ///
        /// This is the chat lane. It is deliberately not the lane the agent's tool round uses — see
        /// <see cref="AgentLlmProvider"/> — because the two want opposite things from a model.
        /// </summary>
        string LlmProvider { get; set; }

        /// <summary>
        /// Which backend serves the agent's tool round: "SameAsChat" (the default), "Cloud",
        /// "Local", or "LocalWithCloudFallback".
        ///
        /// Separate from <see cref="LlmProvider"/> because conversation and tool calling pull in
        /// opposite directions. Conversation is latency-bound and a small local model answers 4.75×
        /// faster than the 1.1 GB one; tool calling is the capability aggressive quantisation
        /// damages first, so it wants the largest model available — which on this device means the
        /// cloud, at no cost in device memory.
        ///
        /// Before this existed there was one setting for both, which forced a choice: a chat-only
        /// local model made the agent unreachable, and using the agent forced the slow model onto
        /// chat. Splitting the lanes is what makes "fast local chat, reliable cloud tool calling"
        /// possible without two local models resident at once on a 6 GB device.
        ///
        /// "SameAsChat" is the default so an existing configuration routes exactly as it did before.
        /// That matters most for a local agent, which keeps working with no network — a cloud
        /// default would have silently taken offline use away.
        /// </summary>
        string AgentLlmProvider { get; set; }

        /// <summary>
        /// Id of the selected on-device model. Matches a <c>LocalModelDescriptor.Id</c>; empty
        /// means none has been chosen yet.
        /// </summary>
        string LocalLlmModelId { get; set; }

        /// <summary>
        /// Refuse to download a model over mobile data. Models here are 250 MB – 1.7 GB, so this
        /// defaults to on.
        /// </summary>
        bool LocalLlmDownloadOverWifiOnly { get; set; }

        /// <summary>
        /// Escalate to cloud when the local model is missing or cannot run.
        /// </summary>
        bool LocalLlmFallbackToCloud { get; set; }

        /// <summary>
        /// Id of the cloud model the chat UI currently has selected.
        ///
        /// Persisted rather than passed because the agent does not know about models: it builds a
        /// request without a <c>Model</c> and the backend resolves one. The local backend uses
        /// <see cref="LocalLlmModelId"/> for that; the cloud backend needs this, since a cloud
        /// request must name a model. Without it the cloud agent path can only throw.
        /// </summary>
        string LastCloudModelId { get; set; }

        Task<string> GetGitHubTokenAsync();
        Task SetGitHubTokenAsync(string value);

        /// <summary>
        /// Hugging Face access token, only needed for gated repositories.
        /// </summary>
        Task<string> GetHuggingFaceTokenAsync();
        Task SetHuggingFaceTokenAsync(string value);
    }
}
