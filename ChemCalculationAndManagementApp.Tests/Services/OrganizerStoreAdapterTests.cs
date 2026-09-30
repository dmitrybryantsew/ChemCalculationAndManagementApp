using ChemCalculationAndManagementApp.Data;
using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services.Llm.Agent;
using ChemCalculationAndManagementApp.Services.Llm.Agent.Tools;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services;

/// <summary>
/// The agent's view of the organizer, tested against a real SQLite database rather than a double.
///
/// That is the point of the file. What is under test is a filter over stored rows, and the thing
/// that decides the outcome — <c>IsSensitive</c> — is a column. A hand-written double would assert
/// that the adapter does what the double's author expected, which is precisely how the
/// <c>kind</c>/<c>Book</c> defect survived: the double said "Book", production said "Media", and the
/// test passed anyway.
/// </summary>
public class OrganizerStoreAdapterTests
{
    /// <summary>
    /// The secret planted in every sensitive fixture. Asserted absent, never present, and searched
    /// for in *every* string field rather than the ones the author remembered.
    /// </summary>
    private const string Secret = "hunter2-correct-horse";

    /// <summary>
    /// The control, and the reason it is first.
    ///
    /// Every other test in this file asserts that something is *absent*. A store that withheld
    /// everything, or returned nothing at all, would satisfy every one of them and still be broken.
    /// This is the test that fails in that world.
    /// </summary>
    [Fact]
    public async Task SearchAsync_ReturnsAnOrdinaryRecordInFull()
    {
        await using var fixture = new OrganizerDbFixture();
        await fixture.SeedAsync(new PersonalOrganizerRecord
        {
            Title = "Dune",
            Kind = PersonalOrganizerKinds.Media,
            Area = PersonalOrganizerAreas.Study,
            Status = "Reading",
            Description = "Herbert",
            CurrentPage = 120,
            TotalPages = 412
        });

        var item = (await fixture.Adapter.SearchAsync("Dune", null, 10))
            .Should().ContainSingle().Subject;

        item.IsRedacted.Should().BeFalse();
        item.Title.Should().Be("Dune");
        item.Description.Should().Be("Herbert");
        item.Status.Should().Be("Reading");
        item.CurrentPage.Should().Be(120);
        item.TotalPages.Should().Be(412);
        item.Describe().Should().Be("Dune [Media/Study] (page 120 of 412)");
    }

    [Fact]
    public async Task SearchAsync_StillExcludesHiddenRecords()
    {
        await using var fixture = new OrganizerDbFixture();
        await fixture.SeedAsync(
            new PersonalOrganizerRecord { Title = "Visible", Kind = PersonalOrganizerKinds.Note },
            new PersonalOrganizerRecord
            {
                Title = "Hidden",
                Kind = PersonalOrganizerKinds.Note,
                IsHidden = true
            });

        var items = await fixture.Adapter.SearchAsync(string.Empty, null, 10);

        items.Should().ContainSingle();
        items[0].Title.Should().Be("Visible");
    }

    [Fact]
    public async Task SearchAsync_WithholdsTheContentsOfASensitiveRecord()
    {
        await using var fixture = new OrganizerDbFixture();
        await fixture.SeedAsync(new PersonalOrganizerRecord
        {
            Title = "Bank login",
            Kind = PersonalOrganizerKinds.Account,
            Area = PersonalOrganizerAreas.Admin,
            Status = "Active",
            Description = $"password {Secret}",
            Notes = $"recovery codes {Secret}",
            CurrentPage = 7,
            IsSensitive = true
        });

        var item = (await fixture.Adapter.SearchAsync(string.Empty, null, 10))
            .Should().ContainSingle().Subject;

        item.IsRedacted.Should().BeTrue();
        item.Title.Should().Be(OrganizerItem.RedactedTitle);
        item.Description.Should().BeEmpty();
        item.Status.Should().BeEmpty();
        item.Area.Should().BeEmpty();

        // The page numbers go too. They are parsed out of the same free text that made the record
        // sensitive (see ResolveProgress), so leaving them would be a way to smuggle a number past
        // the blanking -- and "page 7" of a password record is not a fact the agent needs.
        item.CurrentPage.Should().BeNull();
        item.TotalPages.Should().BeNull();

        // The kind survives: it says what sort of thing was withheld without describing it.
        item.Kind.Should().Be(PersonalOrganizerKinds.Account);
    }

