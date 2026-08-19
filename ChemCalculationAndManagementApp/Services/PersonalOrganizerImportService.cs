using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;

namespace ChemCalculationAndManagementApp.Services;

public class PersonalOrganizerImportService
{
    private readonly PersonalOrganizerSpreadsheetReader _reader;
    private readonly PersonalOrganizerClassifier _classifier;
    private readonly PersonalOrganizerRepository _repository;

    public PersonalOrganizerImportService(
        PersonalOrganizerSpreadsheetReader reader,
        PersonalOrganizerClassifier classifier,
        PersonalOrganizerRepository repository)
    {
        _reader = reader;
        _classifier = classifier;
        _repository = repository;
    }

    public async Task<PersonalOrganizerImportResult> ImportAsync(
        string path,
        bool replaceExisting,
        CancellationToken cancellationToken = default)
    {
        return await ImportManyAsync([path], replaceExisting, cancellationToken);
    }

    public async Task<PersonalOrganizerImportResult> ImportManyAsync(
        IEnumerable<string> paths,
        bool replaceExisting,
        CancellationToken cancellationToken = default)
    {
        var records = new List<PersonalOrganizerRecord>();
        var rowCount = 0;

        foreach (var path in paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var rows = await _reader.ReadAsync(path, cancellationToken);
            rowCount += rows.Count;

            records.AddRange(rows
                .Where(r => !string.IsNullOrWhiteSpace(r.RawText))
                .SelectMany(ExpandRow)
                .Select(r => IsCuratedRow(r) ? MapCuratedRecord(r) : _classifier.Classify(r)));
        }

        if (replaceExisting)
        {
            await _repository.DeleteAllAsync();
        }

        await _repository.SaveManyAsync(records);
        return new PersonalOrganizerImportResult
        {
            ImportedCount = records.Count,
            SkippedBlankRows = Math.Max(0, rowCount - records.Count),
            Records = records
        };
    }

    private static bool IsCuratedRow(PersonalOrganizerImportRow row)
    {
        return HasCell(row, "title") &&
            HasCell(row, "kind") &&
            (HasCell(row, "rawtext") || HasCell(row, "sourcesheet") || HasCell(row, "githuburl"));
    }

    private static bool HasCell(PersonalOrganizerImportRow row, string name)
    {
        return row.Cells.Keys.Any(k => NormalizeKey(k) == NormalizeKey(name));
    }

    private static PersonalOrganizerRecord MapCuratedRecord(PersonalOrganizerImportRow row)
    {
        var rawText = ChooseFirst(row, "RawText", "Notes", "Title");
        return new PersonalOrganizerRecord
        {
            StableId = BuildStableId(row),
            Kind = NormalizeKind(ChooseFirst(row, "Kind")),
            Area = PersonalOrganizerClassifier.NormalizeArea(ChooseFirst(row, "Area", "Context", "Domain", "Category")),
            Title = Trim(ChooseFirst(row, "Title"), 240),
            Status = Trim(ChooseFirst(row, "Status"), 80),
            Priority = Trim(ChooseFirst(row, "Priority"), 40),
            Description = ChooseFirst(row, "Description", "Area"),
            Notes = ChooseFirst(row, "Notes"),
            Url = PersonalOrganizerClassifier.CleanUrl(ChooseFirst(row, "Url")),
            RepositoryUrl = PersonalOrganizerClassifier.CleanUrl(ChooseFirst(row, "RepositoryUrl", "GitHubUrl", "GithubUrl")),
            LocalPath = ChooseFirst(row, "LocalPath", "Path"),
            NextAction = ChooseFirst(row, "NextAction", "Next Action"),
            TagsCsv = ChooseFirst(row, "Tags", "TagsCsv"),
            ReviewReason = ChooseFirst(row, "ReviewReason", "Review Reason"),
            SourceSheet = Trim(ChooseFirst(row, "SourceSheet"), 120),
            SourceRow = int.TryParse(ChooseFirst(row, "SourceRow"), out var sourceRow) ? sourceRow : row.RowNumber,
            RawText = PersonalOrganizerClassifier.CleanDisplayText(rawText),
            SourceColumnsJson = System.Text.Json.JsonSerializer.Serialize(row.Cells),
            ClassificationConfidence = 1
        };
    }

    private static string BuildStableId(PersonalOrganizerImportRow row)
    {
        var sourceSheet = ChooseFirst(row, "SourceSheet");
        var sourceRow = ChooseFirst(row, "SourceRow");
        var rawText = ChooseFirst(row, "RawText", "Title");
        var source = $"{sourceSheet}|{sourceRow}|{rawText}";
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source));
        return Convert.ToHexString(bytes)[..24].ToLowerInvariant();
    }

    private static string ChooseFirst(PersonalOrganizerImportRow row, params string[] names)
    {
        foreach (var name in names)
        {
            var found = row.Cells.FirstOrDefault(c => NormalizeKey(c.Key) == NormalizeKey(name));
            if (!string.IsNullOrWhiteSpace(found.Value))
            {
                return found.Value.Trim();
            }
        }

        return string.Empty;
    }

    private static string NormalizeKind(string kind)
    {
        var known = new[]
        {
            PersonalOrganizerKinds.Project,
            PersonalOrganizerKinds.Task,
            PersonalOrganizerKinds.Plan,
            PersonalOrganizerKinds.Idea,
            PersonalOrganizerKinds.Note,
            PersonalOrganizerKinds.Link,
            PersonalOrganizerKinds.Resource,
            PersonalOrganizerKinds.Learning,
            PersonalOrganizerKinds.Media,
            PersonalOrganizerKinds.Account,
            PersonalOrganizerKinds.Contact,
            PersonalOrganizerKinds.Finance,
            PersonalOrganizerKinds.Document,
            PersonalOrganizerKinds.Unknown
        };

        return known.FirstOrDefault(k => k.Equals(kind, StringComparison.OrdinalIgnoreCase)) ?? PersonalOrganizerKinds.Unknown;
    }

    private static string NormalizeKey(string value)
    {
        return new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }

    private static string Trim(string value, int maxLength)
    {
        value = value.Trim();
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static IEnumerable<PersonalOrganizerImportRow> ExpandRow(PersonalOrganizerImportRow row)
    {
        if (row.SheetName.Equals("planning", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var cell in row.Cells.Where(c => !string.IsNullOrWhiteSpace(c.Value)))
            {
                yield return new PersonalOrganizerImportRow
                {
                    SheetName = row.SheetName,
                    RowNumber = row.RowNumber,
                    Cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["category"] = cell.Key,
                        ["title"] = cell.Value
                    }
                };
            }

            yield break;
        }

        yield return row;
    }
}
