using SQLite;

namespace ChemCalculationAndManagementApp.Models;

public class IssueRecord
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    [Indexed, MaxLength(64)]
    public string StableId { get; set; } = Guid.NewGuid().ToString("N");

    [Indexed, MaxLength(64)]
    public string ProjectStableId { get; set; } = string.Empty;

    [MaxLength(240)]
    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    [Indexed, MaxLength(40)]
    public string Status { get; set; } = IssueStatuses.Open;

    [MaxLength(40)]
    public string Priority { get; set; } = IssuePriorities.Medium;

    public string LabelsCsv { get; set; } = string.Empty;

    public int? GitHubIssueNumber { get; set; }

    [MaxLength(500)]
    public string GitHubIssueUrl { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [Ignore]
    public bool IsPushedToGitHub => GitHubIssueNumber.HasValue;
}

public static class IssueStatuses
{
    public const string Open = "Open";
    public const string InProgress = "In Progress";
    public const string Done = "Done";

    public static readonly string[] All = [Open, InProgress, Done];
}

public static class IssuePriorities
{
    public const string Low = "Low";
    public const string Medium = "Medium";
    public const string High = "High";
    public const string Critical = "Critical";

    public static readonly string[] All = [Low, Medium, High, Critical];
}
