using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace ChemCalculationAndManagementApp.Services.Llm.Agent
{
    /// <summary>
    /// Decides whether an utterance is worth spending a tool call on, using rules rather than a
    /// model.
    ///
    /// This exists for a concrete reason. The tool-calling path is expensive: it sends the tool
    /// schema (a fresh prefill of several hundred to a thousand tokens), runs under a grammar, and
    /// typically needs a second call to phrase the answer. On this class of device that is tens of
    /// seconds. Paying it for "what is a mole?" — a question with no tool behind it — would make
    /// the assistant feel broken, and it is trivially avoidable: most non-commands contain no
    /// imperative verb and no reference to stored data.
    ///
    /// Structurally this is the same idea as <c>PersonalOrganizerClassifier</c>: cheap deterministic
    /// rules in front of expensive machinery. The precedent is deliberate — the rule-based layer is
    /// testable, debuggable, and costs nothing, so it should absorb as much routing as it honestly
    /// can before an LLM is involved.
    ///
    /// The bias is towards false negatives. A missed command costs one rephrase; a false positive
    /// costs the user half a minute of watching a spinner.
    /// </summary>
    public static class CommandDetector
    {
        /// <summary>
        /// Score needed to call something a command. Two independent signals are required — one
        /// imperative verb alone is usually just conversational ("set it up later, maybe").
        /// </summary>
        private const int Threshold = 2;

        private static readonly Regex[] ImperativePatterns =
        [
            // English. Anchored loosely on purpose: "could you update the page" should match.
            new(@"\b(set|update|change|mark|record|log|move|add|remove|delete|rename|complete|finish|archive|remind)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
            new(@"\b(show|list|find|search|look up|get|fetch|tell me|what|which|how many|where|when)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),

            // Russian — this app already classifies Russian text in PersonalOrganizerClassifier,
            // so the same users will type commands in it here.
            new(@"\b(постав|установ|обнов|измен|отмет|запиш|добав|удал|найди|покажи|перечисл|сколько|какой|какая|где|когда)\w*", RegexOptions.IgnoreCase | RegexOptions.Compiled)
        ];

        /// <summary>
        /// Nouns that exist in this app's data. A command that names one of these is about stored
        /// state, which is exactly what tools are for.
        /// </summary>
        private static readonly string[] DomainNouns =
        [
            "book", "page", "chapter", "reading", "progress",
            "task", "project", "note", "record", "entry", "item",
            "organizer", "todo", "to-do", "list", "plan",
            "книг", "страниц", "глав", "задач", "проект", "заметк", "запис"
        ];

        /// <summary>Verbs that imply a mutation, which also triggers the confirmation path.</summary>
        private static readonly string[] MutationVerbs =
        [
            "set", "update", "change", "mark", "record", "log", "move",
            "add", "remove", "delete", "rename", "complete", "finish", "archive",
            "постав", "установ", "обнов", "измен", "отмет", "запиш", "добав", "удал"
        ];

        public static bool LooksLikeCommand(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            return Score(text) >= Threshold;
        }

        /// <summary>
        /// Whether the utterance asks to change stored data. Used to decide whether the UI should
        /// warn before running, and to pick the wording of the confirmation prompt.
        /// </summary>
        public static bool LooksLikeMutation(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            var lower = text.ToLowerInvariant();
            return MutationVerbs.Any(v => lower.Contains(v, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Exposed for tests and for the diagnostics panel — a routing decision that cannot be
        /// inspected is a routing decision that cannot be tuned.
        /// </summary>
        public static int Score(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            var score = 0;

            // An imperative or interrogative marker. Only one point per category: a sentence with
            // three interrogatives is still one question.
            if (ImperativePatterns.Any(p => p.IsMatch(text)))
            {
                score++;
            }

            var lower = text.ToLowerInvariant();
            if (DomainNouns.Any(n => lower.Contains(n, StringComparison.OrdinalIgnoreCase)))
            {
                score++;
            }

            // A mutation verb is a strong signal on its own, so it is worth an extra point —
            // "update the page" is a command even without a recognisable domain noun.
            if (MutationVerbs.Any(v => lower.Contains(v, StringComparison.OrdinalIgnoreCase)))
            {
                score++;
            }

            // Very long input is prose, not a command. Guessing here wastes more than it gains.
            if (text.Length > 400)
            {
                score--;
            }

            return score;
        }
    }
}
