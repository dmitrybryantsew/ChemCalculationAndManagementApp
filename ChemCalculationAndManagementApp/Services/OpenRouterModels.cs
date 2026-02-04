using System.Text.Json.Serialization;
using System.Text.Json;
using System.Collections.Generic;

namespace ChemCalculationAndManagementApp.Services
{
    // --- REQUEST MODELS ---

    /// <summary>
    /// Represents the overall request payload sent to the OpenRouter chat completions endpoint.
    /// </summary>
    public class ChatRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; }

        [JsonPropertyName("messages")]
        public List<ChatApiMessage> Messages { get; set; }

        [JsonPropertyName("max_tokens")]
        public int MaxTokens { get; set; } = 2000; // Default value
    }

    /// <summary>
    /// Represents a single message in the conversation history.
    /// The 'Content' can be a simple string (for text) or a complex object (for vision).
    /// </summary>
    public class ChatApiMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = "user";

        [JsonPropertyName("content")]
        public object Content { get; set; }
    }

    // -- Specialized Content classes for Vision models --

    // FIX: Add these attributes so System.Text.Json knows about the subclasses
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(TextContentPart), typeDiscriminator: "text")]
    [JsonDerivedType(typeof(ImageUrlContentPart), typeDiscriminator: "image_url")]
    /// <summary>
    /// A content part for multi-modal requests (e.g., text and images).
    /// </summary>
    public abstract class VisionContentPart
    {
        // 'type' is handled by the JsonDerivedType attribute now,
        // but we keep the property for compatibility if needed.
        [JsonIgnore]
        public string Type { get; protected set; }
    }

    public class TextContentPart : VisionContentPart
    {
        [JsonPropertyName("text")]
        public string Text { get; set; }

        public TextContentPart(string text)
        {
            Type = "text";
            Text = text;
        }

        // parameterless constructor for deserialization
        public TextContentPart() { Type = "text"; }
    }

    public class ImageUrlContentPart : VisionContentPart
    {
        [JsonPropertyName("image_url")]
        public ImageUrlData ImageUrl { get; set; }

        public ImageUrlContentPart(string url)
        {
            Type = "image_url";
            ImageUrl = new ImageUrlData { Url = url };
        }

        // parameterless constructor for deserialization
        public ImageUrlContentPart() { Type = "image_url"; }
    }

    public class ImageUrlData
    {
        [JsonPropertyName("url")]
        public string Url { get; set; }
    }


    // --- RESPONSE MODELS ---

    /// <summary>
    /// Represents the top-level JSON response from the OpenRouter API.
    /// </summary>
    public class ChatResponse
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("choices")]
        public List<ResponseChoice> Choices { get; set; }
    }

    /// <summary>
    /// Represents one of the possible completions returned by the model.
    /// </summary>
    public class ResponseChoice
    {
        [JsonPropertyName("message")]
        public ResponseMessage Message { get; set; }
    }

    /// <summary>
    /// Contains the actual text content of the AI's reply.
    /// </summary>
    public class ResponseMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; }

        [JsonPropertyName("content")]
        public string Content { get; set; }
    }
}