using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.PersonalOrganizer;

public class PersonalOrganizerImportServiceTests
{
    [Fact]
    public async Task ImportManyAsync_PreservesCuratedCsvRows()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(
            csvPath,
            """
            "Title","Kind","Area","Status","Priority","Url","GitHubUrl","Notes","Tags","SourceSheet","SourceRow","RawText"
            "Chem app","Project","coding","Active","","https://example.com","https://github.com/user/chem","Current notes","coding, github","Coding","4","Chem app | https://github.com/user/chem"
            """);

        await using var fixture = new OrganizerDbFixture();
        try
        {
            var service = fixture.CreateImportService();

            var result = await service.ImportManyAsync([csvPath], replaceExisting: true);
            var records = await fixture.Repository.GetAllAsync();

            result.ImportedCount.Should().Be(1);
            records.Should().ContainSingle();
            records[0].Kind.Should().Be(PersonalOrganizerKinds.Project);
            records[0].Title.Should().Be("Chem app");
            records[0].Status.Should().Be("Active");
            records[0].Area.Should().Be(PersonalOrganizerAreas.Programming);
            records[0].RepositoryUrl.Should().Be("https://github.com/user/chem");
            records[0].TagsCsv.Should().Be("coding, github");
            records[0].ClassificationConfidence.Should().Be(1);
        }
        finally
        {
            File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task ImportManyAsync_UpsertsCuratedRowsByStableId()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(
            csvPath,
            """
            "Title","Kind","Area","Status","Priority","Url","GitHubUrl","Notes","Tags","SourceSheet","SourceRow","RawText"
            "Chem app","Project","coding","Active","","","","Current notes","coding","Coding","4","Chem app"
            """);

        await using var fixture = new OrganizerDbFixture();
        try
        {
            var service = fixture.CreateImportService();

            await service.ImportManyAsync([csvPath], replaceExisting: false);
            await service.ImportManyAsync([csvPath], replaceExisting: false);
            var records = await fixture.Repository.GetAllAsync();

            records.Should().ContainSingle();
        }
        finally
        {
            File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task ImportManyAsync_AddsUnknownRowsToReviewQueue()
    {
        var csvPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(
            csvPath,
            """
            "Title","Kind","Area","Status","Priority","Url","GitHubUrl","Notes","Tags","SourceSheet","SourceRow","RawText"
            "Mystery row","Unknown","","","","","","Needs sorting","","misc","8","Mystery row"
            """);

        await using var fixture = new OrganizerDbFixture();
        try
        {
            var service = fixture.CreateImportService();

            await service.ImportManyAsync([csvPath], replaceExisting: true);
            var reviewRows = await fixture.Repository.GetNeedsReviewAsync();

            reviewRows.Should().ContainSingle();
            reviewRows[0].ReviewReason.Should().Contain("unknown kind");
        }
        finally
        {
            File.Delete(csvPath);
        }
    }

    [Fact]
    public async Task SaveAsync_MarkReviewedRemovesRecordFromReviewQueue()
    {
        await using var fixture = new OrganizerDbFixture();
        var record = new PersonalOrganizerRecord
        {
            Kind = PersonalOrganizerKinds.Unknown,
            Title = "Reviewed manually",
            RawText = "Reviewed manually"
        };

        await fixture.Repository.SaveAsync(record);
        (await fixture.Repository.GetNeedsReviewAsync()).Should().ContainSingle();

        record.Kind = PersonalOrganizerKinds.Note;
        record.LastReviewedAt = DateTime.UtcNow;
        await fixture.Repository.SaveAsync(record);

        (await fixture.Repository.GetNeedsReviewAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task GetFilteredAsync_FiltersByAreaAndKind()
    {
        await using var fixture = new OrganizerDbFixture();
        await fixture.Repository.SaveManyAsync([
            new PersonalOrganizerRecord
            {
                Kind = PersonalOrganizerKinds.Task,
                Area = PersonalOrganizerAreas.Programming,
                Title = "Implement sync"
            },
            new PersonalOrganizerRecord
            {
                Kind = PersonalOrganizerKinds.Task,
                Area = PersonalOrganizerAreas.IRL,
                Title = "Buy supplies"
            },
            new PersonalOrganizerRecord
            {
                Kind = PersonalOrganizerKinds.Project,
                Area = PersonalOrganizerAreas.Programming,
                Title = "Chem app"
            }
        ]);

        var records = await fixture.Repository.GetFilteredAsync(PersonalOrganizerKinds.Task, PersonalOrganizerAreas.Programming);

        records.Should().ContainSingle();
        records[0].Title.Should().Be("Implement sync");
    }

    private sealed class OrganizerDbFixture : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        private readonly DatabaseService _database;

        public OrganizerDbFixture()
        {
            SQLitePCL.Batteries_V2.Init();
            Directory.CreateDirectory(_directory);
            _database = new DatabaseService(new TestDatabasePathProvider(_directory));
            Repository = new PersonalOrganizerRepository(_database);
        }

        public PersonalOrganizerRepository Repository { get; }

        public PersonalOrganizerImportService CreateImportService()
        {
            return new PersonalOrganizerImportService(
                new PersonalOrganizerSpreadsheetReader(),
                new PersonalOrganizerClassifier(),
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
