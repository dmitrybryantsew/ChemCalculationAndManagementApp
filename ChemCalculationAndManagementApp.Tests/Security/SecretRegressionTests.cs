using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Security;

public class SecretRegressionTests
{
    [Fact]
    public void SourceFiles_DoNotContainKnownSecretKeyPatterns()
    {
        var root = FindRepositoryRoot();
        var patterns = new[] { "sk-or-" + "v1-", "GOC" + "SPX-" };
        var files = EnumerateSourceFiles(root)
            .Where(path => !IsUnderIgnoredDirectory(path, root))
            .ToList();

        var hits = files
            .SelectMany(file => patterns
                .Where(pattern => File.ReadAllText(file).Contains(pattern, StringComparison.Ordinal))
                .Select(pattern => Path.GetRelativePath(root, file)))
            .Distinct()
            .ToList();

        hits.Should().BeEmpty();
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ChemCalculationAndManagementApp.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Could not find repository root.");
    }

    private static IEnumerable<string> EnumerateSourceFiles(string root)
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".xaml", ".json", ".txt", ".md"
        };

        return Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(path => extensions.Contains(Path.GetExtension(path)));
    }

    private static bool IsUnderIgnoredDirectory(string path, string root)
    {
        var relative = Path.GetRelativePath(root, path);
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Contains("bin", StringComparer.OrdinalIgnoreCase) ||
            parts.Contains("obj", StringComparer.OrdinalIgnoreCase) ||
            parts.Contains(".git", StringComparer.OrdinalIgnoreCase) ||
            parts.Contains("rpbuild", StringComparer.OrdinalIgnoreCase) ||
            string.Equals(relative, "RP_SYSTEM_TEST_PLAN.md", StringComparison.OrdinalIgnoreCase);
    }
}
