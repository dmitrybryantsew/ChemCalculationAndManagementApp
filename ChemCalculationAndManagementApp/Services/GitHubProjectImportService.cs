using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChemCalculationAndManagementApp.Services;

public class GitHubProjectImportService
{
    private readonly HttpClient _httpClient;
    private readonly ISettingsService _settingsService;
    private readonly PersonalOrganizerRepository _repository;

    public GitHubProjectImportService(
        HttpClient httpClient,
        ISettingsService settingsService,
        PersonalOrganizerRepository repository)
    {
        _httpClient = httpClient;
        _settingsService = settingsService;
        _repository = repository;
    }

    public async Task<int> ImportRepositoriesAsync(CancellationToken cancellationToken = default)
    {
        var token = await _settingsService.GetGitHubTokenAsync();
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("GitHub token is missing. Add it in Settings > Integrations.");
        }

        var repositories = await GetRepositoriesAsync(token, cancellationToken);
        var now = DateTime.UtcNow;
        var records = repositories
            .Where(r => !r.Archived)
            .Select(r => new PersonalOrganizerRecord
            {
                StableId = $"github-repo-{r.Id}",
                Kind = PersonalOrganizerKinds.Project,
                Area = InferRepositoryArea(r),
                Title = string.IsNullOrWhiteSpace(r.FullName) ? r.Name : r.FullName,
                Status = r.Archived ? "Paused" : "Active",
                Description = r.Description ?? string.Empty,
                Url = r.HtmlUrl ?? string.Empty,
                RepositoryUrl = r.HtmlUrl ?? string.Empty,
                TagsCsv = BuildTags(r),
                ExternalSource = PersonalOrganizerSources.GitHub,
                ExternalId = r.Id.ToString(),
                ExternalNodeId = r.NodeId ?? string.Empty,
                LastSyncedAt = now,
                LastReviewedAt = now,
                ClassificationConfidence = 1,
                RawText = BuildRawText(r),
                SourceSheet = "GitHub",
                SourceColumnsJson = JsonSerializer.Serialize(r)
            })
            .ToList();

        await _repository.SaveManyAsync(records);
        return records.Count;
    }

    private async Task<List<GitHubRepository>> GetRepositoriesAsync(string token, CancellationToken cancellationToken)
    {
        var repositories = new List<GitHubRepository>();
        for (var page = 1; page <= 10; page++)
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://api.github.com/user/repos?visibility=all&affiliation=owner,collaborator,organization_member&sort=updated&per_page=100&page={page}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
            request.Headers.UserAgent.ParseAdd("ChemCalculationAndManagementApp");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new InvalidOperationException($"GitHub import failed: {(int)response.StatusCode} {response.ReasonPhrase}. {body}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var pageItems = await JsonSerializer.DeserializeAsync<List<GitHubRepository>>(stream, cancellationToken: cancellationToken) ?? [];
            repositories.AddRange(pageItems);
            if (pageItems.Count < 100)
            {
                break;
            }
        }

        return repositories;
    }

    private static string InferRepositoryArea(GitHubRepository repository)
    {
        var text = $"{repository.FullName} {repository.Description} {string.Join(' ', repository.Topics ?? [])}";
        if (PersonalOrganizerClassifier.NormalizeArea(text) == PersonalOrganizerAreas.Other)
        {
            return PersonalOrganizerAreas.Programming;
        }

        return PersonalOrganizerClassifier.NormalizeArea(text);
    }

    private static string BuildTags(GitHubRepository repository)
    {
        var tags = new List<string> { "github" };
        if (!string.IsNullOrWhiteSpace(repository.Language))
        {
            tags.Add(PersonalOrganizerClassifier.NormalizeArea(repository.Language) == PersonalOrganizerAreas.Other
                ? repository.Language.Trim().ToLowerInvariant()
                : repository.Language.Trim());
        }

        if (repository.Private)
        {
            tags.Add("private");
        }

        if (repository.Fork)
        {
            tags.Add("fork");
        }

        tags.AddRange(repository.Topics ?? []);
        return string.Join(", ", tags.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static string BuildRawText(GitHubRepository repository)
    {
        var parts = new[]
        {
            repository.FullName,
            repository.Description,
            repository.HtmlUrl,
            repository.Language
        };

        return string.Join(" | ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    private sealed class GitHubRepository
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("node_id")]
        public string? NodeId { get; set; }

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("full_name")]
        public string FullName { get; set; } = string.Empty;

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("language")]
        public string? Language { get; set; }

        [JsonPropertyName("private")]
        public bool Private { get; set; }

        [JsonPropertyName("fork")]
        public bool Fork { get; set; }

        [JsonPropertyName("archived")]
        public bool Archived { get; set; }

        [JsonPropertyName("topics")]
        public List<string>? Topics { get; set; }
    }
}
