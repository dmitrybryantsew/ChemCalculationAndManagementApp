using ChemCalculationAndManagementApp.Models;
using Newtonsoft.Json;
using System.Text.RegularExpressions;

namespace ChemCalculationAndManagementApp.Services;

public class PersonalOrganizerClassifier
{
    private static readonly Regex UrlRegex = new(@"https?://[^\s,;]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex GithubRegex = new(@"https?://(?:www\.)?github\.com/[^\s,;]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] SecretWords =
    [
        "password", "pass", "login", "token", "api key", "apikey", "secret",
        "recovery", "seed phrase", "private key", "2fa", "otp"
    ];

    public PersonalOrganizerRecord Classify(PersonalOrganizerImportRow row)
    {
        var raw = row.RawText.Trim();
        var lower = raw.ToLowerInvariant();
        var headers = row.Cells.Keys.Select(k => k.ToLowerInvariant()).ToArray();
        var isSensitive = ContainsAny(lower, SecretWords) || headers.Any(h => ContainsAny(h, SecretWords));
        var githubUrl = CleanUrl(GithubRegex.Match(raw).Value);
        var firstUrl = CleanUrl(UrlRegex.Match(raw).Value);
        var sheet = row.SheetName.ToLowerInvariant();

        var record = new PersonalOrganizerRecord
        {
            StableId = BuildStableId(row),
            SourceSheet = row.SheetName,
            SourceRow = row.RowNumber,
            SourceColumnsJson = JsonConvert.SerializeObject(row.Cells),
            RawText = CleanDisplayText(raw),
            IsSensitive = isSensitive,
            Area = InferArea(row),
            Title = ChooseTitle(row),
            Description = CleanDisplayText(ChooseFirst(row, "description", "desc", "about", "details", "whatitcandono", "whatitcandonow")),
            Notes = CleanDisplayText(ChooseFirst(row, "notes", "note", "comment", "comments", "progress", "whatcanido", "whatcanidoimprove")),
            Status = NormalizeStatus(ChooseFirst(row, "status", "state", "progress")),
            Priority = ChooseFirst(row, "priority", "prio"),
            Url = firstUrl,
            RepositoryUrl = githubUrl
        };

        AddTag(record, NormalizeTag(row.SheetName));

        if (isSensitive)
        {
            record.Kind = PersonalOrganizerKinds.Account;
            record.Area = PersonalOrganizerAreas.Admin;
            record.ClassificationConfidence = 0.8;
            return record;
        }

        if (sheet.Contains("music"))
        {
            record.Kind = PersonalOrganizerKinds.Media;
            record.ClassificationConfidence = 0.86;
            return record;
        }

        if (IsToolOrReferenceSheet(sheet))
        {
            record.Kind = PersonalOrganizerKinds.Resource;
            record.ClassificationConfidence = string.IsNullOrWhiteSpace(firstUrl) ? 0.72 : 0.9;
            if (!string.IsNullOrWhiteSpace(githubUrl))
            {
                AddTag(record, "github");
            }

            return record;
        }

        if (!string.IsNullOrWhiteSpace(githubUrl) || ContainsAny(lower, "github", "repo", "repository", "source code"))
        {
            record.Kind = PersonalOrganizerKinds.Project;
            record.ClassificationConfidence = string.IsNullOrWhiteSpace(githubUrl) ? 0.72 : 0.95;
            AddTag(record, "github");
            return record;
        }

        if (sheet.Contains("coding") ||
            sheet.Contains("gamedev") ||
            sheet.Contains("ml_projects") ||
            ContainsAny(lower, "project", "app", "prototype", "mvp", "feature", "roadmap", "plugin"))
        {
            record.Kind = PersonalOrganizerKinds.Project;
            record.ClassificationConfidence = 0.74;
            return record;
        }

        if (sheet.Contains("language") ||
            sheet.Contains("leetcode") ||
            ContainsAny(lower, "course", "lesson", "tutorial", "learn", "изучать", "урок", "open cad", "открытый кад"))
        {
            record.Kind = PersonalOrganizerKinds.Learning;
            record.Area = PersonalOrganizerAreas.Study;
            record.ClassificationConfidence = 0.8;
            return record;
        }

        if (sheet.Contains("engeneering") && ContainsAny(lower, "собрать", "рассмотреть", "делать"))
        {
            record.Kind = PersonalOrganizerKinds.Idea;
            record.ClassificationConfidence = 0.72;
            return record;
        }

        if (ContainsAny(lower, "todo", "to do", "next action", "fix", "implement", "finish", "continue", "add ", "call ", "email ", "надо", "нужно"))
        {
            record.Kind = PersonalOrganizerKinds.Task;
            record.ClassificationConfidence = 0.78;
            return record;
        }

        if (sheet.Contains("planning") && ContainsAny(lower, "game", "app", "terrain", "map", "model", "voice"))
        {
            record.Kind = PersonalOrganizerKinds.Idea;
            record.ClassificationConfidence = 0.72;
            return record;
        }

        if (ContainsAny(lower, "idea", "want to", "maybe", "someday", "надо бы"))
        {
            record.Kind = PersonalOrganizerKinds.Idea;
            record.ClassificationConfidence = 0.68;
            return record;
        }

        if (IsResourceSheet(sheet))
        {
            record.Kind = PersonalOrganizerKinds.Resource;
            record.ClassificationConfidence = string.IsNullOrWhiteSpace(firstUrl) ? 0.65 : 0.88;
            return record;
        }

        if (ContainsAny(lower, "plan", "future", "someday", "goal", "idea", "want to"))
        {
            record.Kind = PersonalOrganizerKinds.Plan;
            record.ClassificationConfidence = 0.68;
            return record;
        }

        if (ContainsAny(lower, "invoice", "payment", "bank", "card", "budget", "price", "cost"))
        {
            record.Kind = PersonalOrganizerKinds.Finance;
            record.Area = PersonalOrganizerAreas.Finance;
            record.ClassificationConfidence = 0.7;
            return record;
        }

        if (ContainsAny(lower, "doc", "document", "pdf", "manual", "spec"))
        {
            record.Kind = PersonalOrganizerKinds.Document;
            record.ClassificationConfidence = 0.7;
            return record;
        }

        if (!string.IsNullOrWhiteSpace(firstUrl))
        {
            record.Kind = PersonalOrganizerKinds.Link;
            record.ClassificationConfidence = 0.82;
            return record;
        }

        record.Kind = string.IsNullOrWhiteSpace(raw) ? PersonalOrganizerKinds.Unknown : PersonalOrganizerKinds.Note;
        record.ClassificationConfidence = record.Kind == PersonalOrganizerKinds.Note ? 0.55 : 0;
        return record;
    }

    private static string BuildStableId(PersonalOrganizerImportRow row)
    {
        var source = $"{row.SheetName}|{row.RowNumber}|{row.RawText}";
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source));
        return Convert.ToHexString(bytes)[..24].ToLowerInvariant();
    }

    private static string ChooseTitle(PersonalOrganizerImportRow row)
    {
        var title = ChooseFirst(row, "title", "name", "project", "task", "thing", "item", "repo", "repository");
        if (!string.IsNullOrWhiteSpace(title))
        {
            return Trim(title, 240);
        }

        var firstValue = row.Cells.Values
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v) && !UrlRegex.IsMatch(v)) ??
            row.Cells.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ??
            row.RawText;
        return Trim(CleanDisplayText(firstValue), 240);
    }

    public static string InferArea(PersonalOrganizerImportRow row)
    {
        var explicitArea = ChooseFirst(row, "area", "context", "domain", "category");
        if (!string.IsNullOrWhiteSpace(explicitArea))
        {
            return NormalizeArea(explicitArea);
        }

        var text = $"{row.SheetName} | {row.RawText}";
        return NormalizeArea(text);
    }

    public static string NormalizeArea(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return PersonalOrganizerAreas.Other;
        }

        var lower = value.Trim().ToLowerInvariant();
        if (ContainsAny(lower, "programming", "coding", "code", "github", "repo", "repository", "software", "dev", "gamedev", "plugin") ||
            Regex.IsMatch(lower, @"\bapp(s|lication)?\b"))
        {
            return PersonalOrganizerAreas.Programming;
        }

        if (ContainsAny(lower, "work", "job", "client", "office", "company", "customer", "работ"))
        {
            return PersonalOrganizerAreas.Work;
        }

        if (ContainsAny(lower, "irl", "life", "personal", "errand", "real life", "offline", "личн"))
        {
            return PersonalOrganizerAreas.IRL;
        }

        if (ContainsAny(lower, "study", "learning", "learn", "course", "lesson", "language", "leetcode", "school", "university", "изуч", "учеб"))
        {
            return PersonalOrganizerAreas.Study;
        }

        if (ContainsAny(lower, "finance", "money", "payment", "bank", "budget", "invoice", "tax", "cost", "финанс", "деньг"))
        {
            return PersonalOrganizerAreas.Finance;
        }

        if (ContainsAny(lower, "health", "doctor", "medical", "medicine", "fitness", "здоров"))
        {
            return PersonalOrganizerAreas.Health;
        }

        if (ContainsAny(lower, "home", "house", "apartment", "clean", "repair", "kitchen", "дом", "квартир"))
        {
            return PersonalOrganizerAreas.Home;
        }

        if (ContainsAny(lower, "admin", "account", "password", "paperwork", "document", "license", "renew", "passport", "админ", "документ"))
        {
            return PersonalOrganizerAreas.Admin;
        }

        return PersonalOrganizerAreas.Other;
    }

    private static string ChooseFirst(PersonalOrganizerImportRow row, params string[] names)
    {
        foreach (var name in names)
        {
            var found = row.Cells.FirstOrDefault(c => HeaderMatches(c.Key, name));
            if (!string.IsNullOrWhiteSpace(found.Value))
            {
                return found.Value.Trim();
            }
        }

        return string.Empty;
    }

    private static bool HeaderMatches(string actual, string expected)
    {
        var normalizedActual = NormalizeKey(actual);
        var normalizedExpected = NormalizeKey(expected);
        return normalizedActual == normalizedExpected || normalizedActual.Contains(normalizedExpected);
    }

    private static string NormalizeKey(string value)
    {
        return new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }

    private static bool ContainsAny(string value, params string[] needles)
    {
        return needles.Any(n => value.Contains(n, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeStatus(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var lower = value.Trim().ToLowerInvariant();
        if (ContainsAny(lower, "done", "complete", "finished")) return "Done";
        if (ContainsAny(lower, "active", "progress", "doing")) return "Active";
        if (ContainsAny(lower, "pause", "hold", "later")) return "Paused";
        if (ContainsAny(lower, "abandon", "drop", "cancel")) return "Abandoned";
        if (ContainsAny(lower, "idea", "maybe", "someday")) return "Idea";
        return Trim(value.Trim(), 80);
    }

    private static void AddTag(PersonalOrganizerRecord record, string tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return;
        }

        var tags = record.TagsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (!tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            tags.Add(tag);
        }

        record.TagsCsv = string.Join(", ", tags);
    }

    private static string Trim(string value, int maxLength)
    {
        value = value.Trim();
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    public static string CleanUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return url.Trim();
        }

        if (!uri.Host.Contains("google.com", StringComparison.OrdinalIgnoreCase) ||
            !uri.AbsolutePath.Equals("/url", StringComparison.OrdinalIgnoreCase))
        {
            return url.Trim();
        }

        var query = ParseQuery(uri.Query);
        var target = query.TryGetValue("q", out var q) ? q :
            query.TryGetValue("url", out var u) ? u :
            string.Empty;

        if (string.IsNullOrWhiteSpace(target))
        {
            return string.Empty;
        }

        target = Uri.UnescapeDataString(target);
        if (target.Contains("vertexaisearch.cloud.google.com/grounding-api-redirect", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return target;
    }

    public static string CleanDisplayText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var cleaned = System.Text.RegularExpressions.Regex.Replace(
            text,
            @"\[\[\d+\]\(https://www\.google\.com/url\?[^)]*vertexaisearch\.cloud\.google\.com%2Fgrounding-api-redirect[^)]*\)\]?",
            string.Empty,
            RegexOptions.IgnoreCase);

        cleaned = System.Text.RegularExpressions.Regex.Replace(
            cleaned,
            @"\[\[\d+\]\(https://www\.google\.com/url\?[^)]*\)\]?",
            string.Empty,
            RegexOptions.IgnoreCase);

        cleaned = System.Text.RegularExpressions.Regex.Replace(
            cleaned,
            @"\[\[\d+\]\(https://www\.google\.com/url\?[^\]\r\n]*",
            string.Empty,
            RegexOptions.IgnoreCase);

        cleaned = System.Text.RegularExpressions.Regex.Replace(
            cleaned,
            @"\[\[\d+\]\(",
            string.Empty,
            RegexOptions.IgnoreCase);

        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s{2,}", " ");
        return cleaned.Trim().Trim('|').Trim();
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split('=', 2);
            if (pieces.Length == 2)
            {
                result[Uri.UnescapeDataString(pieces[0])] = Uri.UnescapeDataString(pieces[1]);
            }
        }

        return result;
    }

    private static bool IsResourceSheet(string sheet)
    {
        return sheet.Contains("3d print") ||
            sheet.Contains("qudi") ||
            sheet.Contains("unreal") ||
            sheet.Contains("rp_staff") ||
            sheet.Contains("design") ||
            sheet.Contains("music") ||
            sheet.Contains("psychology") ||
            sheet.Contains("3d modeling") ||
            sheet.Contains("llm_chats") ||
            sheet.Contains("code_agent");
    }

    private static bool IsToolOrReferenceSheet(string sheet)
    {
        return sheet.Contains("code_agent") ||
            sheet.Contains("llm_chats") ||
            sheet.Contains("rp_staff");
    }

    private static string NormalizeTag(string value)
    {
        var chars = value.Trim().ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')
            .ToArray();
        return string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
    }
}
