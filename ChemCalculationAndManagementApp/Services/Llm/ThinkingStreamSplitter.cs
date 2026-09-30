using System;
using System.Text;

namespace ChemCalculationAndManagementApp.Services.Llm
{
    /// <summary>
    /// Separates a reasoning model's chain-of-thought from its answer.
    ///
    /// Qwen3 and friends emit their reasoning inline, wrapped in <c>&lt;think&gt;…&lt;/think&gt;</c>,
    /// as ordinary text on the same channel as the answer. Nothing downstream can tell the two
    /// apart, so before this existed the app showed the whole reasoning trace as the reply and
    /// <see cref="ViewModels.MessageViewModel.ThinkingContent"/> was never populated — the column,
    /// the collapsible "💭 Thinking" section and <c>UpdateThinkingContent</c> all existed and were
    /// all dead.
    ///
    /// This is a <i>streaming</i> splitter rather than a regex over the finished string for two
    /// reasons. The obvious one is that the reasoning is the bulk of a local model's output on this
    /// device — routing it live to the thinking section is the difference between a turn that looks
    /// like it is working and one that looks frozen. The subtle one is that the tags are not
    /// guaranteed to arrive in one piece: llama.cpp detokenises per token, so a delta can end in the
    /// middle of <c>&lt;/think&gt;</c>. Emitting that fragment immediately would leak a partial tag
    /// into the answer, so the tail of the buffer is held back until it can be ruled out.
    /// </summary>
    public sealed class ThinkingStreamSplitter
    {
        public const string OpenTag = "<think>";
        public const string CloseTag = "</think>";

        private readonly StringBuilder _heldBack = new();
        private bool _insideThinking;

        /// <summary>True once an opening tag has been seen.</summary>
        public bool SawThinking { get; private set; }

        /// <summary>
        /// True once a closing tag has been seen. A model that runs out of tokens mid-reasoning
        /// never sets this, which is the signal that the text below is reasoning with no answer
        /// rather than an answer that happens to be empty.
        /// </summary>
        public bool ClosedThinking { get; private set; }

        /// <summary>
        /// Consumes the next delta and returns the part of it that belongs to the reasoning trace
        /// and the part that belongs to the answer. Either may be empty, and a delta that straddles
        /// the boundary is split across both.
        /// </summary>
        public (string Thinking, string Answer) Push(string? delta)
        {
            if (string.IsNullOrEmpty(delta))
            {
                return (string.Empty, string.Empty);
            }

            _heldBack.Append(delta);
            var buffer = _heldBack.ToString();
            var thinking = new StringBuilder();
            var answer = new StringBuilder();
            int pos = 0;

            while (pos < buffer.Length)
            {
                if (_insideThinking)
                {
                    int close = buffer.IndexOf(CloseTag, pos, StringComparison.Ordinal);
                    if (close >= 0)
                    {
                        thinking.Append(buffer, pos, close - pos);
                        pos = close + CloseTag.Length;
                        _insideThinking = false;
                        ClosedThinking = true;
                        continue;
                    }

                    int partial = PartialTagLength(buffer, pos, CloseTag);
                    int emitEnd = buffer.Length - partial;
                    if (emitEnd > pos)
                    {
                        thinking.Append(buffer, pos, emitEnd - pos);
                    }
                    pos = emitEnd;
                    break;
                }

                int open = buffer.IndexOf(OpenTag, pos, StringComparison.Ordinal);
                if (open >= 0)
                {
                    answer.Append(buffer, pos, open - pos);
                    pos = open + OpenTag.Length;
                    _insideThinking = true;
                    SawThinking = true;
                    continue;
                }

                int partialOpen = PartialTagLength(buffer, pos, OpenTag);
                int answerEnd = buffer.Length - partialOpen;
                if (answerEnd > pos)
                {
                    answer.Append(buffer, pos, answerEnd - pos);
                }
                pos = answerEnd;
                break;
            }

            _heldBack.Clear();
            if (pos < buffer.Length)
            {
                _heldBack.Append(buffer, pos, buffer.Length - pos);
            }

            return (thinking.ToString(), answer.ToString());
        }

        /// <summary>
        /// Releases whatever is still held back at end of stream. Anything withheld is a fragment
        /// that never became a tag, so it belongs to whichever side of the tag we are currently on.
        /// </summary>
        public (string Thinking, string Answer) Flush()
        {
            if (_heldBack.Length == 0)
            {
                return (string.Empty, string.Empty);
            }

            var text = _heldBack.ToString();
            _heldBack.Clear();
            return _insideThinking ? (text, string.Empty) : (string.Empty, text);
        }

        /// <summary>
        /// Splits a complete message. Used for the finished answer, which is authoritative and does
        /// not need the streaming state machine — but does need the same unclosed-tag rule, since a
        /// truncated turn is exactly the case that matters here.
        /// </summary>
        public static (string Thinking, string Answer) Split(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return (string.Empty, string.Empty);
            }

            var splitter = new ThinkingStreamSplitter();
            var (thinking, answer) = splitter.Push(text);
            var (tailThinking, tailAnswer) = splitter.Flush();
            return (thinking + tailThinking, answer + tailAnswer);
        }

        /// <summary>
        /// Length of the longest suffix of <paramref name="buffer"/> starting at or after
        /// <paramref name="pos"/> that is a proper prefix of <paramref name="tag"/>.
        ///
        /// This is the whole reason the class is not a one-liner. Holding back a fixed number of
        /// characters would eat real output: a delta ending in "…available" would withhold "ailable"
        /// waiting to see whether it becomes "&lt;think&gt;".
        /// </summary>
        private static int PartialTagLength(string buffer, int pos, string tag)
        {
            int max = Math.Min(tag.Length - 1, buffer.Length - pos);
            for (int len = max; len > 0; len--)
            {
                if (string.CompareOrdinal(buffer, buffer.Length - len, tag, 0, len) == 0)
                {
                    return len;
                }
            }
            return 0;
        }
    }
}
