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
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("messages")]
        public List<ChatApiMessage> Messages { get; set; } = new();

        [JsonPropertyName("max_tokens")]
        public int MaxTokens { get; set; } = 2000; // Default value

        /// <summary>
        /// Sampling temperature. Null means "leave it to the provider", which is what every
        /// pre-existing caller does — the chat path has never set it.
        /// </summary>
        [JsonPropertyName("temperature")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public float? Temperature { get; set; }

        /// <summary>
        /// Tools the model may call. Null everywhere on the existing paths, and omitted from the
        /// payload when null — so a request built without tools serializes byte-for-byte as it did
        /// before this was added.
        /// </summary>
        [JsonPropertyName("tools")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ChatTool>? Tools { get; set; }

        /// <summary>
        /// <c>"auto"</c>, <c>"none"</c> or <c>"required"</c>. <c>"required"</c> is what
        /// <c>LlmChatRequest.ForceToolCall</c> maps to here: the provider's counterpart to the
        /// local GBNF grammar, but weaker — it demands that a call be made without constraining the
        /// shape of the arguments, so the call still has to be validated on arrival.
        /// </summary>
        [JsonPropertyName("tool_choice")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ToolChoice { get; set; }
    }

    /// <summary>
    /// A tool offered to the model, in the OpenAI wire shape:
    /// <c>{"type":"function","function":{"name":…,"description":…,"parameters":{…}}}</c>.
    /// </summary>
    public class ChatTool
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "function";

        [JsonPropertyName("function")]
        public ChatToolFunction Function { get; set; } = new();
    }

    /// <summary>The function half of a <see cref="ChatTool"/>.</summary>
    public class ChatToolFunction
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("description")]
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// JSON Schema for the arguments object.
        ///
        /// Typed as <see cref="JsonElement"/> rather than <c>string</c> deliberately: the schema
        /// arrives from <c>LlmToolDefinition.ParametersJsonSchema</c> as text, but the wire format
        /// wants a JSON <i>object</i> here. Serializing the string would emit
        /// <c>"parameters":"{…}"</c> and the provider rejects that.
        /// </summary>
        [JsonPropertyName("parameters")]
        public JsonElement Parameters { get; set; }
    }

    /// <summary>
    /// A tool call on the wire.
    ///
    /// The same type serves two purposes, which is why every member is nullable:
    /// in a request it is an assistant message's completed call, while in a streaming response it
    /// is a <i>fragment</i> — <c>Function.Arguments</c> arrives as a run of partial JSON strings
    /// that must be concatenated per <see cref="Index"/>, and only the first fragment carries the
    /// id and name. A fragment on its own is not valid JSON and must not be parsed as such.
    /// </summary>
    public class ChatApiToolCall
    {
        /// <summary>Position in the call list. Present in streaming fragments only.</summary>
        [JsonPropertyName("index")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Index { get; set; }

        [JsonPropertyName("id")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Id { get; set; }

        [JsonPropertyName("type")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Type { get; set; }

        [JsonPropertyName("function")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ChatApiToolCallFunction? Function { get; set; }
    }

    /// <summary>The function half of a <see cref="ChatApiToolCall"/> or of a stream fragment.</summary>
    public class ChatApiToolCallFunction
    {
        [JsonPropertyName("name")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Name { get; set; }

        /// <summary>Argument JSON. A fragment of it, while streaming.</summary>
        [JsonPropertyName("arguments")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Arguments { get; set; }
    }

    /// <summary>
    /// Represents a single message in the conversation history.
    /// The 'Content' can be a simple string (for text) or a complex object (for vision).
    /// Using JsonDocument for flexible content serialization without ArgumentException.
    /// </summary>
    public class ChatApiMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = "user";

        [JsonPropertyName("content")]
        [JsonConverter(typeof(ChatMessageContentConverter))]
        public object Content { get; set; } = string.Empty;

        /// <summary>
        /// Set on an assistant message that requested tool calls, so the provider can match the
        /// tool results that follow. Omitted when null, which keeps every existing message
        /// unchanged on the wire.
        /// </summary>
        [JsonPropertyName("tool_calls")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ChatApiToolCall>? ToolCalls { get; set; }

        /// <summary>
        /// Set on a tool message: the id of the call it answers.
        ///
        /// Null when the call was derived from the model's text and therefore has no provider id —
        /// see <c>LlmMessage.ToolCallId</c>. Never a tool name: the provider rejects an
        /// unrecognised id with a 400.
        /// </summary>
        [JsonPropertyName("tool_call_id")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ToolCallId { get; set; }
    }

    /// <summary>
    /// Custom JSON converter for ChatApiMessage.Content that handles both string and complex content.
    /// This prevents ArgumentException when serializing object-typed Content property.
    /// </summary>
    public class ChatMessageContentConverter : JsonConverter<object>
    {
        public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            // For deserialization, handle both string and array/object
            if (reader.TokenType == JsonTokenType.String)
            {
                return reader.GetString() ?? string.Empty;
            }
            else if (reader.TokenType == JsonTokenType.StartArray)
            {
                return JsonSerializer.Deserialize<List<VisionContentPart>>(ref reader, options) ?? new List<VisionContentPart>();
            }
            else if (reader.TokenType == JsonTokenType.StartObject)
            {
                return JsonSerializer.Deserialize<JsonDocument>(ref reader, options) ?? JsonDocument.Parse("{}");
            }

            return string.Empty;
        }

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
            }
            else if (value is string str)
            {
                writer.WriteStringValue(str);
            }
            else if (value is List<VisionContentPart> parts)
            {
                JsonSerializer.Serialize(writer, parts, options);
            }
            else if (value is JsonDocument doc)
            {
                JsonSerializer.Serialize(writer, doc, options);
            }
            else
            {
                // Fallback: serialize as JSON
                JsonSerializer.Serialize(writer, value, options);
            }
        }
    }

    // -- Specialized Content classes for Vision models --

    // FIX: Add these attributes so System.Text.Json knows about the subclasses
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TextContentPart), typeDiscriminator: "text")]
[JsonDerivedType(typeof(ImageUrlContentPart), typeDiscriminator: "image_url")]
[JsonDerivedType(typeof(InputAudioContentPart), typeDiscriminator: "input_audio")]
    /// <summary>
    /// A content part for multi-modal requests (e.g., text and images).
    /// </summary>
    public abstract class VisionContentPart
    {
        // 'type' is handled by the JsonDerivedType attribute now,
        // but we keep the property for compatibility if needed.
        [JsonIgnore]
        public string Type { get; protected set; } = string.Empty;
    }

    public class TextContentPart : VisionContentPart
    {
        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;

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
        public ImageUrlData ImageUrl { get; set; } = new();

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
        public string Url { get; set; } = string.Empty;
    }

    public class InputAudioContentPart : VisionContentPart
    {
        [JsonPropertyName("input_audio")]
        public InputAudioData InputAudio { get; set; } = new();

        public InputAudioContentPart(string base64Audio, string format)
        {
            Type = "input_audio";
            InputAudio = new InputAudioData
            {
                Data = base64Audio,
                Format = format
            };
        }

        public InputAudioContentPart()
        {
            Type = "input_audio";
        }
    }

    public class InputAudioData
    {
        [JsonPropertyName("data")]
        public string Data { get; set; } = string.Empty;

        [JsonPropertyName("format")]
        public string Format { get; set; } = "wav";
    }


    // --- RESPONSE MODELS ---

    /// <summary>
    /// Represents the top-level JSON response from the OpenRouter API.
    /// </summary>
    public class ChatResponse
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("choices")]
        public List<ResponseChoice> Choices { get; set; } = new();
    }

    /// <summary>
    /// Represents one of the possible completions returned by the model.
    /// </summary>
    public class ResponseChoice
    {
        [JsonPropertyName("message")]
        public ResponseMessage Message { get; set; } = new();
    }

    /// <summary>
    /// Contains the actual text content of the AI's reply.
    /// </summary>
    public class ResponseMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;
    }
}
