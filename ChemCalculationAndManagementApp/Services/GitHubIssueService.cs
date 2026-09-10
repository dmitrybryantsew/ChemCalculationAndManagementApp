using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChemCalculationAndManagementApp.Services;

public class GitHubIssueService
{
    private readonly HttpClient _httpClient;
    private readonly ISettingsService _settingsService;
    private readonly IssueRepository _issueRepository;

    public GitHubIssueService(
        HttpClient httpClient,
        ISettingsService settingsService,
        IssueRepository issueRepository)
    {
        _httpClient = httpClient;
        _settingsService = settingsService;
        _issueRepository = issueRepository;
    }

    public async Task<IssueRecord> PushIssueAsync(IssueRecord issue, PersonalOrganizerRecord project, CancellationToken cancellationToken = default)
    {
        if (issue is null)
        {
            throw new ArgumentNullException(nameof(issue));
        }

        if (project is null)
        {
            throw new ArgumentNullException(nameof(project));
        }

        var token = await _settingsService.GetGitHubTokenAsync();
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("GitHub token is missing. Add it in Settings > Integrations.");
        }

        var ownerRepo = ResolveOwnerRepo(project);
        if (string.IsNullOrWhiteSpace(ownerRepo))
        {
            throw new InvalidOperationException($"Could not determine owner/repo for project '{project.Title}'. Set the Repository URL on the record.");
        }

        var payload = BuildPayload(issue);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.github.com/repos/{ownerRepo}/issues")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        request.Headers.UserAgent.ParseAdd("ChemCalculationAndManagementApp");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"GitHub push failed: {(int)response.StatusCode} {response.ReasonPhrase}. {body}");
        }

        var created = JsonSerializer.Deserialize<GitHubIssueResponse>(body) ?? new GitHubIssueResponse();
        issue.GitHubIssueNumber = created.Number;
        issue.GitHubIssueUrl = created.HtmlUrl ?? string.Empty;
        issue.UpdatedAt = DateTime.UtcNow;
        await _issueRepository.SaveAsync(issue);
        return issue;
    }

    private static string BuildPayload(IssueRecord issue)
    {
        var labels = issue.LabelsCsv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => JsonSerializer.Serialize(l))
            .ToList();

        var titleJson = JsonSerializer.Serialize(issue.Title ?? string.Empty);
        var bodyJson = JsonSerializer.Serialize(BuildBody(issue));
        var labelsJson = labels.Count == 0 ? "null" : "[" + string.Join(",", labels) + "]";

        return $"{{\"title\":{titleJson},\"body\":{bodyJson},\"labels\":{labelsJson}}}";
    }

    private static string BuildBody(IssueRecord issue)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(issue.Body))
        {
            parts.Add(issue.Body.Trim());
        }

        parts.Add($"**Priority:** {issue.Priority}");
        parts.Add($"**Status:** {issue.Status}");
        var footer = "--- _Created locally in ChemCalculationAndManagementApp_";
        return string.Join("\n\n", parts) + "\n\n" + footer;
    }

    private static string? ResolveOwnerRepo(PersonalOrganizerRecord project)
    {
        var url = project.RepositoryUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            url = project.Url;
        }

        if (!string.IsNullOrWhiteSpace(url))
        {
            var uri = new Uri(url);
            var path = uri.AbsolutePath.Trim('/');
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length >= 2)
            {
                return $"{segments[0]}/{segments[1].TrimEnd('/')}";
            }
        }

        var title = project.Title?.Trim() ?? string.Empty;
        if (title.Contains('/') && !title.Contains(' '))
        {
            return title;
        }

        return null;
    }

    private sealed class GitHubIssueResponse
    {
        [JsonPropertyName("number")]
        public int Number { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }
    }
}
