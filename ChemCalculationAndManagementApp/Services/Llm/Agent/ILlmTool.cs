using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// Something the model can ask the app to do.
    ///
    /// Tools are the boundary where a probabilistic system meets deterministic code. Everything
    /// behind this interface must be ordinary, testable C#: the model chooses <i>which</i> tool and
    /// <i>which</i> values, and never gets to improvise the logic. That split is what keeps a
    /// 1B–2B model useful — it is good at intent and bad at arithmetic, so it is given intent and
    /// nothing else.
    /// </summary>
    public interface ILlmTool
    {
        /// <summary>
        /// Stable identifier the model emits. Keep it short and snake_case: every character is
        /// re-sent in the schema on every turn, and prefill is the bottleneck on a phone.
        /// </summary>
        string Name { get; }

        /// <summary>One sentence. This is prompt text, so it is a latency cost, not free prose.</summary>
        string Description { get; }

        /// <summary>
        /// JSON Schema for the arguments object. Flat primitives only — see <see cref="ToolSchema"/>.
        /// </summary>
        string ParametersJsonSchema { get; }

        /// <summary>
        /// True when calling the tool changes stored data.
        ///
        /// Read tools run automatically; write tools are returned to the caller as a proposal and
        /// are only applied after a human confirms. A small quantized model misreading a book title
        /// is an annoyance, but the same model misreading it on a write is data loss — and the
        /// failure rate of small models is high enough that "it usually gets it right" is not a
        /// sound basis for letting it write to someone's records unattended.
        /// </summary>
        bool RequiresConfirmation { get; }

        Task<LlmToolResult> InvokeAsync(
            LlmToolInvocation invocation,
            CancellationToken cancellationToken = default);
    }
}
