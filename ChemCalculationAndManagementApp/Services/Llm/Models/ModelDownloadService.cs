using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ChemCalculationAndManagementApp.Services;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Networking;
using Microsoft.Maui.Storage;

namespace ChemCalculationAndManagementApp.Services.Llm.Models
{
    /// <summary>
    /// Resumable GGUF downloader targeting Hugging Face.
    ///
    /// Design notes worth keeping in mind if this is ever rewritten:
    ///
    /// * <b>Resume, not restart.</b> Model files here are 250 MB – 1.7 GB on a phone connection.
    ///   Progress is written to a sibling <c>.part</c> file and resumed with an HTTP Range
    ///   request, so an interrupted download costs only the bytes already lost. This also means
    ///   an Android process kill is survivable without a foreground service — the next launch
    ///   picks up where it left off.
    ///
    /// * <b>Atomic promote.</b> The file is only renamed to its final name after its length (and
    ///   hash, if pinned) verifies. Nothing half-written can ever look installed.
    ///
    /// * <b>Idle timeout, not total timeout.</b> A global HttpClient timeout would abort a large
    ///   download on a slow link. The guard here is per-read, so a stalled connection fails fast
    ///   while a slow-but-moving one is allowed to finish.
    ///
    /// * <b>Certificate validation is left on.</b> The rest of this app installs an
    ///   accept-any-certificate handler; model binaries must not be fetched that way.
    /// </summary>
    public sealed class ModelDownloadService : IModelDownloadService
    {
        private const string ModelsFolderName = "models";
        private const int CopyBufferSize = 81920;
        private const int ProgressReportIntervalMs = 250;
        private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);

        private readonly HttpClient _httpClient;
        private readonly ISettingsService _settingsService;
        private readonly string? _modelsRootOverride;

        public ModelDownloadService(
            HttpClient httpClient,
            ISettingsService settingsService,
            string? modelsRootOverride = null)
        {
            _httpClient = httpClient;
            _settingsService = settingsService;
            _modelsRootOverride = modelsRootOverride;
        }

        private string ModelsRoot => _modelsRootOverride ?? Path.Combine(FileSystem.AppDataDirectory, ModelsFolderName);

        public string GetInstalledPath(LocalModelDescriptor model)
        {
            var fileName = model.FileName ?? ResolveFileNameFromSuffix(model);
            return Path.Combine(ModelsRoot, fileName);
        }

        public Task<long> GetFreeSpaceBytesAsync() =>
            Task.FromResult(StorageSpace.GetAvailableFreeBytes(ModelsRoot));

        public async Task<LocalModelState> GetStateAsync(
            LocalModelDescriptor model,
            CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();

            var installedPath = GetInstalledPath(model);
            var partPath = installedPath + ".part";

            var installedBytes = File.Exists(installedPath) ? new FileInfo(installedPath).Length : 0L;
            var partialBytes = File.Exists(partPath) ? new FileInfo(partPath).Length : 0L;

            // A file shorter than the catalogue's estimate is treated as corrupt rather than
            // installed. The estimate is approximate, so allow a generous 10% shortfall before
            // calling it bad — a false negative here just means a re-download.
            var looksComplete = installedBytes > 0
                && installedBytes >= (long)(model.ApproxSizeBytes * 0.90);

            var state = looksComplete
                ? ModelInstallState.Installed
                : partialBytes > 0
                    ? ModelInstallState.PartiallyDownloaded
                    : ModelInstallState.NotInstalled;

            return new LocalModelState(model, state, installedBytes, partialBytes, installedPath);
        }

