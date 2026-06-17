namespace ChemCalculationAndManagementApp.Models;

public sealed class PersonalOrganizerImportRow
{
    public string SheetName { get; init; } = string.Empty;

    public int RowNumber { get; init; }

    public Dictionary<string, string> Cells { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public string RawText => string.Join(" | ", Cells.Values.Where(v => !string.IsNullOrWhiteSpace(v)));
}

public sealed class PersonalOrganizerImportResult
{
    public int ImportedCount { get; init; }

    public int SkippedBlankRows { get; init; }

    public IReadOnlyList<PersonalOrganizerRecord> Records { get; init; } = [];
}
