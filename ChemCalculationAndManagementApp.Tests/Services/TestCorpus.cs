using System;
using System.IO;

namespace ChemCalculationAndManagementApp.Tests.Services
{
    /// <summary>
    /// Finds the pre-extracted book corpora that the retrieval tests assert against.
    ///
    /// The corpora are generated artefacts (<c>python tools/build_corpus.py</c>, reading the PDFs in
    /// <c>E:\Games\Books\C#</c>) and are deliberately not committed, so the tests that need them have
    /// to locate them relative to the repository rather than assume a path.
    ///
    /// A missing corpus throws instead of skipping. A skipped test lets the suite go green on a
    /// machine where retrieval was never exercised, which is the failure mode this project keeps
    /// hitting: a passing test that proves nothing.
    /// </summary>
    internal static class TestCorpus
    {
        /// <summary>The .NET MAUI Enterprise Application Patterns book — 106 pages, on-topic for this app.</summary>
        public const string MauiBookFileName = "enterprise-application-patterns-using-net-maui.json";

        /// <summary>Walks up from the test binary until the repo's <c>tools/corpus</c> appears.</summary>
        public static string Locate(string fileName)
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);

            while (directory is not null)
            {
                var candidate = Path.Combine(directory.FullName, "tools", "corpus", fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }

            throw new FileNotFoundException(
                $"The retrieval corpus '{fileName}' was not found. It is required for this test — " +
                "generate it with `python tools/build_corpus.py` (it reads the PDFs from " +
                "E:\\Games\\Books\\C#). Expected at tools/corpus/{fileName} somewhere above the " +
                $"test output directory ({AppContext.BaseDirectory}).");
        }

        /// <summary>The directory holding the corpora, for tests that point a library at it.</summary>
        public static string LocateDirectory() =>
            Path.GetDirectoryName(Locate(MauiBookFileName))
            ?? throw new InvalidOperationException("Corpus path had no directory.");
    }
}
