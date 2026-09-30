using SQLite;

namespace ChemCalculationAndManagementApp.Models;

public class PersonalOrganizerRecord
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    [Indexed, MaxLength(64)]
    public string StableId { get; set; } = Guid.NewGuid().ToString("N");

    [Indexed, MaxLength(40)]
    public string Kind { get; set; } = PersonalOrganizerKinds.Unknown;

    [Indexed, MaxLength(40)]
    public string Area { get; set; } = PersonalOrganizerAreas.Other;

    [MaxLength(240)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(80)]
    public string Status { get; set; } = string.Empty;

    [MaxLength(40)]
    public string Priority { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Url { get; set; } = string.Empty;

    [MaxLength(500)]
    public string RepositoryUrl { get; set; } = string.Empty;

    [MaxLength(40)]
    public string ExternalSource { get; set; } = string.Empty;

    [MaxLength(120)]
    public string ExternalId { get; set; } = string.Empty;

    [MaxLength(120)]
    public string ExternalNodeId { get; set; } = string.Empty;

    public DateTime? LastSyncedAt { get; set; }

    [MaxLength(500)]
    public string LocalPath { get; set; } = string.Empty;

    [MaxLength(500)]
    public string NextAction { get; set; } = string.Empty;

    public string TagsCsv { get; set; } = string.Empty;

    public bool IsSensitive { get; set; }

    public bool IsHidden { get; set; }

    [MaxLength(240)]
    public string ReviewReason { get; set; } = string.Empty;

    public double ClassificationConfidence { get; set; }

    [MaxLength(120)]
    public string SourceSheet { get; set; } = string.Empty;

    public int SourceRow { get; set; }

    public string SourceColumnsJson { get; set; } = "{}";

    public string RawText { get; set; } = string.Empty;

    /// <summary>
    /// Reading progress for records that represent something paginated — a book, a manual, a
    /// long-form course.
    ///
    /// Nullable rather than defaulted, because "no page tracked" and "page 0" are different
    /// statements and only the first one is true for a task. Added for the on-device agent's
    /// set_book_progress tool; sqlite-net adds new columns automatically via ALTER TABLE, so
    /// existing databases migrate without a hand-written migration step.
    /// </summary>
    public int? CurrentPage { get; set; }

    /// <summary>Total pages, when the source table supplied it. Null when unknown.</summary>
    public int? TotalPages { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? LastReviewedAt { get; set; }

    [Ignore]
    public bool NeedsReview => !string.IsNullOrWhiteSpace(ReviewReason) || LastReviewedAt == null;

    [Ignore]
    public bool IsProgrammingProject =>
        Kind == PersonalOrganizerKinds.Project &&
        (Area ?? string.Empty).Equals(PersonalOrganizerAreas.Programming, StringComparison.OrdinalIgnoreCase);
}

public static class PersonalOrganizerKinds
{
    public const string Project = "Project";
    public const string Task = "Task";
    public const string Plan = "Plan";
    public const string Idea = "Idea";
    public const string Note = "Note";
    public const string Link = "Link";
    public const string Resource = "Resource";
    public const string Learning = "Learning";
    public const string Media = "Media";
    public const string Account = "Account";
    public const string Contact = "Contact";
    public const string Finance = "Finance";
    public const string Document = "Document";
    public const string Unknown = "Unknown";
}

public static class PersonalOrganizerAreas
{
    public const string Programming = "Programming";
    public const string Work = "Work";
    public const string IRL = "IRL";
    public const string Study = "Study";
    public const string Finance = "Finance";
    public const string Health = "Health";
    public const string Home = "Home";
    public const string Admin = "Admin";
    public const string Other = "Other";
}

public static class PersonalOrganizerSources
{
    public const string GitHub = "GitHub";
}
