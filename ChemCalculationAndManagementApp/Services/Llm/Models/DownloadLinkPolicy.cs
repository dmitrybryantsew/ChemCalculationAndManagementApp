namespace ChemCalculationAndManagementApp.Services.Llm.Models;

/// <summary>
/// Whether the current network link may carry a large model download.
///
/// <para>This rule lives outside <c>ModelDownloadService</c> on purpose. That service needs MAUI
/// Essentials (<c>Connectivity</c>, <c>FileSystem</c>) and is therefore excluded from the test
/// project, which left the rule unverifiable — and it was in fact wrong in two ways at once.</para>
///
/// <para><b>What went wrong.</b> "Download over Wi-Fi only" was implemented as "the profile list
/// contains <c>WiFi</c>". That rejects two links it has no business rejecting:</para>
/// <list type="bullet">
///   <item><description><b>Ethernet.</b> The guard exists to avoid burning cellular data. A wired
///   desktop is not metered, so the check blocked every download on the Windows build for no
///   reason — the click looked like it did nothing.</description></item>
///   <item><description><b>An unclassified link.</b> An empty or unrecognised profile list was
///   treated as "not Wi-Fi" and blocked. "We could not classify this connection" is not evidence
///   of a metered connection.</description></item>
/// </list>
///
/// <para><b>The rule.</b> Block only when the link is <i>positively known</i> to be cellular-only.
/// Anything else — Wi-Fi, Ethernet, or a link we cannot classify — is allowed.</para>
/// </summary>
public static class DownloadLinkPolicy
{
    /// <summary>
    /// True when the link should be refused for a large download: cellular, and nothing else.
    /// </summary>
    public static bool IsMetered(bool hasWifi, bool hasEthernet, bool hasCellular) =>
        hasCellular && !hasWifi && !hasEthernet;

    /// <summary>
    /// Human-readable name for the link, used in the refusal message so the user can tell whether
    /// the complaint matches their actual situation.
    /// </summary>
    public static string Describe(bool hasWifi, bool hasEthernet, bool hasCellular)
    {
        if (hasWifi)
        {
            return "Wi-Fi";
        }

        if (hasEthernet)
        {
            return "Ethernet";
        }

        return hasCellular ? "cellular data" : "an unidentified connection";
    }
}
