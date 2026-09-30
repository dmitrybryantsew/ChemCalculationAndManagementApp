using ChemCalculationAndManagementApp.Services.Llm;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// The tuning overrides are process-wide static state, so this collection is declared
    /// non-parallel: a test that sets a value must not overlap one that reads it, and a leaked
    /// override would silently change what a later test measures.
    /// </summary>
    [CollectionDefinition(LlmRuntimeTuningTests.CollectionName, DisableParallelization = true)]
    public sealed class LlmRuntimeTuningCollection
    {
    }

    /// <summary>
    /// Pins the property the whole A/B rests on: <b>unset means the build's own value</b>.
    ///
    /// These overrides exist so one build can measure grammar-optimization modes and thread counts
    /// without being rebuilt. That is only safe if a process that sets nothing behaves exactly as it
    /// did before the overrides existed — otherwise the instrument changes the thing it measures.
    /// </summary>
    [Collection(LlmRuntimeTuningTests.CollectionName)]
    public class LlmRuntimeTuningTests : IDisposable
    {
        public const string CollectionName = "LlmRuntimeTuning";

        public LlmRuntimeTuningTests() => LlmRuntimeTuning.Reset();

        public void Dispose() => LlmRuntimeTuning.Reset();

        [Fact]
        public void NothingIsOverriddenUntilSomethingAsks()
        {
            LlmRuntimeTuning.IsPristine.Should().BeTrue();
            LlmRuntimeTuning.GrammarOptimization.Should().Be(LlmGrammarOptimization.Default);
            LlmRuntimeTuning.Threads.Should().BeNull();
            LlmRuntimeTuning.BatchThreads.Should().BeNull();
            LlmRuntimeTuning.ContextSize.Should().BeNull();
        }

        [Fact]
        public void DefaultGrammarModeIsNotTheSameAsTheSlowestMode()
        {
            // `Default` resolves to Extended in LocalLlamaService. It must not be confused with
            // `None`, which is a real mode and the slowest one -- the grammar applied to the entire
            // vocabulary on every token.
            LlmGrammarOptimization.Default.Should().NotBe(LlmGrammarOptimization.None);
            ((int)LlmGrammarOptimization.Default).Should().Be(0);
        }

        [Fact]
        public void ZeroMeansUnsetRatherThanZero()
        {
            // 0 is the sentinel, not a value. Storing it while reporting an override would make an
            // A/B read as "no change" while claiming a change had been applied.
            LlmRuntimeTuning.Threads = 0;
            LlmRuntimeTuning.ContextSize = -4;

            LlmRuntimeTuning.Threads.Should().BeNull();
            LlmRuntimeTuning.ContextSize.Should().BeNull();
            LlmRuntimeTuning.IsPristine.Should().BeTrue();
        }

        [Fact]
        public void ChangingThreadsChangesTheKeyTheContextIsCachedOn()
        {
            // Threads and context size are fixed when llama.cpp builds the context, so a changed
            // value only takes effect through a reload. LocalLlamaService keys its cache on this
            // string; if it did not change, the next inference would keep the old threads and the
            // measurement would be of the previous setting.
            var before = LlmRuntimeTuning.ReloadKey;

            LlmRuntimeTuning.Threads = 6;

            LlmRuntimeTuning.ReloadKey.Should().NotBe(before);
            LlmRuntimeTuning.IsPristine.Should().BeFalse();
        }

        [Fact]
        public void SettingAndClearingLeavesNoResidue()
        {
            LlmRuntimeTuning.GrammarOptimization = LlmGrammarOptimization.Basic;
            LlmRuntimeTuning.Threads = 8;
            LlmRuntimeTuning.ContextSize = 1024;

            LlmRuntimeTuning.IsPristine.Should().BeFalse();

            LlmRuntimeTuning.Reset();

            LlmRuntimeTuning.IsPristine.Should().BeTrue();
            LlmRuntimeTuning.GrammarOptimization.Should().Be(LlmGrammarOptimization.Default);
        }

        [Fact]
        public void BatchThreadsIsSeparateFromGenerationThreads()
        {
            // llama.cpp keeps n_threads (generation) and n_threads_batch (prompt processing) in two
            // fields, and ModelParams.BatchThreads defaults to null. Until 2026-09-30 only Threads was
            // assigned, so prompt processing could not be tuned at all: measured, time-to-first-token
            // stayed flat at 9.2-9.5 s across threads=1..8 while decode improved 3.6x.
            //
            // If these two ever collapse into one, that sweep becomes impossible to interpret and the
            // batch path silently goes back to being unreachable.
            LlmRuntimeTuning.BatchThreads = 3;

            LlmRuntimeTuning.BatchThreads.Should().Be(3);
            LlmRuntimeTuning.Threads.Should().BeNull("setting the batch count must not set the generation count");
        }

        [Fact]
        public void ChangingBatchThreadsForcesAReload()
        {
            // Same reasoning as ChangingThreadsChangesTheKeyTheContextIsCachedOn: n_threads_batch is
            // read when llama.cpp builds the context, so an override that does not change the key
            // would leave the old value in force while reporting the new one.
            var before = LlmRuntimeTuning.ReloadKey;

            LlmRuntimeTuning.BatchThreads = 2;

            LlmRuntimeTuning.ReloadKey.Should().NotBe(before);
            LlmRuntimeTuning.IsPristine.Should().BeFalse();
        }
    }
}
