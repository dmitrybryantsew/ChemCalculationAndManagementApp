using SQLite;
using System.Collections.ObjectModel;

namespace ChemCalculationAndManagementApp.Models;

public class PlanNodeRecord
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    [Indexed, MaxLength(64)]
    public string StableId { get; set; } = Guid.NewGuid().ToString("N");

    [Indexed, MaxLength(64)]
    public string IssueStableId { get; set; } = string.Empty;

    [MaxLength(64)]
    public string ParentStableId { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    public bool IsCollapsed { get; set; }

    public double? ManualX { get; set; }

    public double? ManualY { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [Ignore]
    public bool IsRoot => string.IsNullOrEmpty(ParentStableId);

    [Ignore]
    public bool IsSelected { get; set; }

    [Ignore]
    public ObservableCollection<PlanNodeRecord> Children { get; set; } = [];
}
