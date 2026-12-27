using System.Diagnostics;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;

namespace AchievementHelper.Services;

/// <summary>
/// Downloads a new version, checks its SHA-256 and replaces the program file once the app has closed.
/// The program is a single file on every system, so the same steps update the installed and the portable app.
/// </summary>
// shortcut: Windows keeps showing the installed version number in "Installed apps"; run the installer instead if the app ever has more than one file.
public sealed class AppUpdater(HttpClient http, string assetName, string dataDirectory, string? programPath, string currentVersion)
{
    public const string InstallArgument = "--install-update";
    private const string DownloadPrefix = "https://github.com/Vasitos/AchievementHelper/releases/download/";
    private const long MaxDownloadBytes = 500L * 1024 * 1024;

    private readonly string _updatesFolder = Path.Combine(dataDirectory, "updates");
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _readyFile;

    /// <summary>The app must open again after installing, because the user pressed the button.</summary>
    public bool RestartRequested { get; set; }

    /// <summary>
    /// False in development builds, which have version 0.0.0, and when the program is in a folder the user cannot write to.
    /// </summary>
    public bool CanInstall(AppUpdateInfo update)
    {
        if (programPath is null || currentVersion == "0.0.0" || FindAsset(update) is null)
            return false;
        try
        {
            using var probe = new FileStream($"{programPath}.{Guid.NewGuid():N}", new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.DeleteOnClose
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Leaves the new version ready to install. Throws if it cannot be downloaded or its hash is not the published one.</summary>
    public async Task DownloadAsync(AppUpdateInfo update, CancellationToken ct = default)
    {
        var asset = FindAsset(update) ?? throw new InvalidDataException("The release has no valid download for this system.");
        var folder = Path.Combine(_updatesFolder, Path.GetFileName(update.LatestVersion));
        var program = Path.Combine(folder, OperatingSystemFileName());

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // The file only gets its final name after the check, so an existing one is complete.
            if (!File.Exists(program))
            {
                Platform.AppPaths.CreatePrivateDirectory(folder);
                var download = Path.Combine(folder, "download.part");
                await DownloadFileAsync(asset, download, ct).ConfigureAwait(false);
                if (assetName.EndsWith(".tar.gz", StringComparison.Ordinal))
                {
                    var unpacked = Path.Combine(folder, "unpacked.part");
                    await UnpackAsync(download, unpacked, ct).ConfigureAwait(false);
                    File.Delete(download);
                    download = unpacked;
                }
                File.Move(download, program, overwrite: true);
            }
            _readyFile = program;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Forgets a downloaded version, because the user turned automatic updates off.</summary>
    public void Discard() => _readyFile = null;

    /// <summary>Called when the app is closing. The new version waits for this process to end and takes its place.</summary>
    public void InstallOnExit()
    {
        if (_readyFile is null || programPath is null)
            return;
        Process.Start(new ProcessStartInfo(_readyFile)
        {
            ArgumentList =
            {
                InstallArgument, programPath,
                Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
                RestartRequested ? "restart" : "quit"
            }
        })?.Dispose();
    }

    /// <summary>Runs in the new version: copies it over the old program.</summary>
    public static void Install(string newProgram, string oldProgram, int oldProcessId, bool restart)
    {
        try
        {
            using var old = Process.GetProcessById(oldProcessId);
            old.WaitForExit(TimeSpan.FromSeconds(30));
        }
        catch (ArgumentException)
        {
            // It has already ended.
        }

        try
        {
            var copy = oldProgram + ".new";
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Copy(newProgram, copy, overwrite: true);
                    File.Move(copy, oldProgram, overwrite: true);
                    break;
                }
                catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException)
                {
                    // Windows keeps the file locked for a moment, for example while the antivirus reads it.
                    Thread.Sleep(500);
                }
            }
        }
        finally
        {
            // Also after a failure: the user asked for the app to come back, and the old version still works.
            if (restart)
                Process.Start(new ProcessStartInfo(oldProgram))?.Dispose();
        }
    }

    /// <summary>Deletes the downloads that are no longer newer than this version.</summary>
    public void DeleteOldDownloads()
    {
        try
        {
            foreach (var folder in Directory.Exists(_updatesFolder) ? Directory.GetDirectories(_updatesFolder) : [])
            {
                if (!UpdateCheckerService.IsNewer(Path.GetFileName(folder), currentVersion))
                    Directory.Delete(folder, recursive: true);
            }
        }
        catch
        {
            // The version that has just installed itself may still be closing. The next start tries again.
        }
    }

    private AppUpdateAsset? FindAsset(AppUpdateInfo update) => update.Assets?.FirstOrDefault(a =>
        a.Name == assetName &&
        a.Url.StartsWith(DownloadPrefix, StringComparison.Ordinal) &&
        a.Sha256.Length == 64);

    private string OperatingSystemFileName() =>
        assetName.EndsWith(".tar.gz", StringComparison.Ordinal) ? "AchievementHelper" : assetName;

    private async Task DownloadFileAsync(AppUpdateAsset asset, string path, CancellationToken ct)
    {
        // Only the headers count for the 20 second limit of the client: the file takes longer on a slow connection.
        using var response = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var file = File.Create(path))
        {
            var buffer = new byte[81920];
            long total = 0;
            while (true)
            {
                using var stalled = CancellationTokenSource.CreateLinkedTokenSource(ct);
                stalled.CancelAfter(TimeSpan.FromSeconds(60));
                int read = await source.ReadAsync(buffer, stalled.Token).ConfigureAwait(false);
                if (read == 0)
                    break;
                if ((total += read) > MaxDownloadBytes)
                    throw new InvalidDataException("The download is too big.");
                hash.AppendData(buffer, 0, read);
                await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }
        }

        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(path);
            throw new InvalidDataException("The download does not match its published SHA-256.");
        }
    }

    private static async Task UnpackAsync(string archive, string program, CancellationToken ct)
    {
        await using var file = File.OpenRead(archive);
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        await using var tar = new TarReader(gzip);
        while (await tar.GetNextEntryAsync(cancellationToken: ct).ConfigureAwait(false) is { } entry)
        {
            if (entry.Name != "AchievementHelper" || entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                continue;
            await entry.ExtractToFileAsync(program, overwrite: true, ct).ConfigureAwait(false);
            return;
        }
        throw new InvalidDataException("The archive has no program.");
    }
}
