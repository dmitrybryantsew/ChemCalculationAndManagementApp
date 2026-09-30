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

        public bool IsAvailable =>
            ResolveProvider() == ProviderCloud || _localLlamaService.IsAvailable || _cloudLlmService.IsAvailable;

        /// <summary>
        /// Whether the backend this request would actually reach can call tools.
        ///
        /// Routed through <see cref="SelectBackend"/> on purpose, so it reports what will really
        /// happen rather than what the provider setting nominally says. When local is selected but
        /// unusable and fallback is on, this returns false — because the request lands on the cloud
        /// adapter, which cannot call tools, and the caller needs to know that before it commits to
        /// the agent path.
        /// </summary>
        public bool SupportsToolCalling
        {
            get
            {
                try
                {
                    return SelectBackend(ResolveProvider()).SupportsToolCalling;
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
        /// for this and for the ordinary cloud adapter.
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
            var provider = ResolveProvider();
            var backend = SelectBackend(provider);

            Debug.WriteLine($"[LlmRouter] provider={provider} backend={backend.BackendName} model={request.Model}");

            await foreach (var chunk in backend.StreamAsync(request, cancellationToken))
            {
                yield return chunk;
            }
        }

        /// <summary>
        /// Chooses a backend. Runs before any token is produced, so a fallback here is invisible
        /// to the caller — it just gets an answer from the other backend.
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

        private string ResolveProvider()
        {
            var provider = _settingsService.LlmProvider?.Trim();
            return string.IsNullOrWhiteSpace(provider) ? ProviderCloud : provider;
        }
    }
}
