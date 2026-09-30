namespace ChemCalculationAndManagementApp.Services.Asr;

/// <summary>
/// Which host the lab is running on.
///
/// Modelled as a value rather than read from MAUI's <c>DeviceInfo</c> at the point of use. That
/// keeps the harness free of a MAUI dependency, which matters because the test project compiles
/// these sources directly under plain <c>net9.0</c> where MAUI Essentials does not exist — and
/// because "which paths are structurally unavailable here" is exactly the kind of rule worth
/// testing rather than trusting.
/// </summary>
public enum AsrHostPlatform
{
    Windows,
    Android,

    /// <summary>Anything else — including a unit-test host.</summary>
    Other
}

/// <summary>
/// Resolves the current host from the compile-time target framework.
///
/// Uses the same <c>#if</c> symbols the rest of the project already gates on, so no runtime
/// platform API is involved and this compiles to <see cref="AsrHostPlatform.Other"/> on a desktop
/// test host.
/// </summary>
public static class AsrHost
{
    public static AsrHostPlatform Current
    {
        get
        {
#if ANDROID
            return AsrHostPlatform.Android;
#elif WINDOWS
            return AsrHostPlatform.Windows;
#else
            return AsrHostPlatform.Other;
#endif
        }
    }

    /// <summary>
    /// Whether a path that declares the given platform support can run here.
    ///
    /// A path is unavailable only when it supports *neither* this host's platform nor any other —
    /// i.e. when the only platforms it claims are ones we are not on. A path missing from this
    /// build is unavailable everywhere, so that is checked first.
    /// </summary>
    public static bool CanRun(AsrPathDescriptor path, AsrHostPlatform host)
    {
        if (path.Status == AsrPathStatus.NotImplemented)
        {
            return false;
        }

        if (path.MissingFromBuildReason is not null)
        {
            return false;
        }

        return host switch
        {
            AsrHostPlatform.Windows => path.WorksOnWindows,
            AsrHostPlatform.Android => path.WorksOnAndroid,

            // An unknown host gets the benefit of the doubt: the driver itself will produce a real
            // error if it cannot work, and reporting "skipped" for an environment we do not
            // recognise would hide genuine results.
            _ => true
        };
    }

    /// <summary>Human-readable reason a path cannot run here, or null when it can.</summary>
    public static string? ExplainUnavailable(AsrPathDescriptor path, AsrHostPlatform host)
    {
        if (CanRun(path, host))
        {
            return null;
        }

        if (path.Status == AsrPathStatus.NotImplemented)
        {
            return "No driver is wired up for this path yet.";
        }

        // Checked before the platform reasons: "this build does not contain it" is the more
        // specific and more actionable explanation when both apply.
        if (path.MissingFromBuildReason is not null)
        {
            return path.MissingFromBuildReason;
        }

        return host switch
        {
            AsrHostPlatform.Windows when path.WorksOnAndroid => "Android only — not available on this host.",
            AsrHostPlatform.Android when path.WorksOnWindows => "Windows only — not available on this host.",
            _ => "Not available on this host."
        };
    }
}
