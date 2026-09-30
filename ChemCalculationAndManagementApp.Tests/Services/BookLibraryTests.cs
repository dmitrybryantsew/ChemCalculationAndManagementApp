using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ChemCalculationAndManagementApp.Services.Retrieval;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// The library that owns the corpora on disk.
    ///
    /// These run against a temporary directory and hand-written corpora, so they pin the *file*
    /// behaviour — scanning, reloading, importing, and what happens to a file that does not parse —
    /// rather than the ranking, which <see cref="Bm25IndexTests"/> already covers.
    /// </summary>
    public sealed class BookLibraryTests : IDisposable
    {
        private readonly string _directory;

        public BookLibraryTests()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "chemlib-tests-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(_directory);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
                // A leaked temp directory is not worth failing a test run over.
            }
        }

        private static string Serialize(string id, string title, params (int Page, string Text)[] chunks) =>
            JsonSerializer.Serialize(new BookCorpusDocument
            {
                Version = 1,
                Id = id,
                Title = title,
                SourceFile = id + ".pdf",
                PageCount = chunks.Length,
                Chunks = chunks
                    .Select((c, i) => new BookCorpusChunk { Page = c.Page, Ordinal = i, Text = c.Text })
                    .ToList()
            });

        private string WriteCorpus(string fileName, string id, string title, params (int, string)[] chunks)
        {
            var path = Path.Combine(_directory, fileName);
            File.WriteAllText(path, Serialize(id, title, chunks));
            return path;
        }

        [Fact]
        public void MissingDirectory_LoadsAsAnEmptyLibraryRatherThanThrowing()
        {
            // The folder is created best-effort at startup and may legitimately be absent — a device
            // where the app has never been given a book. That is an empty library, not an error.
            var library = new BookLibrary(new[] { Path.Combine(_directory, "does-not-exist") });

            library.BookCount.Should().Be(0);
            library.PassageCount.Should().Be(0);
            library.LoadErrors.Should().BeEmpty();

            var result = library.Search("anything at all");
            result.Passages.Should().BeEmpty();
            result.CoversQuery.Should().BeFalse("an empty corpus cannot cover a question");
        }

        [Fact]
        public void LoadsACorpusAndFindsAPassageInItWithItsPage()
        {
            WriteCorpus("maui.json", "maui", "MAUI Book",
                (12, "Views are declared in XAML and bound to a view model."),
                (41, "MauiNavigationService is registered with AddSingleton in MauiProgram."),
                (77, "Handlers translate cross-platform controls into native ones."));

            var library = new BookLibrary(new[] { _directory });

            library.BookCount.Should().Be(1);
            library.PassageCount.Should().Be(3);

            var result = library.Search("How is MauiNavigationService registered?");

            result.Passages.Should().NotBeEmpty();
            result.Passages[0].Page.Should().Be(41);
            result.Passages[0].BookId.Should().Be("maui");
            result.Passages[0].BookTitle.Should().Be("MAUI Book");
            result.Passages[0].Text.Should().Contain("AddSingleton");
        }

        [Fact]
        public void AMalformedFileIsReportedAndDoesNotHideTheGoodOne()
        {
            // The important half is that one bad file does not take the library down with it, and the
            // other half is that the failure is *visible* — otherwise it surfaces as "the app can't
            // find anything in my book", which reads like a retrieval bug.
            File.WriteAllText(Path.Combine(_directory, "broken.json"), "{ this is not json");
            WriteCorpus("good.json", "good", "Good Book", (5, "dependency injection with AddSingleton"));

            var library = new BookLibrary(new[] { _directory });

            library.BookCount.Should().Be(1);
            library.LoadErrors.Should().HaveCount(1);
            library.LoadErrors[0].Should().Contain("broken.json");
            library.Search("AddSingleton dependency injection").Passages.Should().NotBeEmpty();
        }

        [Fact]
        public void Reload_SeesAFileCopiedInAfterTheFirstLoad()
        {
            // The device workflow: the app is running, a corpus is pushed into the folder, and the
            // library has to notice without a restart.
            var library = new BookLibrary(new[] { _directory });

            library.BookCount.Should().Be(0);

            WriteCorpus("late.json", "late", "Late Book", (3, "AddSingleton registers a singleton service"));

            library.Reload();

            library.BookCount.Should().Be(1);
            library.Search("AddSingleton singleton service").Passages.Should().NotBeEmpty();
        }

        [Fact]
        public void Import_ValidatesTheFileAndCopiesItIntoTheLibrary()
        {
            var source = Path.Combine(_directory, "incoming.json");
            File.WriteAllText(source, Serialize("imported", "Imported Book",
                (9, "Dependency injection is configured in MauiProgram with AddSingleton.")));

            var library = new BookLibrary(new[] { Path.Combine(_directory, "library") });

            var id = library.Import(source);

            id.Should().Be("imported");
            library.BookCount.Should().Be(1);
            File.Exists(Path.Combine(_directory, "library", "imported.json")).Should().BeTrue();
        }

        [Fact]
        public void Import_RefusesAMalformedFileAndLeavesTheLibraryUntouched()
        {
            // Parsing before copying is the point: a bad corpus that lands in the library is
            // indistinguishable from a broken library, and the error can no longer name the file.
            var source = Path.Combine(_directory, "incoming.json");
            File.WriteAllText(source, "{ not a corpus }");

            var library = new BookLibrary(new[] { Path.Combine(_directory, "library") });

            var act = () => library.Import(source);

            act.Should().Throw<JsonException>();
            library.BookCount.Should().Be(0);
            Directory.Exists(Path.Combine(_directory, "library")).Should().BeFalse(
                "nothing should have been written");
        }

        [Fact]
        public void Import_WithNoDirectory_RefusesRatherThanSilentlyDoingNothing()
        {
            var source = Path.Combine(_directory, "incoming.json");
            File.WriteAllText(source, Serialize("x", "X", (1, "text here")));

            var library = new BookLibrary(Array.Empty<string>());

            var act = () => library.Import(source);

            act.Should().Throw<InvalidOperationException>();
        }

        [Fact]
        public void Import_FromAStream_StoresTheBookUnderItsOwnId()
        {
            // The form the file picker produces. Android hands back a content:// URI whose FullPath is
            // not necessarily a readable file, so the stream is the only thing the caller can trust.
            var library = new BookLibrary(new[] { Path.Combine(_directory, "library") });
            var json = Serialize("picked-book", "Picked Book", (7, "AddSingleton registers a singleton"));

            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));

            var id = library.Import(stream);

            id.Should().Be("picked-book");
            library.BookCount.Should().Be(1);

            // Named from the document id, not the picked file name, so re-importing replaces rather
            // than accumulating "book (1).json".
            File.Exists(Path.Combine(_directory, "library", "picked-book.json")).Should().BeTrue();
        }

        [Fact]
        public void Import_FromAStream_RefusesMalformedContentAndWritesNothing()
        {
            var library = new BookLibrary(new[] { Path.Combine(_directory, "library") });

            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{ not a corpus }"));

            var act = () => library.Import(stream);

            act.Should().Throw<JsonException>();
            library.BookCount.Should().Be(0);
            Directory.Exists(Path.Combine(_directory, "library")).Should().BeFalse();
        }

        [Fact]
        public void Import_FromAStream_ReplacesABookImportedTwice()
        {
            // Re-importing an updated corpus must not leave two copies of the same book searchable —
            // every passage would be indexed twice and every query would return it twice.
            var library = new BookLibrary(new[] { Path.Combine(_directory, "library") });

            using (var first = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
                Serialize("same-book", "Same Book", (1, "first version of the text")))))
            {
                library.Import(first);
            }

            using (var second = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
                Serialize("same-book", "Same Book", (1, "second version of the text")))))
            {
                library.Import(second);
            }

            library.BookCount.Should().Be(1);
            library.PassageCount.Should().Be(1);
            library.Search("second version").Passages.Should().HaveCount(1);
        }

        [Fact]
        public void MultipleCorpora_AreSearchedTogetherAndCitationsNameTheRightBook()
        {
            WriteCorpus("a.json", "book-a", "Book A", (10, "navigation service registration with AddSingleton"));
            WriteCorpus("b.json", "book-b", "Book B", (20, "baking bread requires a sourdough starter"));

            var library = new BookLibrary(new[] { _directory });

            library.BookCount.Should().Be(2);
            library.PassageCount.Should().Be(2);

            var result = library.Search("AddSingleton navigation registration");

            result.Passages.Should().HaveCount(1);
            result.Passages[0].BookId.Should().Be("book-a");
            result.Passages[0].BookTitle.Should().Be("Book A");
        }

        [Fact]
        public void LoadedPassages_KeepDistinctPagesAcrossCorpora()
        {
            // Ids are the only thing identifying a passage, and two books both have a page 1. If the
            // ids collided, a citation would point at the wrong book.
            WriteCorpus("a.json", "book-a", "Book A", (1, "AddSingleton in the container"));
            WriteCorpus("b.json", "book-b", "Book B", (1, "AddSingleton in the container"));

            var library = new BookLibrary(new[] { _directory });
            var result = library.Search("AddSingleton container");

            result.Passages.Should().HaveCount(2);
            result.Passages.Select(p => p.BookId).Should().BeEquivalentTo(new[] { "book-a", "book-b" });
        }
    }
}
