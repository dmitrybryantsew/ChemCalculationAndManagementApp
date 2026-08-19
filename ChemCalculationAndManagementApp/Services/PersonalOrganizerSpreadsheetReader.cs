using ChemCalculationAndManagementApp.Models;
using System.IO.Compression;
using System.Xml.Linq;

namespace ChemCalculationAndManagementApp.Services;

public class PersonalOrganizerSpreadsheetReader
{
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    public async Task<IReadOnlyList<PersonalOrganizerImportRow>> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            return await ReadCsvAsync(path, cancellationToken);
        }

        if (extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return ReadXlsx(path);
        }

        throw new NotSupportedException($"Unsupported organizer import file type: {extension}");
    }

    private static async Task<IReadOnlyList<PersonalOrganizerImportRow>> ReadCsvAsync(string path, CancellationToken cancellationToken)
    {
        var lines = await File.ReadAllLinesAsync(path, cancellationToken);
        if (lines.Length == 0)
        {
            return [];
        }

        var firstLine = ParseCsvLine(lines[0]);
        var hasStructuredHeader = LooksLikeHeaderRow(Path.GetFileNameWithoutExtension(path), firstLine);
        var headers = hasStructuredHeader
            ? firstLine
            : Enumerable.Range(1, firstLine.Count).Select(i => $"Column{i}").ToList();
        var rows = new List<PersonalOrganizerImportRow>();
        for (var i = hasStructuredHeader ? 1 : 0; i < lines.Length; i++)
        {
            var values = ParseCsvLine(lines[i]);
            var cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < Math.Max(headers.Count, values.Count); c++)
            {
                var header = c < headers.Count && !string.IsNullOrWhiteSpace(headers[c]) ? headers[c] : $"Column{c + 1}";
                var value = c < values.Count ? values[c] : string.Empty;
                cells[header] = value;
            }

            if (cells.Values.Any(v => !string.IsNullOrWhiteSpace(v)))
            {
                rows.Add(new PersonalOrganizerImportRow { SheetName = Path.GetFileNameWithoutExtension(path), RowNumber = i + 1, Cells = cells });
            }
        }

        return rows;
    }

    private static IReadOnlyList<PersonalOrganizerImportRow> ReadXlsx(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var sharedStrings = ReadSharedStrings(archive);
        var workbook = ReadXml(archive, "xl/workbook.xml");
        var relationships = ReadXml(archive, "xl/_rels/workbook.xml.rels");
        var rows = new List<PersonalOrganizerImportRow>();

        foreach (var sheet in workbook.Root?.Element(MainNs + "sheets")?.Elements(MainNs + "sheet") ?? [])
        {
            var name = sheet.Attribute("name")?.Value ?? "Sheet";
            var relId = sheet.Attribute(RelNs + "id")?.Value;
            if (string.IsNullOrWhiteSpace(relId))
            {
                continue;
            }

            var target = relationships.Root?
                .Elements(PackageRelNs + "Relationship")
                .FirstOrDefault(r => string.Equals(r.Attribute("Id")?.Value, relId, StringComparison.Ordinal))
                ?.Attribute("Target")?.Value;
            if (string.IsNullOrWhiteSpace(target))
            {
                continue;
            }

            var sheetPath = target.StartsWith("/", StringComparison.Ordinal) ? target.TrimStart('/') : $"xl/{target}";
            sheetPath = sheetPath.Replace('\\', '/');
            var sheetXml = ReadXml(archive, sheetPath);
            rows.AddRange(ReadSheetRows(sheetXml, name, sharedStrings));
        }

        return rows;
    }

    private static IReadOnlyList<PersonalOrganizerImportRow> ReadSheetRows(XDocument sheetXml, string sheetName, IReadOnlyList<string> sharedStrings)
    {
        var rawRows = new List<(int RowNumber, Dictionary<int, string> Cells)>();
        foreach (var row in sheetXml.Descendants(MainNs + "row"))
        {
            var rowNumber = int.TryParse(row.Attribute("r")?.Value, out var parsedRow) ? parsedRow : rawRows.Count + 1;
            var cells = new Dictionary<int, string>();
            foreach (var cell in row.Elements(MainNs + "c"))
            {
                var reference = cell.Attribute("r")?.Value ?? string.Empty;
                var columnIndex = GetColumnIndex(reference);
                cells[columnIndex] = ReadCellValue(cell, sharedStrings);
            }

            rawRows.Add((rowNumber, cells));
        }

        if (rawRows.Count == 0)
        {
            return [];
        }

        var headerRow = rawRows.FirstOrDefault(r => r.Cells.Values.Any(v => !string.IsNullOrWhiteSpace(v)));
        var hasStructuredHeader = headerRow.Cells.Count > 1 && LooksLikeHeaderRow(sheetName, headerRow.Cells.Values);
        var headers = hasStructuredHeader
            ? headerRow.Cells.ToDictionary(
                c => c.Key,
                c => string.IsNullOrWhiteSpace(c.Value) ? $"Column{c.Key}" : c.Value.Trim())
            : [];

        var result = new List<PersonalOrganizerImportRow>();
        foreach (var row in rawRows.Where(r => !hasStructuredHeader || r.RowNumber != headerRow.RowNumber))
        {
            var mapped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var cell in row.Cells.OrderBy(c => c.Key))
            {
                var header = headers.TryGetValue(cell.Key, out var name) ? name : $"Column{cell.Key}";
                mapped[header] = cell.Value;
            }

            if (mapped.Values.Any(v => !string.IsNullOrWhiteSpace(v)))
            {
                result.Add(new PersonalOrganizerImportRow { SheetName = sheetName, RowNumber = row.RowNumber, Cells = mapped });
            }
        }

        return result;
    }

    private static bool LooksLikeHeaderRow(string sheetName, IEnumerable<string> values)
    {
        if (sheetName.Equals("planning", StringComparison.OrdinalIgnoreCase) ||
            sheetName.Equals("MyProjects", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var nonBlank = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).ToList();
        if (nonBlank.Count == 0 || nonBlank.Any(v => v.Contains("://", StringComparison.Ordinal)))
        {
            return false;
        }

        var knownHeaderWords = new[]
        {
            "name", "project", "description", "github", "location", "status", "priority",
            "notes", "comments", "url", "link", "using", "apps", "work", "random",
            "model", "models", "api", "area", "context", "domain", "category"
        };

        var headerLikeCount = nonBlank.Count(v =>
            v.Length <= 40 &&
            knownHeaderWords.Any(word => v.Contains(word, StringComparison.OrdinalIgnoreCase)));

        return headerLikeCount >= Math.Min(2, nonBlank.Count);
    }

    private static IReadOnlyList<string> ReadSharedStrings(ZipArchive archive)
    {
        var entry = archive.GetEntry("xl/sharedStrings.xml");
        if (entry == null)
        {
            return [];
        }

        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        return doc.Descendants(MainNs + "si")
            .Select(si => string.Concat(si.Descendants(MainNs + "t").Select(t => t.Value)))
            .ToList();
    }

    private static XDocument ReadXml(ZipArchive archive, string path)
    {
        var entry = archive.GetEntry(path) ?? throw new InvalidOperationException($"Missing XLSX part: {path}");
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static string ReadCellValue(XElement cell, IReadOnlyList<string> sharedStrings)
    {
        var type = cell.Attribute("t")?.Value;
        if (type == "inlineStr")
        {
            return string.Concat(cell.Descendants(MainNs + "t").Select(t => t.Value)).Trim();
        }

        var raw = cell.Element(MainNs + "v")?.Value ?? string.Empty;
        if (type == "s" && int.TryParse(raw, out var sharedIndex) && sharedIndex >= 0 && sharedIndex < sharedStrings.Count)
        {
            return sharedStrings[sharedIndex].Trim();
        }

        return raw.Trim();
    }

    private static int GetColumnIndex(string cellReference)
    {
        var letters = new string(cellReference.TakeWhile(char.IsLetter).ToArray());
        if (string.IsNullOrWhiteSpace(letters))
        {
            return 1;
        }

        var index = 0;
        foreach (var ch in letters.ToUpperInvariant())
        {
            index = (index * 26) + ch - 'A' + 1;
        }

        return index;
    }

    private static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"' && inQuotes && i + 1 < line.Length && line[i + 1] == '"')
            {
                current.Append('"');
                i++;
            }
            else if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == ',' && !inQuotes)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        result.Add(current.ToString());
        return result;
    }
}
