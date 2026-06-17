using ChemCalculationAndManagementApp.Services;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.PersonalOrganizer;

public class PersonalOrganizerSpreadsheetReaderTests
{
    [Fact]
    public async Task CsvReader_UsesHeaderRowAndSkipsBlankRows()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(path, "name,url,status\r\nChem app,https://github.com/user/chem,active\r\n,,\r\nPlan item,,idea\r\n");

        try
        {
            var reader = new PersonalOrganizerSpreadsheetReader();

            var rows = await reader.ReadAsync(path);

            rows.Should().HaveCount(2);
            rows[0].Cells["name"].Should().Be("Chem app");
            rows[0].Cells["url"].Should().Be("https://github.com/user/chem");
            rows[1].RowNumber.Should().Be(4);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task CsvReader_PreservesUrlFirstRowsForHeaderlessLists()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.csv");
        await File.WriteAllTextAsync(path, "https://example.com/first,first note\r\nhttps://example.com/second,second note\r\n");

        try
        {
            var reader = new PersonalOrganizerSpreadsheetReader();

            var rows = await reader.ReadAsync(path);

            rows.Should().HaveCount(2);
            rows[0].Cells["Column1"].Should().Be("https://example.com/first");
            rows[1].Cells["Column1"].Should().Be("https://example.com/second");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
