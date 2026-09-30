using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace ChemCalculationAndManagementApp.Services.Tts
{
    /// <summary>
    /// Turns an answer into something worth listening to, and cuts it to a length an engine will
    /// accept.
    ///
    /// Two jobs, both of which exist because the text going into TTS was written for a screen:
    ///
    /// <list type="number">
    /// <item><b>Markdown is not speech.</b> Every backend here reads characters literally, so
    /// <c>**bold**</c> is spoken as "asterisk asterisk bold", a heading as "hash hash", and a bullet
    /// list as "dash". A fenced code block is worse than noise: a phone will read punctuation,
    /// indentation and identifiers one character at a time. None of that is the answer — it is
    /// formatting for a reader who can see it.</item>
    /// <item><b>Engines truncate.</b> Android's <c>TextToSpeech</c> refuses more than
    /// <c>MaxSpeechInputLength</c> characters, so a long answer simply stops mid-sentence with no
    /// error. Splitting is not an optimisation; without it the feature silently drops the end of
    /// every long answer.</item>
    /// </list>
    ///
    /// Pure and static on purpose: this is text arithmetic, it has no business being behind an
    /// interface, and it is exactly the part that can be pinned by tests on any machine.
    /// </summary>
    public static class SpeechText
    {
        /// <summary>
        /// A fenced block, with its fence and info string. Non-greedy so consecutive blocks are
        /// separate matches rather than one spanning the prose between them.
        /// </summary>
        private static readonly Regex FencedCode = new(
            @"```[^\n]*\n.*?```", RegexOptions.Singleline | RegexOptions.Compiled);

        /// <summary>
        /// A fence that never closes. Reachable for real: a streaming answer is spoken after it
        /// completes, but an answer can also end inside an unterminated fence if the model stopped
        /// early, and leaving the backticks in means reading code aloud.
        /// </summary>
        private static readonly Regex UnterminatedFence = new(
            @"```.*$", RegexOptions.Singleline | RegexOptions.Compiled);

        private static readonly Regex Image = new(@"!\[[^\]]*\]\([^)]*\)", RegexOptions.Compiled);

        /// <summary>Keeps the link text, drops the target — a URL read aloud is unusable.</summary>
        private static readonly Regex Link = new(@"\[([^\]]*)\]\([^)]*\)", RegexOptions.Compiled);

        private static readonly Regex HorizontalRule = new(
            @"^\s*([-*_]\s*){3,}$", RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>A table's separator row: pipes, dashes and colons, and no content.</summary>
        private static readonly Regex TableSeparator = new(
            @"^\s*\|?[\s:|-]*-[\s:|-]*\|?\s*$", RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>Heading, blockquote, bullet and numbered-list markers, at the start of a line.</summary>
        private static readonly Regex LineMarker = new(
            @"^[ \t]*(?:#{1,6}[ \t]*|>[ \t]*|[-*+][ \t]+|\d+[.)][ \t]+)", RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>Emphasis and code markers, anywhere. Inline code keeps its text.</summary>
        private static readonly Regex EmphasisMarkers = new(@"[*_~`]+", RegexOptions.Compiled);

        private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

        /// <summary>
        /// Strip the formatting that a reader would not hear, and collapse what is left into
        /// speakable prose.
        ///
        /// Returns an empty string when nothing speakable remains — an answer that is only a code
        /// block, for instance. That is a real outcome and the caller has to decide what to do about
        /// it, so it is reported as emptiness rather than papered over with a placeholder that would
        /// itself be read aloud.
        /// </summary>
        public static string Clean(string? markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown))
            {
                return string.Empty;
            }

            var text = markdown;

            // Code first, and before anything else touches the text: a code block can contain
            // asterisks, hashes and pipes that every later rule would happily mangle into prose.
            text = FencedCode.Replace(text, " ");
            text = UnterminatedFence.Replace(text, " ");

            text = Image.Replace(text, " ");
            text = Link.Replace(text, "$1");

            text = HorizontalRule.Replace(text, " ");
            text = TableSeparator.Replace(text, " ");

            text = LineMarker.Replace(text, string.Empty);

            // A table's cell separators become pauses rather than being read as "pipe".
            text = text.Replace('|', ' ');

            text = EmphasisMarkers.Replace(text, string.Empty);

            return Whitespace.Replace(text, " ").Trim();
        }

        /// <summary>
        /// Cut speakable text into pieces an engine will accept, preferring to break where a reader
        /// would pause.
        ///
        /// Sentence ends first, then any whitespace, then — only if a single "word" is longer than
        /// the budget, which means a URL or a long identifier — a hard cut. Splitting mid-word is the
        /// last resort because it changes what is heard; splitting at a full stop does not.
        /// </summary>
        public static IReadOnlyList<string> SplitForSpeech(string? text, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            if (maxLength <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxLength));
            }

            var chunks = new List<string>();
            var remaining = text.Trim();

            while (remaining.Length > maxLength)
            {
                var window = remaining.AsSpan(0, maxLength);

                var cut = LastIndexOfAny(window, ".!?;:");
                if (cut < maxLength / 2)
                {
                    cut = window.LastIndexOf(' ');
                }

                if (cut < maxLength / 2)
                {
                    cut = maxLength;
                }

                // Include the punctuation that ended the sentence: it is what the engine uses to
                // make the pause sound like a sentence rather than an interruption.
                var length = cut < maxLength ? cut + 1 : cut;

                chunks.Add(remaining[..length].Trim());
                remaining = remaining[length..].TrimStart();
            }

            if (remaining.Length > 0)
            {
                chunks.Add(remaining);
            }

            return chunks;
        }

        private static int LastIndexOfAny(ReadOnlySpan<char> window, string characters)
        {
            for (var i = window.Length - 1; i >= 0; i--)
            {
                if (characters.Contains(window[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Renders a chunk list back to a single string, for logs and tests.
        /// </summary>
        public static string Describe(IReadOnlyList<string> chunks)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < chunks.Count; i++)
            {
                sb.Append('[').Append(i + 1).Append('/').Append(chunks.Count).Append("] ")
                  .AppendLine(chunks[i]);
            }

            return sb.ToString().TrimEnd();
        }
    }
}