    /// <summary>
    /// The assertion that does not depend on the author having remembered which fields exist.
    ///
    /// It walks every string property of the item rather than the six known ones, so a field added
    /// later that carries content through the redaction fails here instead of shipping. Written this
    /// way after the UTF-16 byte-search in this project's own tooling produced a false negative on
    /// content that was definitely present.
    /// </summary>
    [Fact]
    public async Task SearchAsync_LeaksNothingFromASensitiveRecordThroughAnyStringField()
    {
        await using var fixture = new OrganizerDbFixture();
        await fixture.SeedAsync(new PersonalOrganizerRecord
        {
            Title = $"Login for {Secret}",
            Kind = PersonalOrganizerKinds.Account,
            Area = PersonalOrganizerAreas.Admin,
            Status = $"2fa {Secret}",
            Description = $"password {Secret}",
            Notes = $"seed phrase {Secret}",
            Url = $"https://example.com/{Secret}",
            IsSensitive = true
        });

        var item = (await fixture.Adapter.SearchAsync(string.Empty, null, 10))
            .Should().ContainSingle().Subject;

        var exposed = typeof(OrganizerItem)
            .GetProperties()
            .Where(p => p.PropertyType == typeof(string))
            .Select(p => (string?)p.GetValue(item) ?? string.Empty)
            .ToList();

        exposed.Should().NotContain(
            text => text.Contains(Secret, StringComparison.OrdinalIgnoreCase),
            "a sensitive record's contents must not reach the agent through any field");

        item.Describe().Should().NotContain(Secret);
    }

    /// <summary>
    /// The record is reported, not silently dropped.
    ///
    /// This is the whole reason the adapter withholds instead of filtering. Excluding sensitive
    /// records would make the agent answer "No records matched" about a record it can see, and the
    /// user has no way to tell that apart from a genuine absence. A false negative the user cannot
    /// check is worse than an incomplete answer they can.
    /// </summary>
    [Fact]
    public async Task SearchAsync_ReportsThatASensitiveRecordExistsRatherThanReportingNoMatch()
    {
        await using var fixture = new OrganizerDbFixture();
        await fixture.SeedAsync(
            new PersonalOrganizerRecord
            {
                Title = "Dune password",
                Kind = PersonalOrganizerKinds.Account,
                Description = $"dune {Secret}",
                IsSensitive = true
            },
            new PersonalOrganizerRecord
            {
                Title = "Chem app",
                Kind = PersonalOrganizerKinds.Project
            });

        // "dune" matches the sensitive record's title and description, and nothing else at all.
        var items = await fixture.Adapter.SearchAsync("dune", null, 10);

        items.Should().ContainSingle();
        items[0].IsRedacted.Should().BeTrue();
    }

    /// <summary>
    /// Withheld records sort last, even when they are the better textual match.
    ///
    /// A query can match a sensitive record's title without the user meaning to ask about it
    /// ("dune" here matches "Dune password" more strongly than it matches "Dune"). At the top of a
    /// five-item list that redacted line would push out the answer they did want.
    /// </summary>
    [Fact]
    public async Task SearchAsync_SortsWithheldRecordsLastEvenWhenTheyScoreHigher()
    {
        await using var fixture = new OrganizerDbFixture();
        await fixture.SeedAsync(
            new PersonalOrganizerRecord
            {
                Title = "Dune",
                Kind = PersonalOrganizerKinds.Media,
                Description = "Herbert"
            },
            new PersonalOrganizerRecord
            {
                // Scores higher than "Dune": title match plus a description match.
                Title = "Dune password",
                Kind = PersonalOrganizerKinds.Account,
                Description = "dune",
                IsSensitive = true
            });

        var items = await fixture.Adapter.SearchAsync("dune", null, 10);

        items.Should().HaveCount(2);
        items[0].IsRedacted.Should().BeFalse();
        items[0].Title.Should().Be("Dune");
        items[1].IsRedacted.Should().BeTrue();
    }

