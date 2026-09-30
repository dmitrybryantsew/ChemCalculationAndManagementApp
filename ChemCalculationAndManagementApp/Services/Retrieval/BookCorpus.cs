using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChemCalculationAndManagementApp.Services.Retrieval
{
    /// <summary>One passage in a pre-extracted corpus file.</summary>
    public sealed class BookCorpusChunk
    {
        [JsonPropertyName("page")]
        public int Page { get; set; }

        [JsonPropertyName("ordinal")]
        public int Ordinal { get; set; }

        [JsonPropertyName("text")]
        public string Text { get; set; } = string.Empty;
    }

    /// <summary>
    /// A pre-extracted book: the text of every usable page, chunked, with page numbers preserved.
    ///
    /// The PDF is not parsed here. Extraction happens ahead of time (see <c>tools/build_corpus.py</c>)
    /// and this reads its output, which keeps two hard problems apart: PDF text extraction, which is
    /// fiddly and platform-specific, and retrieval, which is the part that has to be correct. It also
    /// means the retrieval path can be tested end to end against real prose without a PDF library
    /// being present at all.
    /// </summary>
    public sealed class BookCorpusDocument
    {
        [JsonPropertyName("version")]
        public int Version { get; set; }

        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("title")]
        public string Title { get; set; } = string.Empty;

        [JsonPropertyName("sourceFile")]
        public string SourceFile { get; set; } = string.Empty;

        [JsonPropertyName("pageCount")]
        public int PageCount { get; set; }

        [JsonPropertyName("chunks")]
        public List<BookCorpusChunk> Chunks { get; set; } = new();
    }

    public static class BookCorpus
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// Parse a corpus file. Throws with a described message rather than returning null: a corpus
        /// that silently loads as empty would make retrieval look like it works while finding nothing,
        /// which is the hardest version of this bug to notice.
        /// </summary>
        public static BookCorpusDocument Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException("Corpus JSON is empty.", nameof(json));
            }

            var document = JsonSerializer.Deserialize<BookCorpusDocument>(json, Options)
                ?? throw new InvalidDataException("Corpus JSON did not contain a document.");

            if (document.Chunks.Count == 0)
            {
                throw new InvalidDataException(
                    $"Corpus '{document.Id}' contains no chunks; it was probably truncated during write.");
            }

            return document;
        }

        public static BookCorpusDocument Load(string path) =>
            Parse(File.ReadAllText(path));

        /// <summary>
        /// Flatten a corpus into the passages the index consumes. The passage id is
        /// <c>bookId:page:ordinal</c>, which is stable across rebuilds and is what a citation shows,
        /// so a user can open the page and check the answer.
        /// </summary>
        public static IReadOnlyList<IndexedPassage> ToPassages(BookCorpusDocument document)
        {
            if (document is null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            return document.Chunks
                .Select(chunk => new IndexedPassage(
                    $"{document.Id}:{chunk.Page}:{chunk.Ordinal}",
                    chunk.Text,
                    document.Title,
                    chunk.Page,
                    chunk.Ordinal))
                .ToList();
        }
    }
}
