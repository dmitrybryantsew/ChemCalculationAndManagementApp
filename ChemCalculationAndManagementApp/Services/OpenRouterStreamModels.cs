using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChemCalculationAndManagementApp.Services
{
    /// <summary>
    /// Request model for streaming chat completions.
    /// Adds stream: true parameter to ChatRequest.
    /// </summary>
    public class StreamChatRequest : ChatRequest
    {
        public StreamChatRequest()
        {
            Stream = true;
        }

        [JsonPropertyName("stream")]
        public bool Stream { get; set; }
    }

    // --- STREAMING RESPONSE MODELS ---

    /// <summary>
    /// Represents a single streaming chunk from Server-Sent Events (SSE).
    /// Each chunk contains partial content as it's generated.
    /// Format: data: {"id":"...","object":"chat.completion.chunk",...}
    /// </summary>
    public class StreamChunk
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("object")]
        public string Object { get; set; } = "chat.completion.chunk";

        [JsonPropertyName("created")]
        public long Created { get; set; }

        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("choices")]
        public List<StreamChoice> Choices { get; set; } = new List<StreamChoice>();

        /// <summary>
        /// Check if this is the final chunk (stream completion marker)
        /// </summary>
        public bool IsDone => Choices.Count > 0 && Choices[0].FinishReason != null;
    }

    /// <summary>
    /// Represents a choice in a streaming chunk.
    /// </summary>
    public class StreamChoice
    {
        [JsonPropertyName("index")]
        public int Index { get; set; }

        [JsonPropertyName("delta")]
        public StreamDelta Delta { get; set; } = new StreamDelta();

        [JsonPropertyName("finish_reason")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? FinishReason { get; set; }

        /// <summary>
        /// Check if this chunk contains content delta
        /// </summary>
        public bool HasContent => !string.IsNullOrEmpty(Delta?.Content);

        /// <summary>
        /// Check if this is the final chunk
        /// </summary>
        public bool IsFinal => FinishReason != null;
    }

    /// <summary>
    /// Represents incremental updates in a streaming chunk.
    /// Content is delivered token by token in this field.
    /// </summary>
    public class StreamDelta
    {
        [JsonPropertyName("role")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Role { get; set; }

        [JsonPropertyName("content")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Content { get; set; }

        /// <summary>
        /// Tool-call fragments in this delta.
        ///
        /// The provider streams a tool call as a run of these rather than as one object: the first
        /// fragment for a given index carries the id and the function name, and every later one
        /// carries only more of the argument JSON. Concatenate per index before parsing — a single
        /// fragment is almost never valid JSON.
        /// </summary>
        [JsonPropertyName("tool_calls")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<ChatApiToolCall>? ToolCalls { get; set; }

        /// <summary>
        /// Check if this delta has any content
        /// </summary>
        public bool HasContent => !string.IsNullOrEmpty(Content);

        /// <summary>Check if this delta carries tool-call fragments.</summary>
        public bool HasToolCalls => ToolCalls is { Count: > 0 };
    }

    /// <summary>
    /// Result type for streaming operations.
    /// Either contains a content chunk or indicates completion.
    /// </summary>
    public class StreamResult
    {
        /// <summary>
        /// Content delta for this chunk (partial text)
        /// </summary>
        public string? Content { get; set; }

        /// <summary>
        /// Whether the stream is complete
        /// </summary>
        public bool IsComplete { get; set; }

        /// <summary>
        /// Finish reason when stream is complete (e.g., "stop", "length")
        /// </summary>
        public string? FinishReason { get; set; }

        /// <summary>
        /// Error message if streaming failed
        /// </summary>
        public string? Error { get; set; }

        /// <summary>
        /// One tool-call fragment, when the model is building a tool call instead of prose.
        ///
        /// Fragments are keyed by <see cref="ChatApiToolCall.Index"/> and must be concatenated by
        /// the caller; this layer is transport, not assembly. Reassembly belongs to the adapter,
        /// because only it knows what a completed call looks like.
        /// </summary>
        public ChatApiToolCall? ToolCallDelta { get; set; }

        /// <summary>
        /// Create a tool-call fragment result.
        /// </summary>
        public static StreamResult ToolCallFragment(ChatApiToolCall fragment)
        {
            return new StreamResult
            {
                ToolCallDelta = fragment,
                IsComplete = false
            };
        }

        /// <summary>
        /// Create a content result
        /// </summary>
        public static StreamResult ContentChunk(string content)
        {
            return new StreamResult
            {
                Content = content,
                IsComplete = false
            };
        }

        /// <summary>
        /// Create a completion result
        /// </summary>
        public static StreamResult Complete(string finishReason = "stop")
        {
            return new StreamResult
            {
                IsComplete = true,
                FinishReason = finishReason
            };
        }

        /// <summary>
        /// Create an error result
        /// </summary>
        public static StreamResult CreateError(string error)
        {
            return new StreamResult
            {
                IsComplete = true,
                Error = error
            };
        }
    }

    /// <summary>
    /// SSE parsing utilities for handling Server-Sent Events.
    /// </summary>
    public static class SseParser
    {
        /// <summary>
        /// Parses an SSE line and extracts the JSON data.
        /// Returns null if line is empty or is [DONE] marker.
        /// </summary>
        public static string? ParseSseLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return null;

            // Remove "data: " prefix
            if (line.StartsWith("data: "))
            {
                var data = line.Substring(6);
                // Check for [DONE] marker
                if (data == "[DONE]")
                    return null;
                return data;
            }

            return null;
        }

        /// <summary>
        /// Attempts to deserialize an SSE line into a StreamChunk.
        /// Returns null if parsing fails or line is [DONE].
        /// </summary>
        public static StreamChunk? TryParseChunk(string line)
        {
            var jsonData = ParseSseLine(line);
            if (jsonData == null)
                return null;

            try
            {
                return JsonSerializer.Deserialize<StreamChunk>(jsonData);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Extracts the content delta from a stream chunk if available.
        /// Returns null if no content in this chunk.
        /// </summary>
        public static string? ExtractContent(StreamChunk chunk)
        {
            return chunk?.Choices?.Count > 0
                ? chunk.Choices[0].Delta?.Content
                : null;
        }

        /// <summary>
        /// Extracts tool-call fragments from a stream chunk, or null if this chunk carries none.
        ///
        /// Returned as-is: the fragments still have to be concatenated per index. Doing that here
        /// would need state in what is otherwise a pure parsing helper.
        /// </summary>
        public static List<ChatApiToolCall>? ExtractToolCalls(StreamChunk chunk)
        {
            var fragments = chunk?.Choices?.Count > 0
                ? chunk.Choices[0].Delta?.ToolCalls
                : null;

            return fragments is { Count: > 0 } ? fragments : null;
        }

        /// <summary>
        /// Extracts the finish reason from a stream chunk if this is the final chunk.
        /// Returns null if stream is not complete.
        /// </summary>
        public static string? ExtractFinishReason(StreamChunk chunk)
        {
            return chunk?.Choices?.Count > 0 && chunk.Choices[0].IsFinal
                ? chunk.Choices[0].FinishReason
                : null;
        }

        /// <summary>
        /// Checks if a line is the SSE [DONE] marker
        /// </summary>
        public static bool IsDoneMarker(string line)
        {
            var trimmed = line.Trim();
            return trimmed == "data: [DONE]" || trimmed == "[DONE]";
        }
    }
}