    [Fact]
    public async Task FindByIdAsync_AlsoWithholdsASensitiveRecord()
    {
        await using var fixture = new OrganizerDbFixture();
        var record = new PersonalOrganizerRecord
        {
            Title = $"Bank login {Secret}",
            Kind = PersonalOrganizerKinds.Account,
            Description = $"password {Secret}",
            IsSensitive = true
        };
        await fixture.SeedAsync(record);

        var item = await fixture.Adapter.FindByIdAsync(record.StableId);

        item.Should().NotBeNull();
        item!.IsRedacted.Should().BeTrue();
        item.Title.Should().Be(OrganizerItem.RedactedTitle);
        item.Description.Should().BeEmpty();
    }

    /// <summary>
    /// A hidden record is still readable by id, and a sensitive one is not — the two flags are not
    /// the same rule. Hidden is "do not volunteer this"; sensitive is "do not read this out".
    /// </summary>
    [Fact]
    public async Task FindByIdAsync_StillReadsAHiddenRecordButRedactsASensitiveOne()
    {
        await using var fixture = new OrganizerDbFixture();
        var hidden = new PersonalOrganizerRecord
        {
            Title = "Archived note",
            Kind = PersonalOrganizerKinds.Note,
            IsHidden = true
        };
        var sensitive = new PersonalOrganizerRecord
        {
            Title = "Archived login",
            Kind = PersonalOrganizerKinds.Account,
            Description = $"password {Secret}",
            IsSensitive = true
        };
        await fixture.SeedAsync(hidden, sensitive);

        // This path reads hidden records: a caller holding a stable id already knows the record
        // exists, so hiding it here would only turn a readable answer into a confusing null.
        var read = await fixture.Adapter.FindByIdAsync(hidden.StableId);
        read.Should().NotBeNull();
        read!.IsRedacted.Should().BeFalse();
        read.Title.Should().Be("Archived note");

        // ...but sensitivity is a different rule, and it survives the same call.
        var withheld = await fixture.Adapter.FindByIdAsync(sensitive.StableId);
        withheld.Should().NotBeNull();
        withheld!.IsRedacted.Should().BeTrue();
        withheld.Title.Should().Be(OrganizerItem.RedactedTitle);
    }

    /// <summary>
    /// The redaction is worth nothing if the write path can still target what it blanked. The
    /// confirmation prompt names the record and the write lands on it, so the two ends have to agree.
    ///
    /// This is driven against the real adapter on purpose. Through <see cref="StubOrganizerStore"/>
    /// the test could not fail: the stub matches its query against the item's own fields, and a
    /// withheld item's fields are blank, so the stub would drop the record before the tool ever saw
    /// it — passing for a reason that has nothing to do with the guard. The match has to happen on
    /// the *stored* title, which only the real adapter does.
    /// </summary>
    [Fact]
    public async Task SetBookProgressTool_RefusesToTargetASensitiveRecordEvenWhenTheNameMatches()
    {
        await using var fixture = new OrganizerDbFixture();
        await fixture.SeedAsync(new PersonalOrganizerRecord
        {
            Title = "Dune password",
            Kind = PersonalOrganizerKinds.Account,
            Description = $"dune {Secret}",
            IsSensitive = true
        });

        var tool = new SetBookProgressTool(fixture.Adapter);
        var invocation = Invocation(
            "set_book_progress", ("book", "Dune"), ("page", 120), ("total_pages", 412));

        var preview = await tool.PreviewAsync(invocation);
        var result = await tool.InvokeAsync(invocation);

        preview.CanApply.Should().BeFalse();
        preview.Description.Should().Contain("No book matching");
        result.Success.Should().BeFalse();

        // The safety property: the record is exactly as it was.
        var stored = (await fixture.Repository.GetAllAsync()).Single();
        stored.CurrentPage.Should().BeNull();
        stored.TotalPages.Should().BeNull();
    }

