using ChemCalculationAndManagementApp.Models;
using SQLite;

namespace ChemCalculationAndManagementApp.Data;

public class PersonalOrganizerRepository
{
    private readonly DatabaseService _databaseService;

    public PersonalOrganizerRepository(DatabaseService databaseService)
    {
        _databaseService = databaseService;
    }

    private SQLiteAsyncConnection Database => _databaseService.Database;

    public Task<List<PersonalOrganizerRecord>> GetAllAsync(bool includeHidden = true)
    {
        var query = Database.Table<PersonalOrganizerRecord>();
        if (!includeHidden)
        {
            query = query.Where(r => !r.IsHidden);
        }

        return query
            .OrderByDescending(r => r.UpdatedAt)
            .ToListAsync();
    }

    public Task<List<PersonalOrganizerRecord>> GetByKindAsync(string kind, bool includeHidden = true)
    {
        var query = Database.Table<PersonalOrganizerRecord>()
            .Where(r => r.Kind == kind);
        if (!includeHidden)
        {
            query = query.Where(r => !r.IsHidden);
        }

        return query
            .OrderByDescending(r => r.UpdatedAt)
            .ToListAsync();
    }

    public async Task<List<PersonalOrganizerRecord>> GetFilteredAsync(string? kind, string? area, bool includeHidden = true)
    {
        var records = await GetAllAsync(includeHidden);

        if (!string.IsNullOrWhiteSpace(kind))
        {
            records = records
                .Where(r => r.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(area))
        {
            records = records
                .Where(r => (r.Area ?? string.Empty).Equals(area, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return records;
    }

    public async Task<List<PersonalOrganizerRecord>> GetNeedsReviewAsync(bool includeHidden = true)
    {
        var records = await Database.Table<PersonalOrganizerRecord>()
            .Where(r => r.LastReviewedAt == null || r.ReviewReason != "")
            .OrderByDescending(r => r.UpdatedAt)
            .ToListAsync();

        return includeHidden ? records : records.Where(r => !r.IsHidden).ToList();
    }

    public async Task SaveManyAsync(IEnumerable<PersonalOrganizerRecord> records)
    {
        foreach (var record in records)
        {
            await SaveAsync(record);
        }
    }

    public async Task SaveAsync(PersonalOrganizerRecord record)
    {
        var now = DateTime.UtcNow;
        record.UpdatedAt = now;
        if (string.IsNullOrWhiteSpace(record.Area))
        {
            record.Area = PersonalOrganizerAreas.Other;
        }

        ApplyReviewState(record);

        if (string.IsNullOrWhiteSpace(record.StableId))
        {
            record.StableId = Guid.NewGuid().ToString("N");
        }

        if (record.Id == 0)
        {
            var existing = await Database.Table<PersonalOrganizerRecord>()
                .Where(r => r.StableId == record.StableId)
                .FirstOrDefaultAsync();

            if (existing != null)
            {
                record.Id = existing.Id;
                record.CreatedAt = existing.CreatedAt;
                record.IsHidden = existing.IsHidden || record.IsHidden;
            }
            else
            {
                record.CreatedAt = now;
                await Database.InsertAsync(record);
                return;
            }
        }

        await Database.UpdateAsync(record);
    }

    public Task<int> DeleteAsync(PersonalOrganizerRecord record)
    {
        return Database.DeleteAsync(record);
    }

    public async Task<int> DeleteAllAsync()
    {
        return await Database.DeleteAllAsync<PersonalOrganizerRecord>();
    }

    public static void ApplyReviewState(PersonalOrganizerRecord record)
    {
        if (record.LastReviewedAt != null)
        {
            record.ReviewReason = string.Empty;
            return;
        }

        var reasons = new List<string>();
        if (string.IsNullOrWhiteSpace(record.Title))
        {
            reasons.Add("missing title");
        }

        if (record.Kind == PersonalOrganizerKinds.Unknown)
        {
            reasons.Add("unknown kind");
        }

        if (record.ClassificationConfidence > 0 && record.ClassificationConfidence < 0.7)
        {
            reasons.Add("low confidence");
        }

        if (record.IsSensitive)
        {
            reasons.Add("sensitive");
        }

        if (record.Status.Equals("Needs Review", StringComparison.OrdinalIgnoreCase))
        {
            reasons.Add("status needs review");
        }

        record.ReviewReason = string.Join(", ", reasons.Distinct(StringComparer.OrdinalIgnoreCase));
    }
}