        public async Task<string> DownloadAsync(
            LocalModelDescriptor model,
            IProgress<ModelDownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(ModelsRoot);

            // Already done? Short-circuit before touching the network.
            var existing = await GetStateAsync(model, cancellationToken);
            if (existing.IsUsable)
            {
                return existing.InstalledPath;
            }

            EnsureNetworkPolicyAllows(model);
            await EnsureFreeSpaceAsync(model, cancellationToken);

            progress?.Report(new ModelDownloadProgress(0, model.ApproxSizeBytes, 0, null, "resolving"));

            var fileName = model.FileName ?? await ResolveFileNameAsync(model, cancellationToken);
            var finalPath = Path.Combine(ModelsRoot, fileName);
            var partPath = finalPath + ".part";

            var url = LocalModelCatalog.BuildDownloadUrl(model, fileName);
            var bytesOnDisk = File.Exists(partPath) ? new FileInfo(partPath).Length : 0L;

            // If a stale .part is already larger than the remote file, it is corrupt. Start over.
            if (bytesOnDisk > 0 && bytesOnDisk >= model.ApproxSizeBytes * 1.10)
            {
                Debug.WriteLine($"[ModelDownload] Discarding oversized .part ({bytesOnDisk} bytes) for {model.Id}");
                File.Delete(partPath);
                bytesOnDisk = 0;
            }

            await DownloadToPartFileAsync(model, url, partPath, bytesOnDisk, progress, cancellationToken);

            progress?.Report(new ModelDownloadProgress(
                new FileInfo(partPath).Length, new FileInfo(partPath).Length, 0, null, "verifying"));

            await VerifyAsync(model, partPath, cancellationToken);

            // Atomic promote — only now does the file become "installed".
            File.Move(partPath, finalPath, overwrite: true);
            Debug.WriteLine($"[ModelDownload] Installed {model.Id} -> {finalPath}");

            var finalLength = new FileInfo(finalPath).Length;
            progress?.Report(new ModelDownloadProgress(finalLength, finalLength, 0, TimeSpan.Zero, "done"));
            return finalPath;
        }

