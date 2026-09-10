using ChemCalculationAndManagementApp.Models;
using SQLite;

namespace ChemCalculationAndManagementApp.Data;

public class IssueRepository
{
    private readonly DatabaseService _databaseService;

    public IssueRepository(DatabaseService databaseService)
    {
        _databaseService = databaseService;
    }

    private SQLiteAsyncConnection Database => _databaseService.Database;

    public Task<List<IssueRecord>> GetAllAsync()
    {
        return Database.Table<IssueRecord>()
            .OrderByDescending(r => r.UpdatedAt)
            .ToListAsync();
    }

    public Task<List<IssueRecord>> GetByProjectAsync(string projectStableId)
    {
        return Database.Table<IssueRecord>()
            .Where(r => r.ProjectStableId == projectStableId)
            .OrderByDescending(r => r.UpdatedAt)
            .ToListAsync();
    }

    public async Task<IssueRecord?> GetByStableIdAsync(string stableId)
    {
        return await Database.Table<IssueRecord>()
            .Where(r => r.StableId == stableId)
            .FirstOrDefaultAsync();
    }

    public async Task SaveAsync(IssueRecord record)
    {
        record.UpdatedAt = DateTime.UtcNow;

        if (string.IsNullOrWhiteSpace(record.StableId))
        {
            record.StableId = Guid.NewGuid().ToString("N");
        }

        if (record.Id == 0)
        {
            record.CreatedAt = record.UpdatedAt;
            await Database.InsertAsync(record);
        }
        else
        {
            await Database.UpdateAsync(record);
        }
    }

    public Task DeleteAsync(IssueRecord record)
    {
        return Database.DeleteAsync(record);
    }
}
