using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChemCalculationAndManagementApp.Services
{
    public class AiModel
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; }

        // Display property that falls back to Id if Name is null/empty
        public string DisplayName => string.IsNullOrEmpty(Name) ? Id : Name;
    }

    // Helper wrapper for OpenAI-style responses (OpenRouter, ZAI)
    public class ModelListResponse
    {
        [JsonPropertyName("data")]
        public List<AiModel> Data { get; set; }
    }

    // ─── Chutes deserialization models ────────────────────────────────────────

    /// <summary>
    /// Represents one item returned by GET /chutes/.
    /// Extended with all known fields + a catch-all for unknowns so nothing
    /// is silently dropped during deserialization.
    /// </summary>
    public class ChuteItem
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("slug")]
        public string Slug { get; set; }

        // Additional fields the Chutes API may return — kept for diagnostics
        [JsonPropertyName("uid")]
        public string Uid { get; set; }

        [JsonPropertyName("username")]
        public string Username { get; set; }

        [JsonPropertyName("tagline")]
        public string Tagline { get; set; }

        [JsonPropertyName("standard_template")]
        public string StandardTemplate { get; set; }

        /// <summary>
        /// Catches any fields not explicitly declared above.
        /// Useful for debug logging to see exactly what the API sends.
        /// </summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement> ExtraFields { get; set; }
    }

    /// <summary>
    /// Paginated envelope that Chutes MAY use.  If the API returns
    /// { "results": [...], "count": N } instead of a bare array this
    /// class handles it transparently.
    /// </summary>
    public class ChutesListResponse
    {
        [JsonPropertyName("results")]
        public List<ChuteItem> Results { get; set; }

        [JsonPropertyName("count")]
        public int? Count { get; set; }
    }

    public class AiModelService
    {
        private readonly HttpClient _httpClient;
        private readonly SettingsService _settingsService;

        // Updated International Model IDs for Z.AI
        private readonly List<AiModel> _fallbackZaiModels = new()
        {
            new AiModel { Id = "glm-4.7", Name = "GLM-4.7 (Latest Flagship)" },
            new AiModel { Id = "glm-4.6v", Name = "GLM-4.6V (Vision SOTA)" }, // Use 4.6V, not 4V
            new AiModel { Id = "glm-4-plus", Name = "GLM-4 Plus" },
            new AiModel { Id = "glm-4-flash", Name = "GLM-4 Flash (Fast/Cheap)" },
            new AiModel { Id = "glm-4-air", Name = "GLM-4 Air" }
        };

        private readonly List<AiModel> _fallbackOpenRouterModels = new()
        {
            new AiModel { Id = "google/gemini-2.0-flash-lite-preview-02-05:free", Name = "Gemini 2.0 Flash Lite (Free)" },
            new AiModel { Id = "google/gemini-2.0-pro-exp-02-05:free", Name = "Gemini 2.0 Pro (Free)" },
            new AiModel { Id = "qwen/qwen2.5-vl-32b-instruct:free", Name = "Qwen 2.5 VL (Free)" },
            new AiModel { Id = "deepseek/deepseek-r1:free", Name = "DeepSeek R1 (Free)" }
        };

        // Fallback models for Chutes.ai (decentralized models)
        private readonly List<AiModel> _fallbackChutesModels = new()
        {
            new AiModel { Id = "unsloth/Llama-3.2-11B-Vision-Instruct",  Name = "Llama 3.2 11B Vision (Chemical/Vision)" },
            new AiModel { Id = "Qwen/Qwen2-VL-72B-Instruct",            Name = "Qwen 2 VL 72B (Vision SOTA)" },
            new AiModel { Id = "meta-llama/Meta-Llama-3.1-70B-Instruct", Name = "Llama 3.1 70B (Text Only)" }
        };

        // ── Last-debug-output storage (surfaced by ChatViewModel) ─────────────
        /// <summary>
        /// Set by FetchChutesModels when DebugEnabled is true.
        /// ChatViewModel reads this after GetModelsAsync returns and can
        /// display it in the UI so the tester doesn't have to dig through
        /// the Output window.
        /// </summary>
        public string LastDebugOutput { get; private set; }

        // ── Constructor ───────────────────────────────────────────────────────

        public AiModelService(SettingsService settingsService)
        {
            _httpClient = new HttpClient();
            _settingsService = settingsService;
        }

        // ── Public entry point ────────────────────────────────────────────────

        public async Task<List<AiModel>> GetModelsAsync()
        {
            string provider = _settingsService.AiProvider; // "OpenRouter", "ZAI", or "Chutes"
            LastDebugOutput = null; // reset each call

            try
            {
                if (provider == "ZAI")
                    return await FetchZaiModels() ?? _fallbackZaiModels;

                if (provider == "Chutes")
                    return await FetchChutesModels() ?? _fallbackChutesModels;

                return await FetchOpenRouterModels() ?? _fallbackOpenRouterModels;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[GetModelsAsync] Unhandled exception: {ex}");

                if (_settingsService.DebugEnabled)
                    LastDebugOutput = $"[FATAL] GetModelsAsync exception:\n  Type : {ex.GetType().Name}\n  Msg  : {ex.Message}\n  Stack: {ex.StackTrace}";

                return provider switch
                {
                    "ZAI"    => _fallbackZaiModels,
                    "Chutes" => _fallbackChutesModels,
                    _        => _fallbackOpenRouterModels
                };
            }
        }

        private async Task<List<AiModel>> FetchZaiModels()
        {
            var apiKey = _settingsService.ZaiApiKey;
            if (string.IsNullOrEmpty(apiKey)) return null;

            // Determine URL based on mode
            string baseUrl = _settingsService.ZaiSubscriptionMode
                ? "https://api.z.ai/api/coding/paas/v4/models"
                : "https://api.z.ai/api/paas/v4/models";

            var request = new HttpRequestMessage(HttpMethod.Get, baseUrl);
            request.Headers.Add("Authorization", $"Bearer {apiKey}");

            var response = await _httpClient.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<ModelListResponse>();
                return result?.Data;
            }
            return null;
        }

        private async Task<List<AiModel>> FetchOpenRouterModels()
        {
            var response = await _httpClient.GetAsync("https://openrouter.ai/api/v1/models");
            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<ModelListResponse>();
                // Filter OpenRouter list to prevent 1000+ items (optional logic here)
                // For now, return the top 20 or specific ones, or just all of them.
                // Let's just return the result if it's reasonable, or stick to fallback for safety
                // because OpenRouter returns HUNDREDS of models which might lag the UI.

                // Let's return the API list but maybe we want to sort/filter it later.
                // For simplicity now, let's return the API data.
                return result?.Data;
            }
            return null;
        }

        // ── Chutes (fully instrumented) ───────────────────────────────────────

        private async Task<List<AiModel>> FetchChutesModels()
        {
            bool debug = _settingsService.DebugEnabled;
            var log = new System.Text.StringBuilder();

            // ── 1. Validate API key ─────────────────────────────────────────────
            var apiKey = _settingsService.ChutesApiKey?.Trim(); // trim whitespace that breaks auth
            if (string.IsNullOrEmpty(apiKey))
            {
                string msg = "[Chutes] No API key provided — using fallback models.";
                System.Diagnostics.Debug.WriteLine(msg);
                if (debug) { log.AppendLine(msg); LastDebugOutput = log.ToString(); }
                return null;
            }

            if (debug)
                log.AppendLine($"[Chutes] API key length: {apiKey.Length} chars (first 8: {apiKey[..Math.Min(8, apiKey.Length)]}....)");

            // ── 2. Fire the request ─────────────────────────────────────────────
            string url = "https://api.chutes.ai/chutes/?include_public=true&limit=100";
            if (debug) log.AppendLine($"[Chutes] GET {url}");

            HttpResponseMessage response;
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("Authorization", $"Bearer {apiKey}");

                response = await _httpClient.SendAsync(request);
            }
            catch (Exception ex)
            {
                string msg = $"[Chutes] Network / send exception:\n  Type : {ex.GetType().Name}\n  Msg  : {ex.Message}\n  Stack: {ex.StackTrace}";
                System.Diagnostics.Debug.WriteLine(msg);
                if (debug) { log.AppendLine(msg); LastDebugOutput = log.ToString(); }
                return null;
            }

            // ── 3. Log status + body ────────────────────────────────────────────
            if (debug)
                log.AppendLine($"[Chutes] HTTP status: {(int)response.StatusCode} ({response.StatusCode})");

            // Read the raw body ONCE and keep it — we may need it for both
            // error reporting and manual parsing.
            string rawBody;
            try { rawBody = await response.Content.ReadAsStringAsync(); }
            catch (Exception ex)
            {
                string msg = $"[Chutes] Failed to read response body: {ex.Message}";
                System.Diagnostics.Debug.WriteLine(msg);
                if (debug) { log.AppendLine(msg); LastDebugOutput = log.ToString(); }
                return null;
            }

            // Log a truncated preview (first 2 000 chars) — enough to see structure
            if (debug)
                log.AppendLine($"[Chutes] Response body (first 2000 chars):\n{rawBody[..Math.Min(2000, rawBody.Length)]}");

            System.Diagnostics.Debug.WriteLine($"[Chutes] Status={response.StatusCode} | Body={rawBody[..Math.Min(500, rawBody.Length)]}");

            // ── 4. Guard on non-success ──────────────────────────────────────────
            if (!response.IsSuccessStatusCode)
            {
                string msg = $"[Chutes] API returned {(int)response.StatusCode}. Body: {rawBody[..Math.Min(500, rawBody.Length)]}";
                System.Diagnostics.Debug.WriteLine(msg);
                if (debug) { log.AppendLine(msg); LastDebugOutput = log.ToString(); }
                return null;
            }

            // ── 5. Deserialize — try flat array first, then paginated envelope ──
            List<ChuteItem> rawData = null;
            string parseMethod = "";

            try
            {
                var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

                if (rawBody.TrimStart().StartsWith('['))
                {
                    // API returned a bare JSON array — original assumption
                    rawData = JsonSerializer.Deserialize<List<ChuteItem>>(rawBody, jsonOptions);
                    parseMethod = "flat-array";
                }
                else
                {
                    // API returned an object — try the paginated envelope
                    var envelope = JsonSerializer.Deserialize<ChutesListResponse>(rawBody, jsonOptions);
                    rawData = envelope?.Results;
                    parseMethod = "paginated-envelope";

                    if (debug && envelope != null)
                        log.AppendLine($"[Chutes] Envelope count field: {envelope.Count}");
                }
            }
            catch (JsonException jex)
            {
                string msg = $"[Chutes] JSON parse error (method={parseMethod}):\n  Msg: {jex.Message}\n  Path: {jex.Path}\n  LineNo: {jex.LineNumber}";
                System.Diagnostics.Debug.WriteLine(msg);
                if (debug) { log.AppendLine(msg); LastDebugOutput = log.ToString(); }
                return null;
            }

            if (debug)
                log.AppendLine($"[Chutes] Parsed via: {parseMethod} → {rawData?.Count ?? 0} items");

            // ── 6. Validate & map ────────────────────────────────────────────────
            if (rawData == null || rawData.Count == 0)
            {
                string msg = "[Chutes] Parsed list is null or empty — using fallback models.";
                System.Diagnostics.Debug.WriteLine(msg);
                if (debug) { log.AppendLine(msg); LastDebugOutput = log.ToString(); }
                return null;
            }

            // Log the first few items so we can see exactly what fields came back
            if (debug)
            {
                log.AppendLine("[Chutes] First 5 raw items:");
                foreach (var item in rawData.Take(5))
                {
                    log.AppendLine($"  name={item.Name} | slug={item.Slug} | uid={item.Uid} | username={item.Username} | template={item.StandardTemplate}");
                    if (item.ExtraFields?.Count > 0)
                        log.AppendLine($"    extra keys: {string.Join(", ", item.ExtraFields.Keys)}");
                }
            }

            // Map to AiModel.  The Id used for chat must match what
            // OpenRouterService builds the subdomain from.
            // Chutes subdomain pattern: https://{username}-{model-slug}.chutes.ai
            // So Id should be "username/slug" which OpenRouterService then converts
            // to "username-slug" for the subdomain.
            var mapped = rawData.Select(c =>
            {
                // Best-effort Id: prefer slug, fall back to name, then uid
                string id = !string.IsNullOrEmpty(c.Slug)  ? c.Slug
                          : !string.IsNullOrEmpty(c.Name)  ? c.Name
                          : c.Uid ?? "unknown";

                // If we have both username and slug, build the full path
                // that OpenRouterService expects (e.g. "unsloth/Llama-3.2-11B-…")
                if (!string.IsNullOrEmpty(c.Username) && !string.IsNullOrEmpty(c.Slug)
                    && !c.Slug.Contains('/'))
                {
                    id = $"{c.Username}/{c.Slug}";
                }

                string displayName = c.Tagline != null
                    ? $"{c.Name} — {c.Tagline}"
                    : c.Name ?? id;

                return new AiModel { Id = id, Name = displayName };
            }).ToList();

            if (debug)
            {
                log.AppendLine($"[Chutes] Mapped {mapped.Count} models successfully.");
                log.AppendLine("[Chutes] First 5 mapped:");
                foreach (var m in mapped.Take(5))
                    log.AppendLine($"  Id={m.Id} | Name={m.Name}");

                LastDebugOutput = log.ToString();
            }

            System.Diagnostics.Debug.WriteLine($"[Chutes] Successfully fetched and mapped {mapped.Count} models");
            return mapped;
        }
    }
}
