using System;
using System.Collections.Generic;
using System.Linq;

namespace ChemCalculationAndManagementApp.Services.Retrieval
{
    /// <summary>One indexed passage: the text plus whatever the caller needs to cite it.</summary>
    public sealed record IndexedPassage(string Id, string Text, string SourceTitle, int Page, int Ordinal);

    /// <summary>A scored result. <see cref="Score"/> is comparable only within one query.</summary>
    public sealed record PassageHit(IndexedPassage Passage, double Score);

    /// <summary>
    /// Okapi BM25 over book passages, computed in memory.
    ///
    /// Why BM25 rather than the substring scoring the organizer already uses. That scorer answers
    /// "which record is called something like this" — one field, short values, and a title match is
    /// almost always the right answer. Retrieval inside a book is a different problem: the corpus is
    /// hundreds of thousands of words, a query's terms are spread unevenly, and the two failure modes
    /// to avoid are the inverse of each other. A plain term-count ranks a passage that says "maui"
    /// forty times above the passage that actually explains the thing, and a plain substring match
    /// cannot rank at all.
    ///
    /// BM25 handles both with two ideas that are cheap to implement and hard to get right by accident:
    ///
    /// <list type="bullet">
    /// <item><b>IDF</b> — a term in every passage ("the", "page") carries almost no information, and
    /// a term in two passages carries a lot. Without it, a query about <c>ConfigureAwait</c> is
    /// dominated by its commonest word.</item>
    /// <item><b>Length normalisation</b> (<c>b</c>) — longer passages contain more of every term by
    /// accident. Without it, the longest passage in the book wins every query.</item>
    /// </list>
    ///
    /// Deliberately not embeddings. A vector index would retrieve better on paraphrase, but it needs
    /// an embedding model on the device, which means another download, another native runtime and
    /// another thing to verify on hardware before any of this can be tested at all. BM25 needs none
    /// of that, and for "find the passage that mentions X" over technical prose it is genuinely good.
    /// If paraphrase recall ever becomes the complaint, this class is the seam to replace.
    ///
    /// Built once and reused. The index is immutable, so it is safe to share across threads.
    /// </summary>
    public sealed class Bm25Index
    {
        private readonly double _k1;
        private readonly double _b;
        private readonly IReadOnlyList<IndexedPassage> _passages;
        private readonly IReadOnlyList<Dictionary<string, int>> _termFrequencies;
        private readonly IReadOnlyList<int> _lengths;
        private readonly Dictionary<string, int> _documentFrequency;
        private readonly double _averageLength;

        /// <summary>
        /// Words that appear in nearly every passage and therefore separate nothing. Kept short on
        /// purpose: IDF already discounts a common term, so a long list buys little and risks
        /// dropping a word the user actually searched for.
        /// </summary>
        private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
        {
            "the", "a", "an", "and", "or", "of", "to", "in", "is", "are", "was", "were",
            "for", "on", "with", "as", "at", "by", "be", "this", "that", "it", "from"
        };

        public Bm25Index(IEnumerable<IndexedPassage> passages, double k1 = 1.2, double b = 0.75)
        {
            if (passages is null)
            {
                throw new ArgumentNullException(nameof(passages));
            }

            _k1 = k1;
            _b = b;

            _passages = passages.ToList();
            var termFrequencies = new List<Dictionary<string, int>>(_passages.Count);
            var lengths = new List<int>(_passages.Count);
            _documentFrequency = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var passage in _passages)
            {
                var tokens = Tokenise(passage.Text);
                var frequencies = new Dictionary<string, int>(StringComparer.Ordinal);

                foreach (var token in tokens)
                {
                    frequencies[token] = frequencies.GetValueOrDefault(token) + 1;
                }

                termFrequencies.Add(frequencies);
                lengths.Add(tokens.Count);

                // Document frequency counts passages, not occurrences: it answers "how many passages
                // mention this at all", which is what IDF needs.
                foreach (var term in frequencies.Keys)
                {
                    _documentFrequency[term] = _documentFrequency.GetValueOrDefault(term) + 1;
                }
            }

            _termFrequencies = termFrequencies;
            _lengths = lengths;
            _averageLength = lengths.Count == 0 ? 0 : lengths.Average();
        }

        public int PassageCount => _passages.Count;

        /// <summary>
        /// Minimum share of a query's distinct terms that must exist <i>somewhere in the corpus</i>
        /// before the query is searched at all.
        ///
        /// BM25 has no concept of relevance, only of relative ranking: it will rank whatever matches,
        /// and a passage matching one common word still scores above zero. So a question the book
        /// cannot answer — "kubernetes helm chart ingress controller" against a MAUI book — returns
        /// passages anyway, because "controller" and "chart" happen to occur. Handed those, a small
        /// model will answer from them, which is worse than saying nothing.
        ///
        /// The gate therefore looks at the *query*, not the result: if most of its words are unknown
        /// to the corpus, the corpus does not cover the topic, and no ranking of the passages it does
        /// contain can change that.
        ///
        /// Two thirds is measured, not chosen. Against the 264-passage MAUI book, eight in-domain
        /// questions scored 1.00 down to 0.71 ("How do I wire up DI in a MAUI app?", where <c>wire</c>
        /// and <c>di</c> are absent), and eleven out-of-domain questions scored 0.00 up to 0.60
        /// ("how do I make a sourdough starter" — <c>make</c>, <c>how</c> and <c>do</c> are common
        /// enough to carry it). A half let that last one through; two thirds sits in the gap. Counting
        /// *rare* matched terms instead was tried and separates worse: the DI question has one, the
        /// sourdough one also has one.
        ///
        /// The residual error is one-sided on purpose. A legitimate question phrased with words the
        /// book never uses can be refused — recoverable, because the caller is told the library does
        /// not cover it and can rephrase. Answering from an unrelated page is not recoverable, because
        /// nothing downstream can tell it was wrong.
        /// </summary>
        public double MinimumQueryCoverage { get; init; } = 2.0 / 3.0;

