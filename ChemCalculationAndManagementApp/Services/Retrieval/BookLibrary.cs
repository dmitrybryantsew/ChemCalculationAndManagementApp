using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ChemCalculationAndManagementApp.Services.Retrieval
{
    /// <summary>
    /// One passage of book text, with enough provenance for the user to check it.
    /// </summary>
    /// <param name="BookId">Stable corpus id, e.g. <c>enterprise-application-patterns-using-net-maui</c>.</param>
    /// <param name="BookTitle">Human-readable title, shown in the citation.</param>
    /// <param name="Page">Page the passage came from. A citation the user cannot check is worse than none.</param>
    /// <param name="Text">The passage itself.</param>
    public sealed record BookPassage(string BookId, string BookTitle, int Page, string Text);

    /// <summary>
    /// The result of a library search.
    ///
    /// <see cref="CoversQuery"/> is separate from <see cref="Passages"/> because the two empty results
    /// mean different things to a user: "your library does not cover that" is an answer, while
    /// "nothing matched those words" invites a rephrase. Collapsing them makes the agent say "I
    /// couldn't find that in your books" about a question the books were never really asked.
    /// </summary>
    public sealed class BookSearchResult
    {
        public IReadOnlyList<BookPassage> Passages { get; init; } = Array.Empty<BookPassage>();

        /// <summary>
        /// False when the library knows too few of the query's words to have an opinion about it.
        /// See <see cref="Bm25Index.MinimumQueryCoverage"/> for why this gate exists.
        /// </summary>
        public bool CoversQuery { get; init; } = true;

        public int BookCount { get; init; }

        public int PassageCount { get; init; }
    }

    /// <summary>
    /// The books the app can search, loaded from pre-extracted corpus files.
    ///
    /// Deliberately free of MAUI APIs: directories are passed in, so this class can be built and
    /// tested under plain <c>net9.0</c> against a temporary folder, and the platform-specific
    /// question of *where* the folder is lives in one place in the composition root instead of
    /// being smeared through the retrieval logic.
    ///
    /// Loading is lazy and cached, because building a BM25 index over a thousand-page book costs
    /// real time on a phone and nothing should pay for it until something asks a question.
    /// </summary>
    public sealed class BookLibrary
    {
        private readonly IReadOnlyList<string> _directories;
        private readonly object _sync = new();

        private Bm25Index? _index;
        private IReadOnlyList<BookCorpusDocument> _documents = Array.Empty<BookCorpusDocument>();
        private IReadOnlyList<string> _loadErrors = Array.Empty<string>();

        public BookLibrary(IEnumerable<string> directories)
        {
            if (directories is null)
            {
                throw new ArgumentNullException(nameof(directories));
            }

            _directories = directories
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>Where the library looks. Surfaced so the UI can tell the user where to put a file.</summary>
        public IReadOnlyList<string> Directories => _directories;

        public int BookCount
        {
            get { EnsureLoaded(); return _documents.Count; }
        }

        public int PassageCount
        {
            get { EnsureLoaded(); return _index!.PassageCount; }
        }

        /// <summary>
        /// Files that were found but could not be read, with the reason.
        ///
        /// Surfaced rather than swallowed: a corpus that fails to parse silently would present as
        /// "the app can't find anything in my book", which reads like a retrieval bug and is not one.
        /// </summary>
        public IReadOnlyList<string> LoadErrors
        {
            get { EnsureLoaded(); return _loadErrors; }
        }

        /// <summary>
        /// Rescans the directories. Call after importing, or when the user may have copied a file in
        /// while the app was running.
        /// </summary>
        public void Reload()
        {
            lock (_sync)
            {
                _index = null;
                _documents = Array.Empty<BookCorpusDocument>();
                _loadErrors = Array.Empty<string>();
            }

            EnsureLoaded();
        }

        public BookSearchResult Search(string query, int limit = 3)
        {
            EnsureLoaded();

            var index = _index!;

            if (string.IsNullOrWhiteSpace(query) || index.PassageCount == 0)
            {
                return new BookSearchResult
                {
                    Passages = Array.Empty<BookPassage>(),
                    // An empty library does not "cover" anything, but saying so would be misleading;
                    // the caller distinguishes the two by BookCount.
                    CoversQuery = index.PassageCount > 0,
                    BookCount = _documents.Count,
                    PassageCount = index.PassageCount
                };
            }

            var hits = index.Search(query, limit);

            return new BookSearchResult
            {
                Passages = hits.Select(h => new BookPassage(
                        BookIdOf(h.Passage.Id),
                        h.Passage.SourceTitle,
                        h.Passage.Page,
                        h.Passage.Text))
                    .ToList(),
                CoversQuery = index.CoversQuery(query),
                BookCount = _documents.Count,
                PassageCount = index.PassageCount
            };
        }

        /// <summary>
        /// Recovers the book id from a passage id of the form <c>bookId:page:ordinal</c>.
        ///
        /// Everything but the last two segments, rather than segment zero: a corpus id containing a
        /// colon would otherwise silently truncate to the wrong book, and a citation that names the
        /// wrong book is the one kind of wrong answer a user cannot notice.
        /// </summary>
        private static string BookIdOf(string passageId)
        {
            var parts = passageId.Split(':');
            return parts.Length <= 2 ? passageId : string.Join(":", parts.Take(parts.Length - 2));
        }

        /// <summary>
        /// Copies a corpus file into the library and rescans. Returns the book's id.
        ///
        /// The file is parsed before it is copied. A malformed corpus that lands in the library is
        /// indistinguishable from a broken library, so the failure belongs at the moment of import
        /// where it can name the file, not later where it can only produce silence.
        /// </summary>
        public string Import(string corpusJsonPath)
        {
            if (string.IsNullOrWhiteSpace(corpusJsonPath))
            {
                throw new ArgumentException("No corpus file given.", nameof(corpusJsonPath));
            }

            if (!File.Exists(corpusJsonPath))
            {
                throw new FileNotFoundException("Corpus file not found.", corpusJsonPath);
            }

            using var stream = File.OpenRead(corpusJsonPath);
            return Import(stream);
        }

        /// <summary>
        /// Imports from a stream, which is the form the file picker actually produces.
        ///
        /// On Android a picked file arrives as a <c>content://</c> URI, and <c>FullPath</c> is not
        /// guaranteed to be something <c>File.Copy</c> can open — so the caller must hand over the
        /// stream it can read rather than a path that may not exist as a file.
        ///
        /// Buffered rather than streamed, because parsing has to happen before anything is written:
        /// a few hundred KB to a few MB is an affordable price for never putting a broken corpus in
        /// the library. The target name comes from the parsed document's id, not the picked file's
        /// name, so re-importing a book replaces it instead of accumulating copies.
        /// </summary>
        public string Import(Stream content)
        {
            if (content is null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            if (_directories.Count == 0)
            {
                throw new InvalidOperationException(
                    "The book library has no directory to import into.");
            }

            string json;
            using (var buffer = new MemoryStream())
            {
                content.CopyTo(buffer);
                json = System.Text.Encoding.UTF8.GetString(buffer.ToArray());
            }

            var document = BookCorpus.Parse(json);

            var targetDirectory = _directories[0];
            Directory.CreateDirectory(targetDirectory);

            var target = Path.Combine(targetDirectory, $"{document.Id}.json");
            File.WriteAllText(target, json);

            Reload();
            return document.Id;
        }

        private void EnsureLoaded()
        {
            if (_index is not null)
            {
                return;
            }

            lock (_sync)
            {
                if (_index is not null)
                {
                    return;
                }

                var documents = new List<BookCorpusDocument>();
                var errors = new List<string>();

                foreach (var directory in _directories)
                {
                    if (!Directory.Exists(directory))
                    {
                        continue;
                    }

                    foreach (var file in Directory.EnumerateFiles(directory, "*.json")
                                 .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    {
                        try
                        {
                            documents.Add(BookCorpus.Load(file));
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
                        }
                    }
                }

                _documents = documents;
                _loadErrors = errors;
                _index = new Bm25Index(documents.SelectMany(BookCorpus.ToPassages));
            }
        }
    }
}
