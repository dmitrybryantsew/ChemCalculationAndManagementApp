using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// A parsed, validated tool call — the only form a tool ever sees.
    ///
    /// Nothing downstream touches raw model output. Even though the local backend constrains
    /// decoding with a GBNF grammar, this type exists because the grammar is not always available:
    /// the cloud path has no grammar, a tool with an unparsable schema gets no constraint, and a
    /// user can disable the local backend at any time. Validation therefore happens on every path,
    /// not just the ones we expect to need it.
    /// </summary>
    public sealed class LlmToolInvocation
    {
        private readonly IReadOnlyDictionary<string, JsonElement> _arguments;

        public LlmToolInvocation(string name, IReadOnlyDictionary<string, JsonElement> arguments)
            : this(name, arguments, null)
        {
        }

        public LlmToolInvocation(
            string name,
            IReadOnlyDictionary<string, JsonElement> arguments,
            string? id)
        {
            Name = name;
            _arguments = arguments;
            Id = id;
        }

        public string Name { get; }

        /// <summary>
        /// The provider's id for this call when it arrived as a native tool-call delta; null on the
        /// text-parsed path, where no provider id exists.
        ///
        /// It has to survive as far as the phrasing round, because the tool result is sent back as a
        /// <c>tool</c> message and the provider matches it by this id. Null is the honest value for a
        /// parsed call, and it is what tells the agent to answer in prose rather than assert a
        /// pairing that does not exist.
        /// </summary>
        public string? Id { get; }

        public IReadOnlyDictionary<string, JsonElement> Arguments => _arguments;

        /// <summary>
        /// The arguments as JSON, rebuilt from <see cref="Arguments"/>.
        ///
        /// Only needed to hand a call back to a provider in its own shape. The agent works with the
        /// dictionary, and the original fragment text is not retained because a fragment is only
        /// valid once joined.
        /// </summary>
        public string ArgumentsJson => JsonSerializer.Serialize(_arguments);

        public string? GetString(string key) =>
            _arguments.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        /// <summary>
        /// Reads an integer, tolerating a numeric string.
        ///
        /// Small models routinely emit <c>"page": "42"</c> where the schema says integer. Rejecting
        /// that would burn a whole extra round trip to correct the model, and the correction is
        /// mechanically obvious — so coerce instead, and let the grammar be the thing that
        /// enforces strictness when it is active.
        /// </summary>
        public int? GetInt(string key)
        {
            if (!_arguments.TryGetValue(key, out var value))
            {
                return null;
            }

            switch (value.ValueKind)
            {
                case JsonValueKind.Number when value.TryGetInt32(out var number):
                    return number;
                case JsonValueKind.String when int.TryParse(
                    value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed):
                    return parsed;
                default:
                    return null;
            }
        }

        public bool? GetBool(string key)
        {
            if (!_arguments.TryGetValue(key, out var value))
            {
                return null;
            }

            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
                _ => null
            };
        }

        /// <summary>Compact rendering for logs and confirmation prompts.</summary>
        public string Describe() =>
            _arguments.Count == 0
                ? Name
                : $"{Name}({string.Join(", ", _arguments.Select(a => $"{a.Key}={Render(a.Value)}"))})";

        private static string Render(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Null => "null",
            _ => value.ToString()
        };
    }
}
