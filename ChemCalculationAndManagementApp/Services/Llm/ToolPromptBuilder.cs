using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// Renders tool definitions into prompt text.
    ///
    /// This is needed because the local backend has no native tool-calling channel. The grammar can
    /// constrain the model to emit a well-formed call, but a grammar cannot tell the model *what the
    /// tools are* — without this block the model is forced to name a tool it has never heard of and
    /// is reduced to guessing from the user's wording.
    ///
    /// Which is also why the output is deliberately terse. This text is prepended to every
    /// tool-enabled turn and is re-read on every prefill, and prefill is the dominant latency term
    /// on a phone. A wordy catalogue is paid for in seconds of spinner, so the format packs the
    /// tool name, its parameters and a one-line purpose into as few tokens as possible, and the
    /// long-form explanation stays in the description shown to humans in Settings.
    ///
    /// <b>Lives in the backend layer, not the agent layer, on purpose.</b> Turning tool
    /// definitions into prompt text is a wire-format concern that belongs with
    /// <see cref="LocalLlamaService"/>, which consumes it. The agent layer sits above the backend
    /// and must not be depended on by it — an earlier draft had this file under <c>Agent/</c>,
    /// which does not even resolve from the backend's namespace.
    /// </summary>
    public static class ToolPromptBuilder
    {
        /// <summary>
        /// Builds the tool catalogue block, or an empty string when there are no tools.
        /// </summary>
        public static string BuildToolInstructions(IReadOnlyList<LlmToolDefinition> tools)
        {
            if (tools is null || tools.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            sb.AppendLine("You can call one tool. Reply with a single JSON object and nothing else:");
            sb.AppendLine("{\"name\":\"<tool>\",\"arguments\":{...}}");
            sb.AppendLine();
            sb.AppendLine("Tools:");

            foreach (var tool in tools)
            {
                sb.Append("- ").Append(tool.Name).Append('(');

                var properties = ToolSchema.ParseProperties(tool.ParametersJsonSchema);
                sb.Append(string.Join(", ", properties.Select(RenderParameter)));

                sb.Append("): ").AppendLine(tool.Description.Trim());
            }

            sb.AppendLine();
            sb.Append("If none of the tools apply, use {\"name\":\"")
              .Append(ToolCallGrammar.NoToolName)
              .AppendLine("\",\"arguments\":{}}.");

            return sb.ToString();
        }

        /// <summary>
        /// <c>name: type</c>, with enum values inlined — they are the single most useful piece of
        /// information for a small model, because they turn an open-ended string into a choice.
        /// </summary>
        private static string RenderParameter(ToolSchemaProperty property)
        {
            var type = property.EnumValues is { Count: > 0 }
                ? string.Join("|", property.EnumValues)
                : property.Type;

            var optional = property.Required ? string.Empty : "?";

            // Parameter descriptions are included when short, because a well-named parameter plus a
            // few words of hint measurably reduces wrong-value calls — but they are capped, since
            // this text is paid for on every turn.
            var hint = string.IsNullOrWhiteSpace(property.Description)
                ? string.Empty
                : $" ({Truncate(property.Description!, 60)})";

            return $"{property.Name}{optional}: {type}{hint}";
        }

        private static string Truncate(string value, int maxLength)
        {
            var single = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return single.Length <= maxLength ? single : single[..maxLength].TrimEnd() + "…";
        }
    }
}
