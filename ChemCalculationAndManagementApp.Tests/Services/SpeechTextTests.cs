using System.Linq;
using ChemCalculationAndManagementApp.Services.Tts;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// Turning an answer into something worth listening to.
    ///
    /// Every assertion here is about what a listener would *hear*. The text going into TTS was
    /// written for a screen, and each backend reads characters literally, so unhandled markdown is
    /// not a cosmetic issue — it is the difference between hearing the answer and hearing
    /// "asterisk asterisk AddSingleton".
    /// </summary>
    public class SpeechTextTests
    {
        [Fact]
        public void ACodeBlockIsDroppedEntirely()
        {
            // Worse than noise: a phone reads punctuation, indentation and identifiers one character
            // at a time, so a code block can take minutes and say nothing.
            var spoken = SpeechText.Clean(
                "Register the service first.\n\n```csharp\nbuilder.Services.AddSingleton<IFoo, Foo>();\n```\n\nThen resolve it.");

            spoken.Should().Be("Register the service first. Then resolve it.");
        }

        [Fact]
        public void AnAnswerThatIsOnlyCodeHasNothingToSay()
        {
            // A real outcome, and the caller has to decide what to do about it — so it is reported as
            // emptiness rather than papered over with a placeholder that would itself be read aloud.
            SpeechText.Clean("```csharp\nvar x = 1;\n```").Should().BeEmpty();
        }

        [Fact]
        public void AnUnterminatedFenceStillSwallowsTheCode()
        {
            // Reachable when a model stops early: the answer ends inside a fence that never closed.
            var spoken = SpeechText.Clean("The handler looks like this:\n```csharp\nvoid OnClick()");

            spoken.Should().Be("The handler looks like this:");
        }

        [Fact]
        public void InlineCodeKeepsItsText()
        {
            // Unlike a block, an inline identifier *is* the answer — "call AddSingleton" is the
            // sentence, and dropping it would leave the listener with nothing.
            SpeechText.Clean("Call `AddSingleton` in `MauiProgram`.").Should()
                .Be("Call AddSingleton in MauiProgram.");
        }

        [Fact]
        public void ALinkIsReadAsItsTextNotItsAddress()
        {
            var spoken = SpeechText.Clean("See [the docs](https://example.com/a/b?c=d) for details.");

            spoken.Should().Be("See the docs for details.");
            spoken.Should().NotContain("http");
        }

        [Fact]
        public void ImagesAreDropped()
        {
            SpeechText.Clean("![a diagram](diagram.png) shows the flow.").Should().Be("shows the flow.");
        }

        [Fact]
        public void HeadingAndListMarkersAreNotSpoken()
        {
            var spoken = SpeechText.Clean(
                "# Navigation\n\n- First step\n- Second step\n\n1. Then this\n> A quoted remark");

            spoken.Should().Be("Navigation First step Second step Then this A quoted remark");
            spoken.Should().NotContain("#");
            spoken.Should().NotContain("- ");
        }

        [Fact]
        public void EmphasisMarkersAreNotSpoken()
        {
            SpeechText.Clean("This is **important** and _emphasised_ and ~~struck~~.")
                .Should().Be("This is important and emphasised and struck.");
        }

        [Fact]
        public void HorizontalRulesAndTableSeparatorsAreDropped()
        {
            var spoken = SpeechText.Clean("Above\n\n---\n\n| Term | Meaning |\n|---|---|\n| DI | Injection |");

            spoken.Should().Be("Above Term Meaning DI Injection");
        }

        [Fact]
        public void WhitespaceIsCollapsedIntoSpeakableProse()
        {
            // Newlines are a screen convention. Left in, some engines pause oddly or read nothing.
            SpeechText.Clean("First line.\n\n\n   Second    line.\t\tThird.")
                .Should().Be("First line. Second line. Third.");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   \n\t  ")]
        public void NothingInNothingOut(string? input)
        {
            SpeechText.Clean(input).Should().BeEmpty();
        }

        [Fact]
        public void TheSubstanceOfARealAnswerSurvivesCleaning()
        {
            // The regression that matters: stripping must not take the answer with it.
            const string answer =
                "## Registration\n\n" +
                "`MauiNavigationService` is registered as a **singleton** in `MauiProgram`:\n\n" +
                "```csharp\nmauiAppBuilder.Services.AddSingleton<INavigationService, MauiNavigationService>();\n```\n\n" +
                "It is then resolved through a constructor. See [chapter 6](https://aka.ms/maui).";

            var spoken = SpeechText.Clean(answer);

            spoken.Should().Contain("MauiNavigationService");
            spoken.Should().Contain("singleton");
            spoken.Should().Contain("resolved through a constructor");
            spoken.Should().NotContain("AddSingleton<");   // the code block is gone
            spoken.Should().NotContain("```");
            spoken.Should().Contain("chapter 6");          // the link text stays
            spoken.Should().NotContain("aka.ms");          // the address does not
        }

        [Fact]
        public void SplittingReturnsNothingForNothing()
        {
            SpeechText.SplitForSpeech(null, 100).Should().BeEmpty();
            SpeechText.SplitForSpeech("   ", 100).Should().BeEmpty();
        }

        [Fact]
        public void TextWithinTheBudgetIsLeftAlone()
        {
            var chunks = SpeechText.SplitForSpeech("A short answer.", 100);

            chunks.Should().HaveCount(1);
            chunks[0].Should().Be("A short answer.");
        }

        [Fact]
        public void LongTextIsCutAtSentenceEnds()
        {
            // The engine's own pause is what makes a split sound deliberate rather than broken.
            var chunks = SpeechText.SplitForSpeech(
                "Sentence one. Sentence two. Sentence three. Sentence four.", 30);

            chunks.Should().HaveCountGreaterThan(1);
            chunks.Should().OnlyContain(c => c.Length <= 30);
            chunks.Take(chunks.Count - 1).Should().OnlyContain(c => c.EndsWith("."));
        }

        [Fact]
        public void NoChunkEverExceedsTheEngineBudget()
        {
            // This is the whole point of splitting: Android truncates silently past its limit, so an
            // oversized chunk means the end of the answer is never heard and no error is raised.
            var text = string.Join(' ', Enumerable.Repeat("This is a fairly ordinary sentence.", 200));

            var chunks = SpeechText.SplitForSpeech(text, 120);

            chunks.Should().HaveCountGreaterThan(5);
            chunks.Should().OnlyContain(c => c.Length <= 120);
        }

        [Fact]
        public void AnUnbreakableRunIsCutHardRatherThanDropped()
        {
            // A URL or a long identifier has no space to break at. Losing it would silently shorten
            // the answer, which is exactly the failure splitting exists to prevent.
            var chunks = SpeechText.SplitForSpeech(new string('a', 55), 20);

            chunks.Should().HaveCount(3);
            chunks.Should().OnlyContain(c => c.Length <= 20);
            string.Concat(chunks).Should().Be(new string('a', 55));
        }

        [Fact]
        public void SplittingLosesNoWords()
        {
            var text = string.Join(' ', Enumerable.Range(1, 300).Select(i => $"word{i}"));

            var chunks = SpeechText.SplitForSpeech(text, 90);

            // Whitespace is normalised at the joins; the words themselves must all be there, once.
            string.Join(" ", chunks).Split(' ').Should().BeEquivalentTo(text.Split(' '));
        }

        [Fact]
        public void ANonPositiveBudgetIsRefusedRatherThanLooping()
        {
            var act = () => SpeechText.SplitForSpeech("some text", 0);

            act.Should().Throw<System.ArgumentOutOfRangeException>();
        }
    }
}
