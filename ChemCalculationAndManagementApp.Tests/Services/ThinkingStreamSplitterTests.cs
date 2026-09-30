using System.Collections.Generic;
using ChemCalculationAndManagementApp.Services.Llm;
using ChemCalculationAndManagementApp.Services.Llm.Models;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// Splitting a reasoning model's chain-of-thought from its answer.
    ///
    /// The cases that matter are the ones hardware produced: Qwen3-1.7B on the X663B emitted a
    /// closed block for "what is 2+2?" but 1919 and 2008 characters that never closed for "what is
    /// a mole?", and llama.cpp delivers the tags one token at a time so a delta can end mid-tag.
    /// </summary>
    public class ThinkingStreamSplitterTests
    {
        [Fact]
        public void PlainAnswerWithoutThinkingIsAllAnswer()
        {
            var splitter = new ThinkingStreamSplitter();

            var (thinking, answer) = splitter.Push("The mole is the SI unit of amount of substance.");

            thinking.Should().BeEmpty();
            answer.Should().Be("The mole is the SI unit of amount of substance.");
            splitter.SawThinking.Should().BeFalse();
            splitter.ClosedThinking.Should().BeFalse();
        }

        [Fact]
        public void CompleteBlockIsSplitIntoBothHalves()
        {
            var splitter = new ThinkingStreamSplitter();

            var (thinking, answer) = splitter.Push("<think>\nTwo plus two is four.\n</think>\n\n4");

            thinking.Should().Be("\nTwo plus two is four.\n");
            answer.Should().Be("\n\n4");
            splitter.SawThinking.Should().BeTrue();
            splitter.ClosedThinking.Should().BeTrue();
        }

        [Fact]
        public void UnclosedBlockLeavesNothingInTheAnswer()
        {
            // The measured failure: the model hits the token cap mid-reasoning.
            var splitter = new ThinkingStreamSplitter();

            var (thinking, answer) = splitter.Push("<think>\nOkay, the user is asking what a mole is. I need to");

            answer.Should().BeEmpty();
            thinking.Should().StartWith("\nOkay, the user is asking what a mole is.");
            splitter.ClosedThinking.Should().BeFalse();
        }

        [Fact]
        public void TagsSplitAcrossDeltasReassembleCorrectly()
        {
            var splitter = new ThinkingStreamSplitter();
            var thinking = new System.Text.StringBuilder();
            var answer = new System.Text.StringBuilder();

            // Deliberately cutting every tag in half, which is what per-token detokenisation does.
            foreach (var delta in new[] { "<thi", "nk>", "reason", "ing", "</thi", "nk>", "the answer" })
            {
                var (t, a) = splitter.Push(delta);
                thinking.Append(t);
                answer.Append(a);
            }

            var (tailThinking, tailAnswer) = splitter.Flush();
            thinking.Append(tailThinking);
            answer.Append(tailAnswer);

            thinking.ToString().Should().Be("reasoning");
            answer.ToString().Should().Be("the answer");
        }

        [Fact]
        public void LoneAngleBracketIsNotWithheldForever()
        {
            // A "<" that never becomes a tag must still reach the answer. Holding back a fixed
            // number of characters instead of a real partial tag would swallow "available" here.
            var splitter = new ThinkingStreamSplitter();
            var answer = new System.Text.StringBuilder();

            foreach (var delta in new[] { "the result is ", "<", " available" })
            {
                var (_, a) = splitter.Push(delta);
                answer.Append(a);
            }

            var (_, tailAnswer) = splitter.Flush();
            answer.Append(tailAnswer);

            answer.ToString().Should().Be("the result is < available");
        }

        [Fact]
        public void TextAfterAnUnclosedBlockIsStillReasoning()
        {
            var splitter = new ThinkingStreamSplitter();
            splitter.Push("<think>first");

            var (thinking, answer) = splitter.Push("second");

            thinking.Should().Be("second");
            answer.Should().BeEmpty();
        }

        [Fact]
        public void StreamingAndWholeStringSplitsAgree()
        {
            const string text = "<think>\nlet me consider\n</think>\n\nA mole is a unit.";

            var (streamedThinking, streamedAnswer) = Stream(text);
            var (splitThinking, splitAnswer) = ThinkingStreamSplitter.Split(text);

            streamedThinking.Should().Be(splitThinking);
            streamedAnswer.Should().Be(splitAnswer);
            splitAnswer.Should().Be("\n\nA mole is a unit.");
        }

        [Fact]
        public void EmptyAndNullInputsAreHarmless()
        {
            var splitter = new ThinkingStreamSplitter();

            splitter.Push(null).Should().Be((string.Empty, string.Empty));
            splitter.Push(string.Empty).Should().Be((string.Empty, string.Empty));
            splitter.Flush().Should().Be((string.Empty, string.Empty));
            ThinkingStreamSplitter.Split(null).Should().Be((string.Empty, string.Empty));
        }

        /// <summary>Feeds a whole string one character at a time, the worst case for tag reassembly.</summary>
        private static (string Thinking, string Answer) Stream(string text)
        {
            var splitter = new ThinkingStreamSplitter();
            var thinking = new System.Text.StringBuilder();
            var answer = new System.Text.StringBuilder();

            foreach (var c in text)
            {
                var (t, a) = splitter.Push(c.ToString());
                thinking.Append(t);
                answer.Append(a);
            }

            var (tailThinking, tailAnswer) = splitter.Flush();
            thinking.Append(tailThinking);
            answer.Append(tailAnswer);
            return (thinking.ToString(), answer.ToString());
        }
    }

    /// <summary>
    /// The catalogue's thinking-suppression entries.
    ///
    /// Opt-in is a safety property, not a style choice: injecting an empty thinking block into a
    /// model whose template does not use one corrupts the prompt, so "which models have it" is
    /// worth asserting rather than eyeballing.
    /// </summary>
    public class LocalModelCatalogThinkingTests
    {
        [Theory]
        [InlineData("qwen3-1.7b-q4")]
        [InlineData("qwen3.5-0.8b-q4")]
        public void Qwen3EntriesDisableThinking(string id)
        {
            var model = LocalModelCatalog.FindById(id);

            model.Should().NotBeNull();
            model!.DisableThinkingPrefill.Should().Be(LocalModelCatalog.QwenThinkingOff);
        }

        [Fact]
        public void NonReasoningEntriesLeaveThePromptAlone()
        {
            var withPrefill = new List<string>();

            foreach (var model in LocalModelCatalog.All)
            {
                if (!string.IsNullOrEmpty(model.DisableThinkingPrefill))
                {
                    withPrefill.Add(model.Id);
                }
            }

            // Every entry that opts in must be a Qwen3, because that is the template the prefill
            // was written against.
            withPrefill.Should().OnlyContain(id => id.StartsWith("qwen3"));
        }

        [Fact]
        public void ThinkingPrefillClosesTheBlockItOpens()
        {
            var prefill = LocalModelCatalog.QwenThinkingOff;

            prefill.Should().StartWith(ThinkingStreamSplitter.OpenTag);
            prefill.Should().EndWith(ThinkingStreamSplitter.CloseTag + "\n\n");

            // The whole point: an empty block, already closed, so the model answers directly.
            var (thinking, answer) = ThinkingStreamSplitter.Split(prefill);
            thinking.Should().Be("\n\n");
            answer.Should().Be("\n\n");
        }
    }
}
