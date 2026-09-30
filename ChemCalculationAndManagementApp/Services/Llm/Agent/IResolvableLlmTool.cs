using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// What a proposed action would actually do, worked out against real data before anyone approves
    /// it.
    /// </summary>
    /// <param name="CanApply">
    /// False when the action cannot proceed — an ambiguous name, a missing record, unusable
    /// arguments. The caller must not ask for confirmation in that case; there is nothing to
    /// confirm.
    /// </param>
    /// <param name="Description">
    /// When <see cref="CanApply"/> is true, the resolved change in terms of the record that will be
    /// written. When false, why it cannot be.
    /// </param>
    public sealed record LlmToolPreview(bool CanApply, string Description)
    {
        public static LlmToolPreview Ready(string description) => new(true, description);

        public static LlmToolPreview Blocked(string reason) => new(false, reason);
    }

    /// <summary>
    /// Implemented by write tools that can say what they would do <i>before</i> doing it.
    ///
    /// This exists because of a specific flaw in the confirmation flow. The model supplies a book
    /// <i>name</i>, not an id — asking a 1B–2B model to round-trip an opaque identifier is a good
    /// way to aim a write at the wrong record. So the name has to be resolved against the store
    /// before the write can happen, and that resolution is exactly the step where a name can turn
    /// out to be ambiguous. Without a preview, the confirmation prompt could only echo the model's
    /// own words ("set_book_progress(book=Dune, page=120)"), which describes what the model
    /// <i>said</i> rather than what will <i>change</i> — and an ambiguity would surface only after
    /// the user had already approved it. The write still failed safely, but the user was asked to
    /// authorise something that could never have happened.
    ///
    /// Deliberately a separate interface rather than a member on <see cref="ILlmTool"/>:
    ///
    /// - Read tools have nothing to preview, and a default no-op member on the main contract would
    ///   be a lie in the type for every implementer that does not need it.
    /// - It keeps <see cref="ILlmTool"/> small. That contract is the boundary where a probabilistic
    ///   system meets stored data, so it should carry the minimum, not the union of what every tool
    ///   could conceivably do.
    ///
    /// Implementations must resolve through the <i>same</i> code path as
    /// <see cref="ILlmTool.InvokeAsync"/>. If the preview and the apply can disagree, the preview is
    /// worse than useless: it is a confident description of an action that will not run. This is the
    /// same reasoning that keeps <see cref="ToolSchema"/> shared between the grammar and the parser.
    /// </summary>
    public interface IResolvableLlmTool
    {
        /// <summary>
        /// Works out what <see cref="ILlmTool.InvokeAsync"/> would do, without doing it. Must not
        /// write anything.
        /// </summary>
        Task<LlmToolPreview> PreviewAsync(
            LlmToolInvocation invocation,
            CancellationToken cancellationToken = default);
    }
}