        private async Task DownloadToPartFileAsync(
            LocalModelDescriptor model,
            string url,
            string partPath,
            long bytesOnDisk,
            IProgress<ModelDownloadProgress>? progress,
            CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("ChemCalculationAndManagementApp/1.0 (on-device-llm)");

            // Ask to resume. Hugging Face serves from a CDN that honours Range, but the code
            // below still handles a 200 (Range ignored) by restarting cleanly.
            if (bytesOnDisk > 0)
            {
                request.Headers.Range = new RangeHeaderValue(bytesOnDisk, null);
            }

            var token = await GetAuthTokenIfConfiguredAsync(model);
            if (!string.IsNullOrEmpty(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await _httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // Our .part is at or past the end of the remote file. Drop it and let the caller
                // retry from zero rather than guessing whether it is complete.
                if (File.Exists(partPath))
                {
                    File.Delete(partPath);
                }
                throw new IOException(
                    $"Server rejected the resume offset for {model.Id}; partial file deleted. Retry the download.");
            }

            response.EnsureSuccessStatusCode();

            var isResuming = response.StatusCode == HttpStatusCode.PartialContent;
            if (!isResuming && bytesOnDisk > 0)
            {
                Debug.WriteLine($"[ModelDownload] Server ignored Range for {model.Id}; restarting from zero.");
                bytesOnDisk = 0;
            }

            var totalBytes = isResuming
                ? response.Content.Headers.ContentRange?.Length
                : response.Content.Headers.ContentLength;

            var fileMode = isResuming ? FileMode.Append : FileMode.Create;
            var received = bytesOnDisk;

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var destination = new FileStream(
                partPath, fileMode, FileAccess.Write, FileShare.None, CopyBufferSize, useAsync: true);

            var buffer = new byte[CopyBufferSize];
            var stopwatch = Stopwatch.StartNew();
            var lastReportMs = 0L;
            var bytesAtLastReport = received;
            var bytesPerSecond = 0d;

            // Linked CTS gives us a per-read idle timeout without imposing a total-download
            // timeout. Reset after every successful read; a stalled socket trips it.
            using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            try
            {
                while (true)
                {
                    idleCts.CancelAfter(IdleTimeout);
                    int read;
                    try
                    {
                        read = await source.ReadAsync(buffer.AsMemory(), idleCts.Token);
                    }
                    finally
                    {
                        idleCts.CancelAfter(Timeout.InfiniteTimeSpan);
                    }

                    if (read <= 0)
                    {
                        break;
                    }

                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    received += read;

                    if (stopwatch.ElapsedMilliseconds - lastReportMs >= ProgressReportIntervalMs)
                    {
                        var elapsedSinceReport = (stopwatch.ElapsedMilliseconds - lastReportMs) / 1000.0;
                        if (elapsedSinceReport > 0)
                        {
                            bytesPerSecond = (received - bytesAtLastReport) / elapsedSinceReport;
                        }
                        bytesAtLastReport = received;
                        lastReportMs = stopwatch.ElapsedMilliseconds;

                        TimeSpan? eta = null;
                        if (totalBytes is > 0 && bytesPerSecond > 0)
                        {
                            eta = TimeSpan.FromSeconds((totalBytes.Value - received) / bytesPerSecond);
                        }

                        progress?.Report(new ModelDownloadProgress(
                            received, totalBytes, bytesPerSecond, eta, "downloading"));
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Idle timeout rather than user cancellation. The .part file survives, so the
                // user can simply resume.
                throw new IOException(
                    $"Download of {model.Id} stalled (no data for {IdleTimeout.TotalSeconds:0}s). "
                    + "The partial file was kept — resume when the connection is back.");
            }

            await destination.FlushAsync(cancellationToken);

            // A short read means the connection dropped mid-stream. Keep the .part and fail so
            // the user can resume instead of loading a truncated model.
            if (totalBytes is > 0 && received < totalBytes.Value)
            {
                throw new IOException(
                    $"Download of {model.Id} ended early ({received} of {totalBytes} bytes). "
                    + "The partial file was kept — resume to finish it.");
            }

            progress?.Report(new ModelDownloadProgress(received, totalBytes ?? received, 0, null, "downloading"));
        }

        private async Task VerifyAsync(
            LocalModelDescriptor model,
            string partPath,
            CancellationToken cancellationToken)
        {
            var length = new FileInfo(partPath).Length;
            if (length <= 0)
            {
                throw new IOException($"Downloaded file for {model.Id} is empty.");
            }

            if (model.Sha256 is not { Length: > 0 } expected)
            {
                // No pinned hash: length is the only check available. This is why the catalogue
                // carries a Sha256 field — populate it before shipping.
                return;
            }

            await using var stream = File.OpenRead(partPath);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));

            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(partPath);
                throw new IOException(
                    $"Hash mismatch for {model.Id}: expected {expected}, got {actual}. "
                    + "The file was deleted; download it again.");
            }
        }

