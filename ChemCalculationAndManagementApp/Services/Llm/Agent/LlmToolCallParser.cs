using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// Outcome of reading a tool call out of model output.
    /// </summary>
    public sealed class ToolCallParseResult
    {
        private ToolCallParseResult(LlmToolInvocation? invocation, string? error, string rawText)
        {
            Invocation = invocation;
            Error = error;
            RawText = rawText;
        }

        /// <summary>The validated call, or null when parsing failed or the model declined.</summary>
        public LlmToolInvocation? Invocation { get; }

        /// <summary>Actionable reason when <see cref="Invocation"/> is null and this was an error.</summary>
        public string? Error { get; }

        /// <summary>Exactly what the model produced. Kept for logging — never parsed twice.</summary>
        public string RawText { get; }

        /// <summary>True when the model used the "no tool needed" alternative.</summary>
        public bool IsNoTool => Invocation is null && Error is null;

        public static ToolCallParseResult Parsed(LlmToolInvocation invocation, string rawText) =>
            new(invocation, null, rawText);

        public static ToolCallParseResult NoTool(string rawText) => new(null, null, rawText);

        public static ToolCallParseResult Invalid(string error, string rawText) =>
            new(null, error, rawText);
    }

    /// <summary>
    /// Turns raw model text into a validated <see cref="LlmToolInvocation"/>.
    ///
    /// This is the least glamorous and most load-bearing part of the agent. Constrained decoding
    /// makes a malformed call unlikely, but "unlikely" is not "impossible" — the grammar is absent
    /// on the cloud path, absent when a schema fails to parse, and the user can switch backends
    /// mid-session. Every one of those paths lands here, so the checks are unconditional.
    ///
    /// Validation is done against the tool's own declared schema rather than a hardcoded shape,
    /// which means a tool cannot be added without also being validated.
    /// </summary>
    public static class LlmToolCallParser
    {
        /// <summary>
        /// Parses <paramref name="text"/>, which may be bare JSON or JSON wrapped in prose or a
        /// fenced code block.
        /// </summary>
        /// <param name="text">Model output.</param>
        /// <param name="registry">Tools the call must resolve against.</param>
        public static ToolCallParseResult Parse(string? text, LlmToolRegistry registry)
        {
            if (registry is null)
            {
                throw new ArgumentNullException(nameof(registry));
            }

            var raw = text ?? string.Empty;
            var json = ExtractJsonObject(raw);

            if (json is null)
            {
                return ToolCallParseResult.Invalid(
                    "The response contained no JSON object, so no tool could be identified.", raw);
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                return ToolCallParseResult.Invalid($"Malformed JSON in the tool call: {ex.Message}", raw);
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return ToolCallParseResult.Invalid("The tool call was not a JSON object.", raw);
                }

                if (!root.TryGetProperty("name", out var nameElement)
                    || nameElement.ValueKind != JsonValueKind.String)
                {
                    return ToolCallParseResult.Invalid("The tool call had no \"name\" string.", raw);
                }

                var name = nameElement.GetString() ?? string.Empty;

                if (string.Equals(name, ToolCallGrammar.NoToolName, StringComparison.OrdinalIgnoreCase))
                {
                    return ToolCallParseResult.NoTool(raw);
                }

                var tool = registry.Find(name);
                if (tool is null)
                {
                    // Naming the available tools is what makes this recoverable: the agent feeds
                    // the error back, and the second attempt is a much easier task than the first.
                    var available = string.Join(", ", registry.Tools.Select(t => t.Name));
                    return ToolCallParseResult.Invalid(
                        $"Unknown tool '{name}'. Available tools: {available}.", raw);
                }

                var arguments = ReadArguments(root, out var argumentError);
                if (arguments is null)
                {
                    return ToolCallParseResult.Invalid(argumentError!, raw);
                }

                var schemaError = Validate(tool, arguments);
                if (schemaError is not null)
                {
                    return ToolCallParseResult.Invalid(schemaError, raw);
                }

                return ToolCallParseResult.Parsed(new LlmToolInvocation(tool.Name, arguments), raw);
            }
        }

        /// <summary>
        /// Validates a call that arrived as structured output rather than as text.
        ///
        /// The checks are the same as <see cref="Parse"/>'s on purpose: a native call is <i>not</i>
        /// more trustworthy than a parsed one. <c>tool_choice: "required"</c> makes the provider
        /// produce a call, but unlike the local GBNF grammar it does not constrain the argument
        /// shape, so a schema mismatch is if anything more likely here — the model is picking
        /// argument names with no grammar holding it in line.
        ///
        /// The difference is that a native call carries the provider's id, which is carried through
        /// onto the invocation so the phrasing round can pair the tool result with it.
        /// </summary>
        public static ToolCallParseResult ParseNative(LlmToolCall call, LlmToolRegistry registry)
        {
            if (call is null)
            {
                throw new ArgumentNullException(nameof(call));
            }

            if (registry is null)
            {
                throw new ArgumentNullException(nameof(registry));
            }

            // There is no model output to quote here, so the diagnostic is the call rendered back
            // into the shape it notionally came from. That keeps AgentRun.Diagnostic useful on both
            // paths without a second field.
            var raw = $"{call.Name}({call.ArgumentsJson})";

            if (string.Equals(call.Name, ToolCallGrammar.NoToolName, StringComparison.OrdinalIgnoreCase))
            {
                return ToolCallParseResult.NoTool(raw);
            }

            var tool = registry.Find(call.Name);
            if (tool is null)
            {
                var available = string.Join(", ", registry.Tools.Select(t => t.Name));
                return ToolCallParseResult.Invalid(
                    $"Unknown tool '{call.Name}'. Available tools: {available}.", raw);
            }

            var arguments = ReadBareArguments(call.ArgumentsJson, out var argumentError);
            if (arguments is null)
            {
                return ToolCallParseResult.Invalid(argumentError!, raw);
            }

            var schemaError = Validate(tool, arguments);
            if (schemaError is not null)
            {
                return ToolCallParseResult.Invalid(schemaError, raw);
            }

            // An empty id is treated as absent rather than passed on: the wire layer omits a null id
            // but would happily send "", and the provider would then hunt for a call with id "".
            var id = string.IsNullOrWhiteSpace(call.Id) ? null : call.Id;

            return ToolCallParseResult.Parsed(new LlmToolInvocation(tool.Name, arguments, id), raw);
        }

        /// <summary>
        /// Reads the argument object out of the text-parsed envelope
        /// <c>{"name":…,"arguments":{…}}</c>.
        /// </summary>
        private static Dictionary<string, JsonElement>? ReadArguments(JsonElement root, out string? error)
        {
            error = null;

            if (!root.TryGetProperty("arguments", out var arguments))
            {
                // A call with no arguments is legitimate for a zero-parameter tool, so an absent
                // "arguments" key is treated as empty rather than as a failure.
                return new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            }

            if (arguments.ValueKind != JsonValueKind.Object)
            {
                error = "The tool call's \"arguments\" was not a JSON object.";
                return null;
            }

            return CloneArguments(arguments);
        }

        /// <summary>
        /// Reads a bare argument object — the native path, where the model's argument JSON <i>is</i>
        /// the arguments and there is no <c>{"name":…,"arguments":…}</c> envelope wrapped around it.
        /// </summary>
        private static Dictionary<string, JsonElement>? ReadBareArguments(string? json, out string? error)
        {
            error = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                return new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                // Reachable in practice: a stream cut short mid-arguments leaves the joined fragments
                // as invalid JSON, and the caller needs to be told that rather than shown a crash.
                error = $"Malformed JSON in the tool call arguments: {ex.Message}";
                return null;
            }

            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    error = "The tool call's arguments were not a JSON object.";
                    return null;
                }

                return CloneArguments(root);
            }
        }

        private static Dictionary<string, JsonElement> CloneArguments(JsonElement arguments)
        {
            var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in arguments.EnumerateObject())
            {
                // Clone: the owning JsonDocument is disposed before the caller sees these, and a
                // JsonElement is only valid while its document lives.
                result[property.Name] = property.Value.Clone();
            }

            return result;
        }

        private static string? Validate(ILlmTool tool, IReadOnlyDictionary<string, JsonElement> arguments)
        {
            var properties = ToolSchema.ParseProperties(tool.ParametersJsonSchema);
            if (properties.Count == 0)
            {
                return null;
            }

            var missing = properties
                .Where(p => p.Required)
                .Select(p => p.Name)
                .Where(name => !arguments.ContainsKey(name))
                .ToList();

            if (missing.Count > 0)
            {
                return $"Tool '{tool.Name}' is missing required argument(s): {string.Join(", ", missing)}.";
            }

            foreach (var property in properties)
            {
                if (!arguments.TryGetValue(property.Name, out var value))
                {
                    continue;
                }

                var typeError = ValidateValue(tool.Name, property, value);
                if (typeError is not null)
                {
                    return typeError;
                }
            }

            return null;
        }

        private static string? ValidateValue(
            string toolName,
            ToolSchemaProperty property,
            JsonElement value)
        {
            if (property.EnumValues is { Count: > 0 })
            {
                var text = value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
                if (text is null
                    || !property.EnumValues.Contains(text, StringComparer.OrdinalIgnoreCase))
                {
                    return $"Argument '{property.Name}' of tool '{toolName}' must be one of: "
                         + string.Join(", ", property.EnumValues) + ".";
                }

                return null;
            }

            var ok = property.Type switch
            {
                "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _)
                             || value.ValueKind == JsonValueKind.String
                                && int.TryParse(value.GetString(), out _),
                "number" => value.ValueKind == JsonValueKind.Number
                            || value.ValueKind == JsonValueKind.String
                               && double.TryParse(value.GetString(), out _),
                "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False
                             || value.ValueKind == JsonValueKind.String
                                && bool.TryParse(value.GetString(), out _),
                _ => true // strings accept anything the grammar could produce
            };

            if (ok)
            {
                return null;
            }

            Debug.WriteLine($"[ToolCallParser] Type mismatch on {toolName}.{property.Name} ({value.ValueKind})");
            return $"Argument '{property.Name}' of tool '{toolName}' should be a {property.Type}.";
        }

        /// <summary>
        /// Pulls the first balanced JSON object out of arbitrary text.
        ///
        /// Needed because the cloud path has no grammar and will happily answer with
        /// "Sure! ```json { ... } ```". Brace counting rather than a regex, because a regex cannot
        /// match balanced braces and would truncate on the first nested object.
        /// </summary>
        private static string? ExtractJsonObject(string text)
        {
            var start = text.IndexOf('{');
            if (start < 0)
            {
                return null;
            }

            var depth = 0;
            var inString = false;
            var escaped = false;

            for (var i = start; i < text.Length; i++)
            {
                var c = text[i];

                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (c == '\\')
                    {
                        escaped = true;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }

                    continue;
                }

                switch (c)
                {
                    case '"':
                        inString = true;
                        break;
                    case '{':
                        depth++;
                        break;
                    case '}':
                        depth--;
                        if (depth == 0)
                        {
                            return text.Substring(start, i - start + 1);
                        }

                        break;
                }
            }

            // Unterminated object: hand the fragment on so JsonDocument produces the real error
            // message rather than this method inventing one.
            return text[start..];
        }
    }
}
