using ChemCalculationAndManagementApp.Services.Llm.Models;
using FluentAssertions;
using Xunit;

namespace ChemCalculationAndManagementApp.Tests.Services;

/// <summary>
/// The rule that decides whether a large model download may proceed on the current link.
///
/// Worth testing because it is exactly the kind of rule that fails silently: the download simply
/// refuses, and on the Windows build the refusal was then wiped from the UI before anyone could
/// read it — so the symptom was a button that appeared to do nothing.
/// </summary>
public class DownloadLinkPolicyTests
{
    [Fact]
    public void CellularOnlyIsMetered()
    {
        DownloadLinkPolicy.IsMetered(hasWifi: false, hasEthernet: false, hasCellular: true)
            .Should().BeTrue();
    }

    [Theory]
    [InlineData(true, false, false)]   // Wi-Fi
    [InlineData(false, true, false)]   // Ethernet
    [InlineData(true, false, true)]    // Wi-Fi and cellular both reported
    [InlineData(false, true, true)]    // Ethernet and cellular both reported
    [InlineData(false, false, false)]  // nothing classified
    public void AnythingThatIsNotPositivelyCellularIsAllowed(bool wifi, bool ethernet, bool cellular)
    {
        DownloadLinkPolicy.IsMetered(wifi, ethernet, cellular).Should().BeFalse();
    }

    [Fact]
    public void EthernetIsNotTreatedAsMetered()
    {
        // The regression this class exists for. "Wi-Fi only" used to be implemented as "the profile
        // list contains WiFi", which blocked a wired desktop — a link that cannot incur cellular
        // charges. That made every download fail on the PC build for no reason.
        DownloadLinkPolicy.IsMetered(hasWifi: false, hasEthernet: true, hasCellular: false)
            .Should().BeFalse();
    }

    [Fact]
    public void AnUnclassifiedLinkIsNotTreatedAsMetered()
    {
        // An empty profile list is "we could not tell", which is not evidence of a metered link.
        // Refusing on that basis is what breaks unrecognised hosts.
        DownloadLinkPolicy.IsMetered(hasWifi: false, hasEthernet: false, hasCellular: false)
            .Should().BeFalse();
    }

    [Fact]
    public void DescribeNamesTheLinkSoTheMessageCanBeCheckedAgainstReality()
    {
        DownloadLinkPolicy.Describe(true, false, false).Should().Be("Wi-Fi");
        DownloadLinkPolicy.Describe(false, true, false).Should().Be("Ethernet");
        DownloadLinkPolicy.Describe(false, false, true).Should().Be("cellular data");
        DownloadLinkPolicy.Describe(false, false, false).Should().Be("an unidentified connection");
    }
}