        public async Task DeleteAsync(LocalModelDescriptor model, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var path in new[] { GetInstalledPath(model), GetInstalledPath(model) + ".part" })
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    Debug.WriteLine($"[ModelDownload] Deleted {path}");
                }
            }
        }

        public async Task ClearOrphanedPartialsAsync(CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            if (!Directory.Exists(ModelsRoot))
            {
                return;
            }

            foreach (var partFile in Directory.EnumerateFiles(ModelsRoot, "*.part"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var installedPath = partFile[..^".part".Length];

                // A .part is orphaned when the final file already exists — the promote step must
                // have succeeded on a previous run.
                if (File.Exists(installedPath))
                {
                    try
                    {
                        File.Delete(partFile);
                        Debug.WriteLine($"[ModelDownload] Removed orphaned partial {partFile}");
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[ModelDownload] Could not remove {partFile}: {ex.Message}");
                    }
                }
            }
        }

        private void EnsureNetworkPolicyAllows(LocalModelDescriptor model)
        {
            var access = Connectivity.Current.NetworkAccess;
            if (access != NetworkAccess.Internet && access != NetworkAccess.ConstrainedInternet)
            {
                throw new IOException(
                    "No internet connection. Connect to a network and try again — "
                    + "the download will resume from where it stopped.");
            }

            if (!_settingsService.LocalLlmDownloadOverWifiOnly)
            {
                return;
            }

            var profiles = Connectivity.Current.ConnectionProfiles;
            var hasWifi = profiles.Contains(ConnectionProfile.WiFi);
            var hasEthernet = profiles.Contains(ConnectionProfile.Ethernet);
            var hasCellular = profiles.Contains(ConnectionProfile.Cellular);

            // Ethernet and unclassified links are deliberately allowed: the guard is about
            // avoiding cellular charges, not about the shape of the cable. See DownloadLinkPolicy.
            if (!DownloadLinkPolicy.IsMetered(hasWifi, hasEthernet, hasCellular))
            {
                return;
            }

            throw new IOException(
                $"'{model.DisplayName}' is {model.ApproxSizeDisplay} and the 'download over Wi-Fi "
                + $"only' setting is on, but this device is on {DownloadLinkPolicy.Describe(hasWifi, hasEthernet, hasCellular)}. "
                + "Connect to Wi-Fi or Ethernet, or turn that setting off.");
        }

        private async Task EnsureFreeSpaceAsync(LocalModelDescriptor model, CancellationToken cancellationToken)
        {
            var free = await GetFreeSpaceBytesAsync();
            if (free == StorageSpace.Unknown)
            {
                return;
            }

            if (free < model.RequiredFreeBytes)
            {
                throw new IOException(
                    $"Not enough storage. '{model.DisplayName}' needs "
                    + $"{ModelDownloadProgress.FormatBytes(model.RequiredFreeBytes)} free, "
                    + $"but only {ModelDownloadProgress.FormatBytes(free)} is available.");
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        private async Task<string?> GetAuthTokenIfConfiguredAsync(LocalModelDescriptor model)
        {
            if (!model.RequiresAuthToken)
            {
                return null;
            }

            var token = await _settingsService.GetHuggingFaceTokenAsync();
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new IOException(
                    $"'{model.DisplayName}' is hosted in a gated repository and needs a Hugging Face "
                    + "access token. Add one in Settings, then retry.");
            }

            return token;
        }

        /// <summary>
        /// Asks the Hugging Face API which files the repo actually contains and picks the one
        /// matching the catalogue suffix. This avoids hardcoding quant filenames, which drift
        /// when repos are re-uploaded.
        /// </summary>
        private async Task<string> ResolveFileNameAsync(LocalModelDescriptor model, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LocalModelCatalog.BuildRepoApiUrl(model));
            request.Headers.UserAgent.ParseAdd("ChemCalculationAndManagementApp/1.0 (on-device-llm)");

            var token = await _settingsService.GetHuggingFaceTokenAsync();
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            var repo = JsonSerializer.Deserialize<HuggingFaceRepoInfo>(json);

            var candidates = repo?.Siblings?
                .Select(s => s.FileName)
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f!)
                .Where(f => f.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                .ToList() ?? new List<string>();

            if (candidates.Count == 0)
            {
                throw new IOException($"No GGUF files found in {model.RepoId}.");
            }

            var match = candidates.FirstOrDefault(f =>
                f.EndsWith(model.FileNameSuffix, StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                throw new IOException(
                    $"Could not find a file ending in '{model.FileNameSuffix}' in {model.RepoId}. "
                    + $"Available: {string.Join(", ", candidates.Take(10))}");
            }

            Debug.WriteLine($"[ModelDownload] Resolved {model.Id} -> {match}");
            return match;
        }

        private static string ResolveFileNameFromSuffix(LocalModelDescriptor model) =>
            $"{model.Id}-{model.FileNameSuffix}";

        private sealed class HuggingFaceRepoInfo
        {
            [JsonPropertyName("siblings")]
            public List<HuggingFaceSibling>? Siblings { get; set; }
        }

        private sealed class HuggingFaceSibling
        {
            [JsonPropertyName("rfilename")]
            public string? FileName { get; set; }
        }
    }
}
