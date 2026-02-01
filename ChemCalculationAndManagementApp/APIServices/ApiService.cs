// Services/ApiService.cs
using System.Net.Http.Json;
using System.Text.Json;
using System.Diagnostics;

namespace ChemCalculationAndManagementApp.Services
{
    // C# records to represent the JSON data structure
    public record AnalysisRequest(string image_data, string prompt, string model);
    public record AnalysisResponse(string analysis, object metadata);

    public class ApiService
    {
        private readonly HttpClient _httpClient;
        private readonly string _model = "google/gemma-3-27b-it:free"; // Or whatever model you use

        // The HttpClient is injected by the dependency injection system
        public ApiService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<AnalysisResponse> AnalyzeImageAsync(string imagePath, string prompt)
        {
            if (!File.Exists(imagePath))
            {
                Debug.WriteLine($"Error: Image file not found at {imagePath}");
                return null;
            }

            try
            {
                // 1. Read image bytes and convert to Base64
                byte[] imageBytes = await File.ReadAllBytesAsync(imagePath);
                string base64Image = Convert.ToBase64String(imageBytes);

                // 2. Determine MIME type and format the data URI
                string extension = Path.GetExtension(imagePath).ToLowerInvariant();
                string mimeType = extension switch
                {
                    ".png" => "image/png",
                    ".gif" => "image/gif",
                    ".bmp" => "image/bmp",
                    _ => "image/jpeg" // Default for .jpg, .jpeg, etc.
                };
                string imageDataUri = $"data:{mimeType};base64,{base64Image}";

                // 3. Create the request payload
                var requestPayload = new AnalysisRequest(imageDataUri, prompt, _model);

                // 4. Send the POST request
                HttpResponseMessage response = await _httpClient.PostAsJsonAsync("analyze-image-upload", requestPayload);

                // 5. Handle the response
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<AnalysisResponse>();
                }
                else
                {
                    string errorContent = await response.Content.ReadAsStringAsync();
                    Debug.WriteLine($"API Error: {response.StatusCode} - {errorContent}");
                    return null;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Unexpected error in ApiService: {ex.Message}");
                return null;
            }
        }
    }
}