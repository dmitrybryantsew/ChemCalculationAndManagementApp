using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChemCalculationAndManagementApp.Services.Transcription
{
    /// <summary>
    /// Experimental transcription through an OpenAI-compatible multimodal chat model.
    /// </summary>
    public class OpenAiProxyMultimodalTranscriptionService : ITranscriptionService
    {
        private readonly HttpClient _httpClient;
        private readonly ISettingsService _settingsService;

        public OpenAiProxyMultimodalTranscriptionService(HttpClient httpClient, ISettingsService settingsService)
        {
            _httpClient = httpClient;
            _settingsService = settingsService;
        }

        public async Task<string> TranscribeAsync(byte[] audioData, string language, CancellationToken cancellationToken = default)
        {
            if (audioData == null || audioData.Length == 0)
            {
                throw new InvalidOperationException("No audio data available for transcription.");
            }

            var apiKey = _settingsService.OpenAiProxyApiKey?.Trim();
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("OpenAI/NIM proxy API key is not configured. Please set it in Settings.");
            }

            var model = _settingsService.TranscriptionMultimodalModel?.Trim();
            if (string.IsNullOrWhiteSpace(model))
            {
                throw new InvalidOperationException("Multimodal transcription model is not configured. Please set it in Settings.");
            }

            var prompt = BuildPrompt(language);
            var audioBase64 = Convert.ToBase64String(audioData);
            var payload = new ChatRequest
            {
                Model = model,
                MaxTokens = 2000,
                Messages =
                [
                    new ChatApiMessage
                    {
                        Role = "user",
                        Content = new List<VisionContentPart>
                        {
                            new TextContentPart(prompt),
                            new InputAudioContentPart(audioBase64, "wav")
                        }
                    }
                ]
            };

            var serializerOptions = new JsonSerializerOptions
            {
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            };
            var jsonPayload = JsonSerializer.Serialize(payload, serializerOptions);
            using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

            _httpClient.DefaultRequestHeaders.Clear();
            _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {apiKey}");

            var url = OpenAiProxyEndpoint.BuildUrl(_settingsService.OpenAiProxyBaseUrl, "chat/completions");
            var response = await _httpClient.PostAsync(url, content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new HttpRequestException($"Proxy multimodal transcription error {response.StatusCode}: {errorContent}");
            }

            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);
            return ParseResponse(responseContent);
        }

        private static string BuildPrompt(string language)
        {
            var normalizedLanguage = string.IsNullOrWhiteSpace(language) ? "auto" : language.Trim();
            return
                $"Transcribe the attached audio into plain text. Language hint: {normalizedLanguage}. " +
                "Return only the transcription. Do not summarize, translate, explain, add timestamps, or wrap the text in quotes.";
        }

        private static string ParseResponse(string jsonResponse)
        {
            try
            {
                using var jsonDoc = JsonDocument.Parse(jsonResponse);
                var root = jsonDoc.RootElement;

                if (root.TryGetProperty("choices", out var choices) &&
                    choices.ValueKind == JsonValueKind.Array &&
                    choices.GetArrayLength() > 0)
                {
                    var first = choices[0];
                    if (first.TryGetProperty("message", out var message) &&
                        message.TryGetProperty("content", out var content))
                    {
                        if (content.ValueKind == JsonValueKind.String)
                        {
                            return content.GetString()?.Trim() ?? string.Empty;
                        }

                        return content.ToString().Trim();
                    }
                }

                if (root.TryGetProperty("text", out var text))
                {
                    return text.GetString()?.Trim() ?? string.Empty;
                }

                return root.ToString();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ProxyMultimodalTranscription] Parse error: {ex.Message}");
                return jsonResponse;
            }
        }
    }
}
