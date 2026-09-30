using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ChemCalculationAndManagementApp.Services.Asr;

/// <summary>
/// Word error rate between a reference transcript and an engine's output.
///
/// The lab could already measure speed precisely, but "is this model good enough" is mostly an
/// accuracy question, and comparing transcripts by eye does not scale past two candidates.
///
/// The breakdown matters as much as the total: substitutions, deletions and insertions fail in
/// visibly different ways. A model that deletes words produces truncated output that is easy to
/// spot; one that substitutes them produces fluent nonsense that is not.
/// </summary>
public sealed record WordErrorRateResult(
    int Substitutions,
    int Deletions,
    int Insertions,
    int ReferenceWords)
{
    public int Errors => Substitutions + Deletions + Insertions;

    /// <summary>
    /// Errors per reference word. When the reference is empty the rate is defined as 1.0 if the
    /// engine said anything at all and 0.0 if it correctly said nothing — there is no meaningful
    /// denominator otherwise.
    /// </summary>
    public double Rate => ReferenceWords > 0
        ? (double)Errors / ReferenceWords
        : Insertions > 0 ? 1.0 : 0.0;

    /// <summary>
    /// 1 − WER. Deliberately allowed to go negative: a hypothesis with many more words than the
    /// reference is worse than useless, and clamping it to 0 would hide that.
    /// </summary>
    public double Accuracy => 1.0 - Rate;

    public string Display =>
        $"{Rate * 100:0.0}% WER ({Substitutions}S {Deletions}D {Insertions}I)";
}

/// <summary>
/// Levenshtein distance over word tokens — the standard ASR accuracy measure.
///
/// Normalisation is part of the metric, not a detail: WER is only comparable between runs if both
/// sides are normalised the same way. Punctuation and case are stripped because no ASR engine is
/// expected to reproduce them from speech, and scoring them would penalise every engine equally
/// while inflating every number.
/// </summary>
public static class WordErrorRate
{
    /// <summary>
    /// Lower-cases, replaces punctuation with spaces, and collapses whitespace.
    ///
    /// Apostrophes are kept inside words so "don't" stays one token rather than becoming "don t",
    /// which would otherwise count as two errors against a correct hypothesis.
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);

        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch) || ch == '\'')
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                builder.Append(' ');
            }
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static IReadOnlyList<string> Tokenize(string? text) =>
        Normalize(text) is { Length: > 0 } normalized
            ? normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : Array.Empty<string>();

    /// <summary>
    /// Computes WER of <paramref name="hypothesis"/> against <paramref name="reference"/>.
    ///
    /// Returns the edit breakdown rather than just the rate, because the total alone cannot
    /// distinguish "missed the last word" from "invented three words".
    /// </summary>
    public static WordErrorRateResult Compute(string? reference, string? hypothesis)
    {
        var refTokens = Tokenize(reference);
        var hypTokens = Tokenize(hypothesis);

        var n = refTokens.Count;
        var m = hypTokens.Count;

        // Standard edit-distance table. Kept as a plain 2-D array: clips here are a few seconds,
        // so the worst case is a few hundred tokens a side and an O(n·m) table is nothing.
        var distance = new int[n + 1, m + 1];

        for (var i = 0; i <= n; i++)
        {
            distance[i, 0] = i;
        }

        for (var j = 0; j <= m; j++)
        {
            distance[0, j] = j;
        }

        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                var isMatch = string.Equals(refTokens[i - 1], hypTokens[j - 1], StringComparison.Ordinal);
                var substitute = distance[i - 1, j - 1] + (isMatch ? 0 : 1);
                var delete = distance[i - 1, j] + 1;
                var insert = distance[i, j - 1] + 1;

                distance[i, j] = Math.Min(substitute, Math.Min(delete, insert));
            }
        }

        // Walk the table back to attribute the edits. The distance is already known; this is only
        // to label which kind of error each step was.
        int substitutions = 0, deletions = 0, insertions = 0;
        var x = n;
        var y = m;

        while (x > 0 || y > 0)
        {
            if (x > 0 && y > 0)
            {
                var isMatch = string.Equals(refTokens[x - 1], hypTokens[y - 1], StringComparison.Ordinal);
                var diagonal = distance[x - 1, y - 1] + (isMatch ? 0 : 1);

                if (distance[x, y] == diagonal)
                {
                    if (!isMatch)
                    {
                        substitutions++;
                    }

                    x--;
                    y--;
                    continue;
                }
            }

            if (x > 0 && distance[x, y] == distance[x - 1, y] + 1)
            {
                // A reference word the engine did not produce.
                deletions++;
                x--;
                continue;
            }

            // Only remaining possibility: a word the engine produced that the reference does not
            // contain. Guarded so a malformed table can never spin forever.
            insertions++;
            y--;
        }

        return new WordErrorRateResult(substitutions, deletions, insertions, n);
    }
}
