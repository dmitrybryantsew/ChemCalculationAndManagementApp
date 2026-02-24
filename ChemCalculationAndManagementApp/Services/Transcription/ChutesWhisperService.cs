using System.Text;
using System.Text.Json;

namespace ChemCalculationAndManagementApp.Services.Transcription
{
    /// <summary>
    /// Chutes Whisper API transcription service (primary service)
    /// </summary>
    public class ChutesWhisperService : ITranscriptionService
    {
        private readonly HttpClient _httpClient;
        private readonly ISettingsService _settingsService;
        private const string ApiUrl = "https://chutes-whisper-large-v3.chutes.ai/transcribe";

        public ChutesWhisperService(HttpClient httpClient, ISettingsService settingsService)
        {
            _httpClient = httpClient;
            _settingsService = settingsService;
        }

        public async Task<string> TranscribeAsync(byte[] audioData, string language, CancellationToken cancellationToken = default)
        {
            var apiKey = _settingsService.ChutesApiKey;
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("Chutes API key is not configured. Please set it in Settings.");
            }

            var audioBase64 = Convert.ToBase64String(audioData);
            var payload = new
            {
                audio_b64 = audioBase64,
                language = language,
                task = "transcribe"
            };

            var jsonPayload = JsonSerializer.Serialize(payload);
            var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var response = await _httpClient.PostAsync(ApiUrl, content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new HttpRequestException($"API Error {response.StatusCode}: {errorContent}");
            }

            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);
            return ParseResponse(responseContent);
        }

        private string ParseResponse(string jsonResponse)
        {
            try
            {
                using var jsonDoc = JsonDocument.Parse(jsonResponse);
                var root = jsonDoc.RootElement;

                if (root.ValueKind == JsonValueKind.Array)
                {
                    var parts = new List<string>();
                    foreach (var item in root.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("text", out var textProp))
                        {
                            parts.Add(textProp.GetString()?.Trim() ?? string.Empty);
                        }
                        else if (item.ValueKind == JsonValueKind.String)
                        {
                            parts.Add(item.GetString()?.Trim() ?? string.Empty);
                        }
                    }
                    return string.Join(" ", parts).Trim();
                }

                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("text", out var textProperty))
                    {
                        return textProperty.GetString()?.Trim() ?? string.Empty;
                    }
                    return root.ToString();
                }

                if (root.ValueKind == JsonValueKind.String)
                {
                    return root.GetString()?.Trim() ?? string.Empty;
                }

                return string.Empty;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Transcription] Parse error: {ex.Message}");
                return jsonResponse;
            }
        }
    }
}
