using System;
using System.Linq;
using ChemCalculationAndManagementApp.Services.Llm.Agent;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// The status line's wording.
    ///
    /// Worth testing even though it is "just strings", because it is the only part of the status-line
    /// feature that <i>can</i> be tested — <c>ChatViewModel</c> and the XAML are outside this project —
    /// and because two of its decisions are behavioural rather than cosmetic: which stages show
    /// nothing, and that the user never sees internal vocabulary.
    /// </summary>
    public class AgentStageTextTests
    {
        /// <summary>
        /// Exactly the three stages the user is actually waiting on.
        ///
        /// This test failing is the point: adding a member to <see cref="AgentStage"/> should force a
        /// decision about its wording. The alternatives are both worse than a red test — inheriting
        /// the switch's fallback would show nothing during a wait, and defaulting to the enum name
        /// would put "SelectingTool" on screen.
        /// </summary>
        [Fact]
        public void Describe_OnlyTheWaitingStagesShowSomething()
        {
            var stagesWithText = Enum.GetValues<AgentStage>()
                .Where(stage => AgentStageText.Describe(stage) is not null)
                .ToList();

            stagesWithText.Should().BeEquivalentTo(new[]
            {
                AgentStage.SelectingTool,
                AgentStage.RunningTool,
                AgentStage.Phrasing
            });
        }

        /// <summary>
        /// <see cref="AgentStage.Routing"/> and <see cref="AgentStage.Done"/> must both stay silent.
        ///
        /// Routing is rule-based and instant, so a line for it would appear and vanish inside a single
        /// frame; Done means the wait is over, and the answer is already streaming by then.
        /// </summary>
        [Fact]
        public void Describe_RoutingAndDone_ShowNothing()
        {
            AgentStageText.Describe(AgentStage.Routing).Should().BeNull();
            AgentStageText.Describe(AgentStage.Done).Should().BeNull();
        }

        /// <summary>
        /// Each waiting stage reads differently, and none of them is blank.
        ///
        /// Blank would be indistinguishable from "show nothing" once the view model maps null to
        /// empty, so a stage could stop reporting without anyone noticing.
        /// </summary>
        [Fact]
        public void Describe_GivesEachWaitingStageItsOwnLine()
        {
            var lines = new[]
            {
                AgentStageText.Describe(AgentStage.SelectingTool),
                AgentStageText.Describe(AgentStage.RunningTool),
                AgentStageText.Describe(AgentStage.Phrasing)
            };

            lines.Should().OnlyHaveUniqueItems();
            lines.Should().AllSatisfy(line => line.Should().NotBeNullOrWhiteSpace());
        }

        /// <summary>
        /// The line is read by someone who is waiting, not debugging.
        ///
        /// The stage names are internal shorthand ("SelectingTool" is really "waiting on a prefill"),
        /// so the temptation to print them is real — and this app has already had one user-facing
        /// string go stale and start lying about which backend was in use, so the wording is treated
        /// as something to pin rather than something to eyeball.
        /// </summary>
        [Theory]
        [InlineData("tool")]
        [InlineData("grammar")]
        [InlineData("GBNF")]
        [InlineData("JSON")]
        [InlineData("LLM")]
        [InlineData("agent")]
        [InlineData("model")]
        [InlineData("prompt")]
        [InlineData("prefill")]
        [InlineData("token")]
        public void Describe_NeverExposesInternalVocabulary(string jargon)
        {
            foreach (var stage in Enum.GetValues<AgentStage>())
            {
                var line = AgentStageText.Describe(stage);
                if (line is null)
                {
                    continue;
                }

                // Lower-cased rather than `NotContainEquivalentOf`: FluentAssertions 6.x dropped the
                // case-insensitive string overloads, and the point here is the comparison, not the
                // assertion API.
                line.ToLowerInvariant().Should().NotContain(
                    jargon.ToLowerInvariant(),
                    $"'{stage}' is shown to the user and must not leak implementation vocabulary");
            }
        }
    }
}
