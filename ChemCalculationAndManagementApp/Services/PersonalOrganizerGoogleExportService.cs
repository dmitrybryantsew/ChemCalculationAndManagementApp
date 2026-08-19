using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;

namespace ChemCalculationAndManagementApp.Services;

public class PersonalOrganizerGoogleExportService
{
    private readonly GoogleSheetsService _googleSheetsService;
    private readonly PersonalOrganizerRepository _repository;

    public PersonalOrganizerGoogleExportService(
        GoogleSheetsService googleSheetsService,
        PersonalOrganizerRepository repository)
    {
        _googleSheetsService = googleSheetsService;
        _repository = repository;
    }

    public async Task<string> ExportAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!await _googleSheetsService.AuthenticateAsync())
        {
            throw new InvalidOperationException("Google authentication failed.");
        }

        var folderId = await _googleSheetsService.GetOrCreateFolderAsync("personal-organizer");
        var spreadsheetId = await _googleSheetsService.GetOrCreateSpreadsheetInFolderAsync("Personal Organizer Export", folderId);
        var records = await _repository.GetAllAsync();
        var nonSensitive = records.Where(r => !r.IsSensitive).ToList();

        await WriteKindAsync(spreadsheetId, "Projects", nonSensitive.Where(r => r.Kind == PersonalOrganizerKinds.Project));
        await WriteKindAsync(spreadsheetId, "Tasks", nonSensitive.Where(r => r.Kind == PersonalOrganizerKinds.Task));
        await WriteKindAsync(spreadsheetId, "Plans", nonSensitive.Where(r => r.Kind == PersonalOrganizerKinds.Plan));
        await WriteKindAsync(spreadsheetId, "Ideas", nonSensitive.Where(r => r.Kind == PersonalOrganizerKinds.Idea));
        await WriteKindAsync(spreadsheetId, "Resources", nonSensitive.Where(r => r.Kind == PersonalOrganizerKinds.Resource));
        await WriteKindAsync(spreadsheetId, "Learning", nonSensitive.Where(r => r.Kind == PersonalOrganizerKinds.Learning));
        await WriteKindAsync(spreadsheetId, "Media", nonSensitive.Where(r => r.Kind == PersonalOrganizerKinds.Media));
        await WriteKindAsync(spreadsheetId, "Links", nonSensitive.Where(r => r.Kind == PersonalOrganizerKinds.Link));
        await WriteKindAsync(spreadsheetId, "Notes", nonSensitive.Where(r => r.Kind == PersonalOrganizerKinds.Note));
        await WriteKindAsync(spreadsheetId, "Review", nonSensitive.Where(r => r.NeedsReview));

        return spreadsheetId;
    }

    private Task WriteKindAsync(string spreadsheetId, string sheetName, IEnumerable<PersonalOrganizerRecord> records)
    {
        var rows = new List<IList<object>>
        {
            new List<object>
            {
                "AppId", "Kind", "Title", "Status", "Priority", "Description", "Notes",
                "Area", "Url", "RepositoryUrl", "LocalPath", "NextAction", "Tags", "ReviewReason",
                "SourceSheet", "SourceRow", "LastReviewedAt", "UpdatedAt"
            }
        };

        rows.AddRange(records
            .OrderBy(r => r.Title)
            .Select(r => (IList<object>)new List<object>
            {
                r.StableId,
                r.Kind,
                r.Title,
                r.Status,
                r.Priority,
                r.Description,
                r.Notes,
                r.Area,
                r.Url,
                r.RepositoryUrl,
                r.LocalPath,
                r.NextAction,
                r.TagsCsv,
                r.ReviewReason,
                r.SourceSheet,
                r.SourceRow,
                r.LastReviewedAt?.ToString("u") ?? string.Empty,
                r.UpdatedAt.ToString("u")
            }));

        return _googleSheetsService.ClearAndWriteSheetAsync(spreadsheetId, sheetName, rows);
    }
}
