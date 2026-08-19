using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.Services;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.PersonalOrganizer;

public class PersonalOrganizerClassifierTests
{
    [Fact]
    public void GithubRows_ClassifyAsProject()
    {
        var classifier = new PersonalOrganizerClassifier();
        var row = new PersonalOrganizerImportRow
        {
            SheetName = "messy",
            RowNumber = 2,
            Cells = new Dictionary<string, string>
            {
                ["name"] = "Chem app",
                ["url"] = "https://github.com/user/chem-app",
                ["progress"] = "active"
            }
        };

        var record = classifier.Classify(row);

        record.Kind.Should().Be(PersonalOrganizerKinds.Project);
        record.Area.Should().Be(PersonalOrganizerAreas.Programming);
        record.RepositoryUrl.Should().Be("https://github.com/user/chem-app");
        record.Status.Should().Be("Active");
        record.TagsCsv.Should().Contain("github");
    }

    [Fact]
    public void SecretLookingRows_AreSensitiveAccounts()
    {
        var classifier = new PersonalOrganizerClassifier();
        var row = new PersonalOrganizerImportRow
        {
            SheetName = "accounts",
            RowNumber = 5,
            Cells = new Dictionary<string, string>
            {
                ["service"] = "example",
                ["password"] = "REDACTED_PASSWORD"
            }
        };

        var record = classifier.Classify(row);

        record.Kind.Should().Be(PersonalOrganizerKinds.Account);
        record.IsSensitive.Should().BeTrue();
    }

    [Fact]
    public void ResourceSheets_ClassifyUrlRowsAsResources()
    {
        var classifier = new PersonalOrganizerClassifier();
        var row = new PersonalOrganizerImportRow
        {
            SheetName = "3d print",
            RowNumber = 1,
            Cells = new Dictionary<string, string>
            {
                ["Column1"] = "https://example.com/model.stl",
                ["Column2"] = "dragon print"
            }
        };

        var record = classifier.Classify(row);

        record.Kind.Should().Be(PersonalOrganizerKinds.Resource);
        record.TagsCsv.Should().Contain("3d-print");
    }

    [Fact]
    public void LanguageSheets_ClassifyRowsAsLearning()
    {
        var classifier = new PersonalOrganizerClassifier();
        var row = new PersonalOrganizerImportRow
        {
            SheetName = "German language",
            RowNumber = 2,
            Cells = new Dictionary<string, string>
            {
                ["Column1"] = "German lesson 1"
            }
        };

        var record = classifier.Classify(row);

        record.Kind.Should().Be(PersonalOrganizerKinds.Learning);
        record.Area.Should().Be(PersonalOrganizerAreas.Study);
    }

    [Theory]
    [InlineData("work client roadmap", PersonalOrganizerAreas.Work)]
    [InlineData("irl buy chemicals from store", PersonalOrganizerAreas.IRL)]
    [InlineData("home repair shelf", PersonalOrganizerAreas.Home)]
    [InlineData("doctor appointment", PersonalOrganizerAreas.Health)]
    public void NormalizeArea_MapsCommonContexts(string value, string expected)
    {
        PersonalOrganizerClassifier.NormalizeArea(value).Should().Be(expected);
    }

    [Fact]
    public void ToolSheets_WithGithubLinks_StayResources()
    {
        var classifier = new PersonalOrganizerClassifier();
        var row = new PersonalOrganizerImportRow
        {
            SheetName = "Code_Agent_Staff",
            RowNumber = 2,
            Cells = new Dictionary<string, string>
            {
                ["Column1"] = "https://github.com/Kilo-Org/kilocode",
                ["Column2"] = "integrated"
            }
        };

        var record = classifier.Classify(row);

        record.Kind.Should().Be(PersonalOrganizerKinds.Resource);
        record.RepositoryUrl.Should().Be("https://github.com/Kilo-Org/kilocode");
        record.TagsCsv.Should().Contain("github");
    }

    [Fact]
    public void HeaderlessUrlRows_PreferHumanTitleOverUrl()
    {
        var classifier = new PersonalOrganizerClassifier();
        var row = new PersonalOrganizerImportRow
        {
            SheetName = "Design",
            RowNumber = 2,
            Cells = new Dictionary<string, string>
            {
                ["Column1"] = "https://example.com/palette",
                ["Column2"] = "Emerald palette"
            }
        };

        var record = classifier.Classify(row);

        record.Title.Should().Be("Emerald palette");
        record.Url.Should().Be("https://example.com/palette");
    }

    [Fact]
    public void MusicRows_ClassifyAsMedia()
    {
        var classifier = new PersonalOrganizerClassifier();
        var row = new PersonalOrganizerImportRow
        {
            SheetName = "Music",
            RowNumber = 3,
            Cells = new Dictionary<string, string>
            {
                ["Column1"] = "Fallout 2 | Full Soundtrack"
            }
        };

        var record = classifier.Classify(row);

        record.Kind.Should().Be(PersonalOrganizerKinds.Media);
    }

    [Fact]
    public void EngineeringStudyRows_ClassifyAsLearning()
    {
        var classifier = new PersonalOrganizerClassifier();
        var row = new PersonalOrganizerImportRow
        {
            SheetName = "engeneering",
            RowNumber = 1,
            Cells = new Dictionary<string, string>
            {
                ["Column1"] = "надо изучать открытый кад"
            }
        };

        var record = classifier.Classify(row);

        record.Kind.Should().Be(PersonalOrganizerKinds.Learning);
    }

    [Fact]
    public void GoogleRedirectUrls_AreDecodedWhenTheyPointToRealTarget()
    {
        var cleaned = PersonalOrganizerClassifier.CleanUrl(
            "https://www.google.com/url?sa=E&q=https%3A%2F%2Fexample.com%2Fpart");

        cleaned.Should().Be("https://example.com/part");
    }

    [Fact]
    public void GroundingRedirectUrls_AreRemovedAsCitationNoise()
    {
        var classifier = new PersonalOrganizerClassifier();
        var row = new PersonalOrganizerImportRow
        {
            SheetName = "qudi",
            RowNumber = 38,
            Cells = new Dictionary<string, string>
            {
                ["Column1"] = "*   **Auxiliary Chamber Fan:** $25[[1](https://www.google.com/url?sa=E&q=https%3A%2F%2Fvertexaisearch.cloud.google.com%2Fgrounding-api-redirect%2Fabc)]"
            }
        };

        var record = classifier.Classify(row);

        record.Url.Should().BeEmpty();
        record.Title.Should().Be("* **Auxiliary Chamber Fan:** $25");
        record.RawText.Should().Be("* **Auxiliary Chamber Fan:** $25");
    }
}
