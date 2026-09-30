using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services;

namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// Routes chat requests to the configured backend, with optional escalation from local to
    /// cloud. Structurally the same component as <c>TranscriptionRouterService</c>, so the two
    /// halves of the app behave the same way when a local model is missing or fails.
    ///
    /// <b>There are two lanes, and they can point at different backends.</b> A request declares
    /// which one it belongs to with <see cref="LlmChatRequest.Purpose"/>: conversation is served on
    /// the chat lane (<c>LlmProvider</c>), and the agent's tool round on the agent lane
    /// (<c>AgentLlmProvider</c>, default "SameAsChat"). The split exists because the two want
    /// opposite things from a model — conversation is latency-bound and a small local model is
    /// 4.75× faster, while tool calling is the capability the smallest quantisations lose first.
    /// A single setting forced a choice between a slow chat and an unreachable agent.
    ///
    /// <b>Fallback happens before the stream starts, not during it.</b> This is deliberate. Once
    /// tokens have been emitted, switching to a different model mid-answer would splice two
    /// models' output together and silently change the voice of the reply. A missing or unusable
    /// local model is detectable up front (<see cref="ILlmChatService.IsAvailable"/>), which covers
    /// the realistic failure cases: model not downloaded, wrong platform, backend not compiled in.
    /// A failure *after* the first token is logged and propagated so the UI can show it.
    /// </summary>
    public sealed class LlmRouterService : ILlmChatService
    {
        public const string ProviderCloud = "Cloud";
        public const string ProviderLocal = "Local";
        public const string ProviderLocalWithFallback = "LocalWithCloudFallback";

        /// <summary>
        /// Agent-lane setting meaning "use whatever the chat lane uses". The default, so a
        /// configuration that predates the agent lane routes exactly as it did before.
        /// </summary>
        public const string ProviderSameAsChat = "SameAsChat";

        private readonly ISettingsService _settingsService;
        private readonly LocalLlamaService _localLlamaService;
        private readonly CloudLlmService _cloudLlmService;

        public LlmRouterService(
            ISettingsService settingsService,
            LocalLlamaService localLlamaService,
            CloudLlmService cloudLlmService)
        {
            _settingsService = settingsService;
            _localLlamaService = localLlamaService;
            _cloudLlmService = cloudLlmService;
        }

        public string BackendName => "Router";

        /// <summary>
        /// Whether the <b>chat lane</b> can serve a request.
        ///
        /// Answered for the chat lane rather than for both, because it is the lane every turn
        /// starts on: even a command is classified as a command by a conversational turn first, and
        /// a message that turns out not to be one is answered there.
        /// </summary>
        public bool IsAvailable =>
            ResolveProvider() == ProviderCloud || _localLlamaService.IsAvailable || _cloudLlmService.IsAvailable;

        /// <summary>
        /// Whether the backend a <b>tool round</b> would reach can call tools.
        ///
        /// Routed through <see cref="SelectBackend"/> on purpose, so it reports what will really
        /// happen rather than what a provider setting nominally says. When the agent lane is local
        /// and the selected model is chat-only, this is false even though the local backend is
        /// perfectly usable — the flag is about tool calling, not about reachability, and
        /// <see cref="UnavailabilityReason"/> is the one that answers the second question.
        ///
        /// Answered for the agent lane, not the chat lane: the caller is asking whether the agent
        /// can run, and the two lanes are routinely pointed at different backends.
        /// </summary>
        public bool SupportsToolCalling
        {
            get
            {
                try
                {
                    return SelectBackend(ResolveProvider(LlmPurpose.Agent)).SupportsToolCalling;
                }
                catch (LlmBackendUnavailableException)
                {
                    // No usable backend at all. Not a tool-calling situation either way.
                    return false;
                }
            }
        }

        /// <summary>
        /// Why the request cannot be served, or null if it can.
        ///
        /// Answered by asking <see cref="SelectBackend"/> — the same call that would dispatch the
        /// request — so this reports what will really happen rather than what the provider setting
        /// nominally says. The cloud adapter never reports a reason (a missing key is the caller's
        /// own check to make), so a non-null value here means precisely: a local backend was
        /// selected, it cannot run, and fallback is off.
        ///
        /// That is the one case a caller must not mistake for "use the cloud instead". It is also
        /// the case <see cref="SupportsToolCalling"/> cannot express, because it returns false both
        /// for this and for a chat-only local model on the agent lane.
        ///
        /// Answered for the <b>chat lane</b>, because a non-null value makes the caller abandon the
        /// turn — and abandoning it on account of a lane the turn might never have reached would be
        /// wrong. The chat lane is the one every turn starts on.
        /// </summary>
        public string? UnavailabilityReason
        {
            get
            {
                try
                {
                    return SelectBackend(ResolveProvider()).UnavailabilityReason;
                }
                catch (LlmBackendUnavailableException ex)
                {
                    return ex.Message;
                }
            }
        }

        /// <summary>
        /// True when a request would be served on-device, decided by the router's own selection
        /// rather than by reading the provider setting.
        ///
        /// The two disagree exactly when it matters: with local selected and fallback on, the
        /// setting says "Local" while the answer in fact comes from the cloud. Measured on the
        /// X663B before this existed — a conversation served entirely by llama.cpp with the device
        /// in airplane mode was persisted as
        /// <c>Provider=Chutes, ModelUsed=google/gemma-4-31B-turbo-TEE</c>, i.e. the opposite of
        /// what happened.
        ///
        /// Compared by identity, not by backend name: the router already holds the instance it
        /// selected, and a string comparison would start lying the moment a backend is renamed.
        ///
        /// Answered for the <b>chat lane</b>, because its caller records one provider per
        /// conversation and most turns are conversational. ⚠ With the lanes pointed at different
        /// backends a command answered by a cloud agent is therefore still labelled with the local
        /// chat model. That is a real imprecision, and it is preferred to the alternative — labelling
        /// every conversation by the agent lane would misname the common case instead of the rare one.
        /// </summary>
        public bool ActiveBackendIsLocal
        {
            get
            {
                try
                {
                    return ReferenceEquals(SelectBackend(ResolveProvider()), _localLlamaService);
                }
                catch (LlmBackendUnavailableException)
                {
                    return false;
                }
            }
        }

        public async IAsyncEnumerable<LlmChatChunk> StreamAsync(
            LlmChatRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var provider = ResolveProvider(request.Purpose);
            var backend = SelectBackend(provider);

            Debug.WriteLine(
                $"[LlmRouter] lane={request.Purpose} provider={provider} backend={backend.BackendName} "
                + $"model={request.Model}");

            await foreach (var chunk in backend.StreamAsync(request, cancellationToken))
            {
                yield return chunk;
            }
        }

        /// <summary>
        /// Chooses a backend. Runs before any token is produced, so a fallback here is invisible
        /// to the caller — it just gets an answer from the other backend.
        ///
        /// Lane-agnostic: the caller has already resolved which provider setting governs, because
        /// only it knows which lane the request is on.
        /// </summary>
        private ILlmChatService SelectBackend(string provider)
        {
            if (provider == ProviderCloud)
            {
                return _cloudLlmService;
            }

            var canFallBack = provider == ProviderLocalWithFallback
                              || _settingsService.LocalLlmFallbackToCloud;

            if (_localLlamaService.IsAvailable)
            {
                return _localLlamaService;
            }

            // Local was requested but cannot run. The backend owns the explanation, because only
            // it can tell "no model selected" apart from "not downloaded" apart from "this target
            // has no inference engine compiled in" — three problems with three different fixes.
            var reason = _localLlamaService.UnavailabilityReason ?? "unknown reason.";

            if (canFallBack)
            {
                Debug.WriteLine($"[LlmRouter] Local backend unavailable ({reason}); falling back to cloud.");
                return _cloudLlmService;
            }

            throw new LlmBackendUnavailableException(
                $"Local LLM is selected but unavailable: {reason} "
                + "Enable 'fall back to cloud' in Settings, or download a model.");
        }

        /// <summary>Which provider setting governs the chat lane.</summary>
        private string ResolveProvider() => ResolveProvider(LlmPurpose.Chat);

        /// <summary>
        /// Which provider setting governs the given lane.
        ///
        /// The agent lane defers to the chat lane when its own setting is blank or "SameAsChat",
        /// which is the default — so a configuration that never touched the agent setting routes
        /// exactly as it did before the lane existed. A blank value is treated as "SameAsChat"
        /// rather than as an error for the same reason: clearing the preference must not strand the
        /// agent with no provider at all.
        /// </summary>
        private string ResolveProvider(LlmPurpose purpose)
        {
            if (purpose == LlmPurpose.Agent)
            {
                var agent = _settingsService.AgentLlmProvider?.Trim();
                if (!string.IsNullOrWhiteSpace(agent)
                    && !string.Equals(agent, ProviderSameAsChat, StringComparison.OrdinalIgnoreCase))
                {
                    return agent;
                }
            }

            var provider = _settingsService.LlmProvider?.Trim();
            return string.IsNullOrWhiteSpace(provider) ? ProviderCloud : provider;
        }
    }
}
