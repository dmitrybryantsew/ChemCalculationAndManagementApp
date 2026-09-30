using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services;
using FluentAssertions;
using Moq;
using System.Net;
using System.Text;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.PersonalOrganizer;

public class GitHubProjectImportServiceTests
{
    private const string TwoRepositoriesJson = """
    [
      {
        "id": 101,
        "node_id": "R_kgDO101",
        "name": "chem-app",
        "full_name": "octocat/chem-app",
        "html_url": "https://github.com/octocat/chem-app",
        "description": "Chemistry helper",
        "language": "C#",
        "private": false,
        "fork": false,
        "archived": false,
        "topics": ["chemistry", "maui"]
      },
      {
        "id": 202,
        "node_id": "R_kgDO202",
        "name": "old-thing",
        "full_name": "octocat/old-thing",
        "html_url": "https://github.com/octocat/old-thing",
        "description": null,
        "language": null,
        "private": true,
        "fork": true,
        "archived": true,
        "topics": []
      }
    ]
    """;

    [Fact]
    public async Task ImportRepositoriesAsync_MapsActiveRepositoriesToProjectRecords()
    {
        await using var fixture = new OrganizerFixture();
        var handler = new StubHandler(HttpStatusCode.OK, TwoRepositoriesJson);
        var service = fixture.CreateService("ghp_token", handler);

        var imported = await service.ImportRepositoriesAsync();
        var records = await fixture.Repository.GetAllAsync();

        // The archived repository is skipped.
        imported.Should().Be(1);
        records.Should().ContainSingle();

        var record = records[0];
        record.StableId.Should().Be("github-repo-101");
        record.Kind.Should().Be(PersonalOrganizerKinds.Project);
        record.Area.Should().Be(PersonalOrganizerAreas.Programming);
        record.Title.Should().Be("octocat/chem-app");
        record.Status.Should().Be("Active");
        record.RepositoryUrl.Should().Be("https://github.com/octocat/chem-app");
        record.Url.Should().Be("https://github.com/octocat/chem-app");
        record.ExternalSource.Should().Be(PersonalOrganizerSources.GitHub);
        record.ExternalId.Should().Be("101");
        record.ExternalNodeId.Should().Be("R_kgDO101");
        record.SourceSheet.Should().Be("GitHub");
        record.TagsCsv.Should().Contain("github");
        record.TagsCsv.Should().Contain("chemistry");
        record.ClassificationConfidence.Should().Be(1);
        record.LastSyncedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ImportRepositoriesAsync_ReimportUpdatesInsteadOfDuplicating()
    {
        await using var fixture = new OrganizerFixture();
        var handler = new StubHandler(HttpStatusCode.OK, TwoRepositoriesJson);
        var service = fixture.CreateService("ghp_token", handler);

        await service.ImportRepositoriesAsync();
        await service.ImportRepositoriesAsync();

        var records = await fixture.Repository.GetAllAsync();

        // StableId is derived from the GitHub repository id, so the second run upserts.
        records.Should().ContainSingle();
        records[0].StableId.Should().Be("github-repo-101");
    }

    [Fact]
    public async Task ImportRepositoriesAsync_ThrowsWhenTokenIsMissing()
    {
        await using var fixture = new OrganizerFixture();
        var handler = new StubHandler(HttpStatusCode.OK, "[]");
        var service = fixture.CreateService(string.Empty, handler);

        var act = () => service.ImportRepositoriesAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*GitHub token is missing*");
        handler.RequestCount.Should().Be(0);
    }

    [Fact]
    public async Task ImportRepositoriesAsync_SurfacesHttpFailure()
    {
        await using var fixture = new OrganizerFixture();
        var handler = new StubHandler(HttpStatusCode.Unauthorized, "{\"message\":\"Bad credentials\"}");
        var service = fixture.CreateService("ghp_bad", handler);

        var act = () => service.ImportRepositoriesAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*401*");
        (await fixture.Repository.GetAllAsync()).Should().BeEmpty();
    }

    private sealed class OrganizerFixture : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        private readonly DatabaseService _database;

        public OrganizerFixture()
        {
            SQLitePCL.Batteries_V2.Init();
            Directory.CreateDirectory(_directory);
            _database = new DatabaseService(new TestDatabasePathProvider(_directory));
            Repository = new PersonalOrganizerRepository(_database);
        }

        public PersonalOrganizerRepository Repository { get; }

        public GitHubProjectImportService CreateService(string token, HttpMessageHandler handler)
        {
            var settings = new Mock<ISettingsService>();
            settings.Setup(s => s.GetGitHubTokenAsync()).ReturnsAsync(token);

            return new GitHubProjectImportService(
                new HttpClient(handler),
                settings.Object,
                Repository);
        }

        public async ValueTask DisposeAsync()
        {
            await _database.CloseAsync();
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _json;

        public StubHandler(HttpStatusCode status, string json)
        {
            _status = status;
            _json = json;
        }

        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            var response = new HttpResponseMessage(_status)
            {
                Content = new StringContent(_json, Encoding.UTF8, "application/json"),
                ReasonPhrase = _status.ToString()
            };

            return Task.FromResult(response);
        }
    }

    private sealed class TestDatabasePathProvider : IDatabasePathProvider
    {
        private readonly string _directory;

        public TestDatabasePathProvider(string directory)
        {
            _directory = directory;
        }

        public string GetDatabasePath(string databaseName)
        {
            return Path.Combine(_directory, databaseName);
        }
    }
}
