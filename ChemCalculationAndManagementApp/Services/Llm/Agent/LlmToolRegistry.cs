using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// The set of tools available to the model, and the translation from tools to the schema the
    /// backend sees.
    ///
    /// The registry is the single place that decides what the model is allowed to attempt, which
    /// makes the tool surface auditable: one list, sorted, no conditional injection at call sites.
    /// </summary>
    public sealed class LlmToolRegistry
    {
        private readonly IReadOnlyDictionary<string, ILlmTool> _tools;

        public LlmToolRegistry(IEnumerable<ILlmTool> tools)
        {
            var list = tools?.ToList() ?? new List<ILlmTool>();

            var duplicates = list
                .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();

            if (duplicates.Count > 0)
            {
                // Ambiguous names would make a model's call unroutable, and the grammar would
                // emit two identical alternatives. Fail loudly at construction, not at call time.
                throw new ArgumentException(
                    $"Duplicate tool names registered: {string.Join(", ", duplicates)}",
                    nameof(tools));
            }

            _tools = list.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

            foreach (var tool in list)
            {
                // The grammar requires every declared property. A tool that declares an optional
                // one will therefore have it forced on the model, which is a silent behavioural
                // difference rather than an error — so surface it here, once, at startup.
                var optional = ToolSchema.FindOptionalParameters(tool.ParametersJsonSchema);
                if (optional.Count > 0)
                {
                    Debug.WriteLine(
                        $"[ToolRegistry] Tool '{tool.Name}' declares optional parameter(s) "
                        + $"[{string.Join(", ", optional)}]. Constrained decoding requires all "
                        + "parameters, so they will always be supplied.");
                }
            }
        }

        public static LlmToolRegistry Empty { get; } = new(Array.Empty<ILlmTool>());

        public IReadOnlyList<ILlmTool> Tools => _tools.Values.ToList();

        public ILlmTool? Find(string? name) =>
            string.IsNullOrWhiteSpace(name) || !_tools.TryGetValue(name, out var tool) ? null : tool;

        /// <summary>
        /// The tool definitions a backend is given. Ordering is stable so that the generated
        /// grammar and the prompt are byte-identical between runs — which matters because an
        /// unchanged prompt is a cacheable prompt.
        /// </summary>
        public IReadOnlyList<LlmToolDefinition> BuildDefinitions() =>
            _tools.Values
                .OrderBy(t => t.Name, StringComparer.Ordinal)
                .Select(t => new LlmToolDefinition
                {
                    Name = t.Name,
                    Description = t.Description,
                    ParametersJsonSchema = t.ParametersJsonSchema
                })
                .ToList();

        /// <summary>
        /// Rough size of the schema block in tokens, for the diagnostics panel.
        ///
        /// Deliberately crude — it is a planning number, not a measurement. The point is to make
        /// the cost visible: at the prefill rates measured on this class of device, 1,000 tokens
        /// of schema is the better part of a minute before the model emits anything.
        /// </summary>
        public int EstimateSchemaTokens() =>
            BuildDefinitions().Sum(d => (d.Name.Length + d.Description.Length + d.ParametersJsonSchema.Length) / 4);
    }
}
