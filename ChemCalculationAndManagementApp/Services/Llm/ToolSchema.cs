using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;

namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// One declared parameter of a tool.
    /// </summary>
    /// <param name="Name">Argument key as it appears in the JSON object.</param>
    /// <param name="Type">JSON Schema primitive: "string", "integer", "number", "boolean".</param>
    /// <param name="Required">Whether the schema lists it in <c>required</c>.</param>
    /// <param name="EnumValues">Allowed values, when the schema constrains them.</param>
    /// <param name="Description">
    /// Human-readable hint. Not part of validation — it exists because the local backend has no
    /// native tool-calling channel and must render the schema into the prompt, and a parameter
    /// named <c>kind</c> is unusable to a model without a sentence saying what the kinds are.
    /// </param>
    public sealed record ToolSchemaProperty(
        string Name,
        string Type,
        bool Required,
        IReadOnlyList<string>? EnumValues,
        string? Description = null);

    /// <summary>
    /// Reads the small subset of JSON Schema this app actually uses.
    ///
    /// Two consumers depend on this and must agree: <see cref="ToolCallGrammar"/> turns the schema
    /// into a GBNF grammar that constrains decoding, and the agent's call parser validates the
    /// model's output against it. If they disagreed, a call could pass one check and fail the
    /// other — the worst kind of bug to debug, because the model looks like it is misbehaving.
    ///
    /// The supported subset is deliberately narrow: a flat object of primitives, optionally
    /// constrained by <c>enum</c>. Nested objects and arrays are not supported and are reported
    /// rather than silently ignored.
    /// </summary>
    public static class ToolSchema
    {
        /// <summary>Types the grammar builder can constrain.</summary>
        private static readonly HashSet<string> SupportedTypes =
            new(StringComparer.OrdinalIgnoreCase) { "string", "integer", "number", "boolean" };

        public static IReadOnlyList<ToolSchemaProperty> ParseProperties(string? jsonSchema)
        {
            var required = ParseRequiredNames(jsonSchema);
            var document = TryParse(jsonSchema, out var error);
            if (document is null)
            {
                if (error is not null)
                {
                    Debug.WriteLine($"[ToolSchema] Unparsable schema; parameters left unconstrained: {error}");
                }

                return Array.Empty<ToolSchemaProperty>();
            }

            using (document)
            {
                if (!document.RootElement.TryGetProperty("properties", out var properties)
                    || properties.ValueKind != JsonValueKind.Object)
                {
                    return Array.Empty<ToolSchemaProperty>();
                }

                var result = new List<ToolSchemaProperty>();
                foreach (var property in properties.EnumerateObject())
                {
                    var type = ReadType(property.Value);
                    if (!SupportedTypes.Contains(type))
                    {
                        Debug.WriteLine(
                            $"[ToolSchema] Parameter '{property.Name}' has unsupported type '{type}'. "
                            + "Only flat primitives are supported; it will be treated as a string.");
                        type = "string";
                    }

                    result.Add(new ToolSchemaProperty(
                        property.Name,
                        type.ToLowerInvariant(),
                        required.Contains(property.Name),
                        ReadEnum(property.Value),
                        ReadDescription(property.Value)));
                }

                return result;
            }
        }

        public static IReadOnlyList<string> ParseRequiredNames(string? jsonSchema)
        {
            var document = TryParse(jsonSchema, out _);
            if (document is null)
            {
                return Array.Empty<string>();
            }

            using (document)
            {
                if (!document.RootElement.TryGetProperty("required", out var required)
                    || required.ValueKind != JsonValueKind.Array)
                {
                    return Array.Empty<string>();
                }

                return required.EnumerateArray()
                    .Where(v => v.ValueKind == JsonValueKind.String)
                    .Select(v => v.GetString()!)
                    .ToList();
            }
        }

        /// <summary>
        /// Parameters the grammar cannot express. The grammar requires every declared property, so
        /// an optional parameter would be forced on the model — the tool must either make it
        /// required or the caller must accept it always being supplied.
        ///
        /// The registry calls this at construction so the problem surfaces at startup rather than
        /// as a mysterious extra argument at runtime.
        /// </summary>
        public static IReadOnlyList<string> FindOptionalParameters(string? jsonSchema) =>
            ParseProperties(jsonSchema)
                .Where(p => !p.Required)
                .Select(p => p.Name)
                .ToList();

        private static JsonDocument? TryParse(string? jsonSchema, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(jsonSchema))
            {
                return null;
            }

            try
            {
                return JsonDocument.Parse(jsonSchema);
            }
            catch (JsonException ex)
            {
                error = ex.Message;
                return null;
            }
        }

        private static string ReadType(JsonElement property) =>
            property.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                ? type.GetString() ?? "string"
                : "string";

        private static IReadOnlyList<string>? ReadEnum(JsonElement property)
        {
            if (!property.TryGetProperty("enum", out var enumElement)
                || enumElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var values = enumElement.EnumerateArray()
                .Where(v => v.ValueKind == JsonValueKind.String)
                .Select(v => v.GetString()!)
                .ToList();

            return values.Count > 0 ? values : null;
        }

        private static string? ReadDescription(JsonElement property) =>
            property.TryGetProperty("description", out var description)
            && description.ValueKind == JsonValueKind.String
                ? description.GetString()
                : null;
    }
}