    /// <summary>
    /// The differential form of the test above, and the one that proves the guard is doing work.
    ///
    /// Two records match "Dune" and both are filed as <c>Media</c>: one readable, one sensitive.
    /// With the guard, the sensitive one is dropped and the write resolves cleanly to the readable
    /// one. Without it, both are candidates, the tool refuses to guess between them, and no write
    /// happens at all — so the <i>success</i> is what proves the exclusion. Asserting merely that
    /// nothing went wrong would have been satisfied by the broken version.
    ///
    /// The sensitive record is deliberately filed as <c>Media</c>, which today's classifier would
    /// never do — it forces <c>Account</c> onto every row it flags sensitive. Filing it as
    /// <c>Account</c> instead makes this test pass for the wrong reason: SetBookProgressTool's own
    /// Book/Media/Learning narrowing would be doing the excluding, and the guard could then be
    /// deleted with no test noticing. That is the entire argument for writing the guard
    /// independently of the kind invariant, and it only shows up in a test that steps outside the
    /// invariant. Confirmed by disabling the guard: this test fails.
    /// </summary>
    [Fact]
    public async Task SetBookProgressTool_TargetsTheReadableRecordWhenASensitiveOneAlsoMatches()
    {
        await using var fixture = new OrganizerDbFixture();
        await fixture.SeedAsync(
            new PersonalOrganizerRecord
            {
                Title = "Dune",
                Kind = PersonalOrganizerKinds.Media,
                CurrentPage = 10,
                TotalPages = 412
            },
            new PersonalOrganizerRecord
            {
                Title = "Dune password",
                Kind = PersonalOrganizerKinds.Media,
                Description = $"dune {Secret}",
                IsSensitive = true
            });

        var tool = new SetBookProgressTool(fixture.Adapter);
        var result = await tool.InvokeAsync(Invocation(
            "set_book_progress", ("book", "Dune"), ("page", 120), ("total_pages", 412)));

        result.Success.Should().BeTrue(result.Content);

        var records = await fixture.Repository.GetAllAsync();
        records.Single(r => r.Title == "Dune").CurrentPage.Should().Be(120);
        records.Single(r => r.IsSensitive).CurrentPage.Should().BeNull();
    }

    /// <summary>
    /// Builds an invocation directly rather than through the parser, so a test can state the
    /// arguments it means without the grammar's enum in the way.
    /// </summary>
    private static LlmToolInvocation Invocation(string name, params (string Key, object Value)[] arguments)
    {
        var values = new Dictionary<string, System.Text.Json.JsonElement>();
        foreach (var (key, value) in arguments)
        {
            values[key] = System.Text.Json.JsonSerializer.SerializeToElement(value);
        }

        return new LlmToolInvocation(name, values);
    }

    /// <summary>
    /// A real SQLite database in a temp directory, built the same way the organizer import tests
    /// build theirs, so there is one harness rather than two.
    /// </summary>
    private sealed class OrganizerDbFixture : IAsyncDisposable
    {
        private readonly string _directory =
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        private readonly DatabaseService _database;

        public OrganizerDbFixture()
        {
            SQLitePCL.Batteries_V2.Init();
            Directory.CreateDirectory(_directory);
            _database = new DatabaseService(new TestDatabasePathProvider(_directory));
            Repository = new PersonalOrganizerRepository(_database);
            Adapter = new OrganizerStoreAdapter(Repository);
        }

        public PersonalOrganizerRepository Repository { get; }

        public OrganizerStoreAdapter Adapter { get; }

        public async Task SeedAsync(params PersonalOrganizerRecord[] records)
        {
            foreach (var record in records)
            {
                await Repository.SaveAsync(record);
            }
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

        public TestDatabasePathProvider(string directory) => _directory = directory;

        public string GetDatabasePath(string databaseName) =>
            Path.Combine(_directory, databaseName);
    }
}
