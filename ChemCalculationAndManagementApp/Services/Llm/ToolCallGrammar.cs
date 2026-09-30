using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// Builds a GBNF grammar that can only produce a well-formed tool call.
    ///
    /// This is the single highest-leverage piece of the local agent design. A 1B–2B model asked to
    /// emit free-form JSON will occasionally produce a trailing comma, an unquoted key, or a
    /// missing brace — and unlike prose, a broken tool call is not partially useful. Constrained
    /// decoding removes that failure mode structurally: illegal tokens are masked at each step, so
    /// the model only ever chooses *which tool and which values*, never *whether the syntax is
    /// valid*.
    ///
    /// Scope is deliberately narrow — flat objects of primitives, all arguments required. Nested
    /// schemas cost prefill tokens (the dominant latency term on a phone) and optional arguments
    /// give a small model more ways to be wrong.
    /// </summary>
    public static class ToolCallGrammar
    {
        /// <summary>
        /// The tool name that means "none of the above". Emitted as a grammar alternative when
        /// <c>allowNone</c> is set, so the model can decline instead of being forced to invent a
        /// call. <see cref="Agent.LlmToolCallParser"/> recognises it and reports "no call".
        /// </summary>
        public const string NoToolName = "none";

        /// <summary>
        /// GBNF for "call exactly one of these tools with all of its arguments".
        /// Returns null when there is nothing to constrain.
        /// </summary>
        /// <param name="tools">Tools the model may choose from.</param>
        /// <param name="allowNone">
        /// When true, adds a <see cref="NoToolName"/> alternative. Use this for the general chat
        /// path: a grammar that can only emit a call will turn "what is a mole?" into a bogus
        /// database lookup, because the model has no way to answer "no tool needed".
        /// </param>
        public static string? BuildForToolCall(
            IReadOnlyList<LlmToolDefinition> tools,
            bool allowNone = false)
        {
            if (tools is null || tools.Count == 0)
            {
                return null;
            }

            var alternatives = tools.Select((_, i) => $"call-{i}").ToList();
            if (allowNone)
            {
                alternatives.Add("call-none");
            }

            var sb = new StringBuilder();
            sb.AppendLine("# Auto-generated: constrains output to one well-formed tool call.");
            sb.AppendLine("root ::= " + string.Join(" | ", alternatives));
            sb.AppendLine("tool-name ::= " + string.Join(" | ", tools.Select(t => GbnfLiteral(t.Name))));
            sb.AppendLine();

            for (var i = 0; i < tools.Count; i++)
            {
                AppendToolProduction(sb, tools[i], i);
            }

            if (allowNone)
            {
                sb.AppendLine($"call-none ::= {GbnfLiteral($"{{\"name\":\"{NoToolName}\",\"arguments\":{{}}}}")}");
                sb.AppendLine();
            }

            AppendSharedPrimitives(sb);
            return sb.ToString();
        }

        /// <summary>
        /// GBNF for "choose exactly one tool name, no arguments". Cheap first pass when the intent
        /// step only needs to route.
        /// </summary>
        public static string? BuildForToolSelection(IReadOnlyList<LlmToolDefinition> tools)
        {
            if (tools is null || tools.Count == 0)
            {
                return null;
            }

            return "root ::= tool-name\n"
                 + "tool-name ::= "
                 + string.Join(" | ", tools.Select(t => GbnfLiteral(t.Name)))
                 + "\n";
        }

        private static void AppendToolProduction(StringBuilder sb, LlmToolDefinition tool, int index)
        {
            var properties = ToolSchema.ParseProperties(tool.ParametersJsonSchema);

            // The literal prefix and suffix of the JSON object. Written via GbnfLiteral so the
            // embedded quotes are escaped correctly for GBNF.
            var prefix = $"{{\"name\":\"{tool.Name}\",\"arguments\":{{";
            const string suffix = "}}";

            if (properties.Count == 0)
            {
                sb.AppendLine($"call-{index} ::= {GbnfLiteral(prefix)}{GbnfLiteral(suffix)}");
                sb.AppendLine();
                return;
            }

            sb.AppendLine($"call-{index} ::= {GbnfLiteral(prefix)} args-{index} {GbnfLiteral(suffix)}");

            // "key": value pairs, comma-separated. Every declared property is required by the
            // grammar — see ToolSchema.FindOptionalParameters for why that is a deliberate
            // constraint rather than an oversight.
            var pairs = properties
                .Select(p => $"{GbnfLiteral($"\"{p.Name}\":")} {RuleFor(p)}")
                .ToList();

            sb.AppendLine($"args-{index} ::= " + string.Join($" {GbnfLiteral(",")} ", pairs));
            sb.AppendLine();
        }

        private static string RuleFor(ToolSchemaProperty property)
        {
            if (property.EnumValues is { Count: > 0 })
            {
                // An enum value is a JSON *string*, so the grammar has to require the quotes around
                // it. `GbnfLiteral("any")` produces the GBNF literal `"any"`, which matches the bare
                // characters a-n-y — so without this inner pair of quotes the grammar demands
                // `"kind":any`, which is not JSON. A model that follows the grammar faithfully then
                // emits output the parser must reject, and the failure looks like a model problem.
                // The non-enum branch below is correct precisely because `string` emits the quotes.
                //
                // Grouped, because `|` in GBNF binds the entire sequence to its left. Without the
                // parentheses the alternatives escape this parameter and become alternatives for the
                // whole arguments object, so a bare `book` would be a complete arguments object.
                var values = property.EnumValues.Select(v => GbnfLiteral($"\"{v}\""));
                return "(" + string.Join(" | ", values) + ")";
            }

            return property.Type switch
            {
                "integer" => "integer",
                "number" => "number",
                "boolean" => "boolean",
                _ => "string"
            };
        }

        private static void AppendSharedPrimitives(StringBuilder sb)
        {
            sb.AppendLine("integer ::= \"-\"? (\"0\" | [1-9] [0-9]*)");
            sb.AppendLine("number ::= \"-\"? (\"0\" | [1-9] [0-9]*) (\".\" [0-9]+)?");
            sb.AppendLine("boolean ::= \"true\" | \"false\"");
            sb.AppendLine("string ::= \"\\\"\" [^\"\\\\]* \"\\\"\"");
        }

        /// <summary>
        /// Produces a GBNF literal — a double-quoted string with backslash and quote escaped.
        /// GBNF has no other escape requirement, so this is the complete set.
        /// </summary>
        private static string GbnfLiteral(string value) =>
            "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