        /// <summary>
        /// The share of a query's distinct, non-stopword terms that occur somewhere in the corpus.
        /// Exposed so the negative path can be stated rather than guessed: "this library does not
        /// cover that" and "nothing matched" are different messages to a user.
        /// </summary>
        public double KnownTermCoverage(string query)
        {
            var terms = QueryTerms(query);
            if (terms.Count == 0)
            {
                return 0;
            }

            var known = terms.Count(t => _documentFrequency.ContainsKey(t));
            return (double)known / terms.Count;
        }

        /// <summary>
        /// Whether this corpus knows enough of the query's words for a search to mean anything.
        ///
        /// The single source of truth for the gate: <see cref="Search"/> refuses on this, and callers
        /// use it to explain why they got nothing. Duplicating the comparison at a call site would let
        /// the two drift, and a message that contradicts the search is worse than no message.
        /// </summary>
        public bool CoversQuery(string query)
        {
            var terms = QueryTerms(query);
            if (terms.Count == 0)
            {
                return false;
            }

            var requiredKnown = (int)Math.Ceiling(terms.Count * MinimumQueryCoverage);
            return terms.Count(t => _documentFrequency.ContainsKey(t)) >= requiredKnown;
        }

        private List<string> QueryTerms(string query) =>
            string.IsNullOrWhiteSpace(query)
                ? new List<string>()
                : Tokenise(query).Distinct(StringComparer.Ordinal).ToList();

        /// <summary>
        /// Rank passages against <paramref name="query"/>, best first. Returns an empty list for an
        /// empty or all-stopword query rather than every passage at score zero — a caller that asked
        /// nothing should get nothing, not the whole book.
        /// </summary>
        public IReadOnlyList<PassageHit> Search(string query, int limit = 5)
        {
            if (string.IsNullOrWhiteSpace(query) || _passages.Count == 0)
            {
                return Array.Empty<PassageHit>();
            }

            var queryTerms = QueryTerms(query);
            if (queryTerms.Count == 0)
            {
                return Array.Empty<PassageHit>();
            }

            // The domain gate. Checked before scoring so an out-of-domain question cannot be
            // answered by accident from a passage that happens to share one common word.
            if (!CoversQuery(query))
            {
                return Array.Empty<PassageHit>();
            }

            var hits = new List<PassageHit>();

            for (var i = 0; i < _passages.Count; i++)
            {
                var score = 0.0;
                var frequencies = _termFrequencies[i];
                var length = _lengths[i];

                foreach (var term in queryTerms)
                {
                    if (!frequencies.TryGetValue(term, out var tf) || tf == 0)
                    {
                        continue;
                    }

                    score += Idf(term) * (tf * (_k1 + 1)) /
                             (tf + _k1 * (1 - _b + _b * length / _averageLength));
                }

                if (score > 0)
                {
                    hits.Add(new PassageHit(_passages[i], score));
                }
            }

            return hits
                .OrderByDescending(h => h.Score)
                // Ties broken by position so a repeated query is reproducible; an unstable order would
                // make a failing retrieval test look like a flake.
                .ThenBy(h => h.Passage.SourceTitle, StringComparer.Ordinal)
                .ThenBy(h => h.Passage.Ordinal)
                .Take(Math.Max(1, limit))
                .ToList();
        }

        /// <summary>
        /// Robertson-Sparck-Jones IDF, in the smoothed form that cannot go negative.
        ///
        /// The unsmoothed form is <c>log((N - df + 0.5) / (df + 0.5))</c>, which is negative for a
        /// term appearing in more than half the passages — meaning a passage would be *penalised* for
        /// containing a query term. Adding 1 inside the log (the Lucene form) keeps every term's
        /// contribution non-negative, so matching more query terms can never rank a passage lower.
        /// </summary>
        private double Idf(string term)
        {
            var df = _documentFrequency.GetValueOrDefault(term);
            if (df == 0)
            {
                return 0;
            }

            return Math.Log(1 + (_passages.Count - df + 0.5) / (df + 0.5));
        }

        /// <summary>
        /// Lowercase, split on anything that is not a letter or digit, drop stopwords and single
        /// characters.
        ///
        /// Splitting on punctuation rather than whitespace is what makes code text searchable: it
        /// turns <c>ConfigureAwait(false)</c> into <c>configureawait</c> and <c>false</c>, so a query
        /// for either word finds the line. Keeping single characters would index every <c>i</c> and
        /// <c>a</c> from loop variables and list markers.
        /// </summary>
        internal static List<string> Tokenise(string text)
        {
            var tokens = new List<string>();
            var current = new System.Text.StringBuilder();

            void Flush()
            {
                if (current.Length > 1)
                {
                    var token = current.ToString();
                    if (!StopWords.Contains(token))
                    {
                        tokens.Add(token);
                    }
                }

                current.Clear();
            }

            foreach (var ch in text)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    current.Append(char.ToLowerInvariant(ch));
                }
                else
                {
                    Flush();
                }
            }

            Flush();
            return tokens;
        }
    }
}
