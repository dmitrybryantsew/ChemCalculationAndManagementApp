using System;
using System.Threading;
using System.Threading.Tasks;

namespace ChemCalculationAndManagementApp.Services.Llm.Models
{
    public enum ModelInstallState
    {
        NotInstalled,

        /// <summary>A .part file exists from an interrupted download. Resumable.</summary>
        PartiallyDownloaded,

        Installed
    }

    /// <summary>What is on disk for one model right now.</summary>
    public sealed record LocalModelState(
        LocalModelDescriptor Model,
        ModelInstallState State,
        long InstalledBytes,
        long PartialBytes,
        string InstalledPath)
    {
        public bool IsUsable => State == ModelInstallState.Installed && InstalledBytes > 0;

        public string InstalledSizeDisplay => InstalledBytes >= 1024L * 1024 * 1024
            ? $"{InstalledBytes / (1024.0 * 1024 * 1024):0.00} GB"
            : $"{InstalledBytes / (1024.0 * 1024):0} MB";
    }

    /// <summary>
    /// Progress for a download in flight. Reported often, so it is a record of plain values —
    /// no allocation-heavy payloads.
    /// </summary>
    public sealed record ModelDownloadProgress(
        long BytesReceived,
        long? TotalBytes,
        double BytesPerSecond,
        TimeSpan? EstimatedRemaining,
        string Phase)
    {
        /// <summary>0..1, or null while the total is still unknown.</summary>
        public double? Fraction => TotalBytes is > 0
            ? Math.Clamp((double)BytesReceived / TotalBytes.Value, 0, 1)
            : null;

        public string Display => Fraction is { } f
            ? $"{f * 100:0}% · {FormatBytes(BytesReceived)} of {FormatBytes(TotalBytes ?? 0)}"
              + (EstimatedRemaining is { } eta ? $" · {eta:mm\\:ss} left" : string.Empty)
            : $"resolving… {FormatBytes(BytesReceived)}";

        public static string FormatBytes(long bytes) => bytes >= 1024L * 1024 * 1024
            ? $"{bytes / (1024.0 * 1024 * 1024):0.00} GB"
            : bytes >= 1024L * 1024
                ? $"{bytes / (1024.0 * 1024):0} MB"
                : $"{bytes / 1024.0:0} KB";
    }

    /// <summary>
    /// Downloads and manages GGUF model files.
    ///
    /// Everything lives in app-private storage (<c>FileSystem.AppDataDirectory</c>), which needs
    /// no runtime permission, is not visible to other apps, and is removed on uninstall. This is
    /// deliberately *not* the public Documents folder — that path is what forces this app to
    /// request MANAGE_EXTERNAL_STORAGE, and models have no reason to be there.
    /// </summary>
    public interface IModelDownloadService
    {
        /// <summary>Where a model file lives (or would live) once installed.</summary>
        string GetInstalledPath(LocalModelDescriptor model);

        Task<LocalModelState> GetStateAsync(LocalModelDescriptor model, CancellationToken cancellationToken = default);

        /// <summary>
        /// Resolves the file name if not pinned, checks free space and network policy, then
        /// downloads with resume. Returns the installed file path.
        ///
        /// Safe to call again after a failure: an existing .part file is resumed with an HTTP
        /// Range request rather than restarted.
        /// </summary>
        Task<string> DownloadAsync(
            LocalModelDescriptor model,
            IProgress<ModelDownloadProgress>? progress = null,
            CancellationToken cancellationToken = default);

        Task DeleteAsync(LocalModelDescriptor model, CancellationToken cancellationToken = default);

        /// <summary>Free bytes in the volume holding app data. Used for the pre-flight check.</summary>
        Task<long> GetFreeSpaceBytesAsync();

        /// <summary>Removes .part files for models that are not installed. Safe to call at startup.</summary>
        Task ClearOrphanedPartialsAsync(CancellationToken cancellationToken = default);
    }
}
