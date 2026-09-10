using ChemCalculationAndManagementApp.Models;
using SQLite;

namespace ChemCalculationAndManagementApp.Data;

public class PlanNodeRepository
{
    private readonly DatabaseService _databaseService;

    public PlanNodeRepository(DatabaseService databaseService)
    {
        _databaseService = databaseService;
    }

    private SQLiteAsyncConnection Database => _databaseService.Database;

    public Task<List<PlanNodeRecord>> GetByIssueAsync(string issueStableId)
    {
        return Database.Table<PlanNodeRecord>()
            .Where(n => n.IssueStableId == issueStableId)
            .OrderBy(n => n.SortOrder)
            .ToListAsync();
    }

    public async Task SaveAsync(PlanNodeRecord node)
    {
        node.UpdatedAt = DateTime.UtcNow;

        if (string.IsNullOrWhiteSpace(node.StableId))
        {
            node.StableId = Guid.NewGuid().ToString("N");
        }

        if (node.Id == 0)
        {
            node.CreatedAt = node.UpdatedAt;
            await Database.InsertAsync(node);
        }
        else
        {
            await Database.UpdateAsync(node);
        }
    }

    public async Task SaveManyAsync(IEnumerable<PlanNodeRecord> nodes)
    {
        foreach (var node in nodes)
        {
            await SaveAsync(node);
        }
    }

    public Task DeleteAsync(PlanNodeRecord node)
    {
        return Database.DeleteAsync(node);
    }

    public async Task DeleteSubtreeAsync(string stableId, string issueStableId)
    {
        var allNodes = await GetByIssueAsync(issueStableId);
        var toDelete = new List<PlanNodeRecord>();
        CollectSubtree(allNodes, stableId, toDelete);

        foreach (var node in toDelete)
        {
            await Database.DeleteAsync(node);
        }
    }

    public async Task DeleteByIssueAsync(string issueStableId)
    {
        var nodes = await GetByIssueAsync(issueStableId);
        foreach (var node in nodes)
        {
            await Database.DeleteAsync(node);
        }
    }

    private static void CollectSubtree(List<PlanNodeRecord> allNodes, string rootStableId, List<PlanNodeRecord> result)
    {
        var node = allNodes.FirstOrDefault(n => n.StableId == rootStableId);
        if (node != null)
        {
            result.Add(node);
        }

        var children = allNodes.Where(n => n.ParentStableId == rootStableId).ToList();
        foreach (var child in children)
        {
            CollectSubtree(allNodes, child.StableId, result);
        }
    }
}
