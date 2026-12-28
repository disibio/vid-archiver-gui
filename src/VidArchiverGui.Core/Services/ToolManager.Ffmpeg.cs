using System.IO.Compression;
using System.Runtime.InteropServices;

namespace VidArchiverGui.Core.Services;

/// <summary>ffmpeg: merges separate video and audio, and embeds thumbnails, subtitles and metadata.</summary>
public static partial class ToolManager
{
    private const string FfmpegReleaseBase = "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/";

    /// <summary>
    /// How long the app's own ffmpeg is kept before it's downloaded again. New builds come out daily under the same name,
    /// so there's always a newer one; this picks up fixes now and then without a large download every day.
    /// </summary>
    private static readonly TimeSpan FfmpegRefreshAge = TimeSpan.FromDays(60);

    private static readonly SemaphoreSlim FfmpegGate = new(1);

    private static string ManagedFfmpegPath => Path.Combine(AppPaths.BinDir, AppPaths.ExeName("ffmpeg"));

    /// <summary>
    /// Returns a value suitable for --ffmpeg-location (a folder or executable), or null to let the downloader search PATH.
    /// <paramref name="customPath"/> is the one chosen in Settings (<see cref="Models.AppSettings.FfmpegPath"/>), if any.
    /// </summary>
    public static string? ResolveFfmpeg(string? customPath)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            return File.Exists(customPath) || Directory.Exists(customPath) ? customPath : null;
        }

        if (File.Exists(ManagedFfmpegPath))
        {
            return ManagedFfmpegPath;
        }

        return ProcessHelper.FindOnPath("ffmpeg");
    }

    public static async Task<string?> GetFfmpegVersionAsync(string? customPath, CancellationToken ct = default)
    {
        var location = ResolveFfmpeg(customPath);
        if (location is null)
        {
            return null;
        }

        var exe = Directory.Exists(location) ? Path.Combine(location, AppPaths.ExeName("ffmpeg")) : location;
        return await TryRunAsync(exe, ["-version"], ct) is { ExitCode: 0 } r ? r.StdOut.Split('\n', 2)[0].Trim() : null;
    }

    /// <summary>
    /// Windows builds are .zip; Linux builds are .tar.xz, which .NET can't unpack itself, so we use the system's tar
    /// (present on practically every distro). macOS has no official static builds: Homebrew is the way there.
    /// </summary>
    public static bool CanDownloadFfmpeg => OperatingSystem.IsWindows() || (OperatingSystem.IsLinux() && ProcessHelper.FindOnPath("tar") is not null);

    /// <summary>Roughly how large the download is.</summary>
    public static string FfmpegDownloadSize => OperatingSystem.IsWindows() ? "≈200 MB" : "≈65 MB";

    /// <summary>Whether the ffmpeg in use is the app's own and was installed long enough ago to download it again.</summary>
    public static bool IsFfmpegDueForRefresh(string? customPath) =>
        CanDownloadFfmpeg && ResolveFfmpeg(customPath) == ManagedFfmpegPath && IsDueForRefresh(ManagedFfmpegPath, DateTime.UtcNow);

    internal static bool IsDueForRefresh(string file, DateTime utcNow) => utcNow - File.GetLastWriteTimeUtc(file) >= FfmpegRefreshAge;

    public static string FfmpegInstallHint =>
        OperatingSystem.IsMacOS() ? "Install ffmpeg with Homebrew: brew install ffmpeg"
        : OperatingSystem.IsLinux() ? "Install ffmpeg with your package manager, e.g. " + (FfmpegInstallCommand() ?? "sudo apt install ffmpeg")
        : "Use the Download button to install ffmpeg.";

    /// <summary>The install command for this system's package manager, if one is recognised.</summary>
    public static string? FfmpegInstallCommand()
    {
        if (OperatingSystem.IsMacOS())
        {
            return ProcessHelper.FindOnPath("brew") is not null ? "brew install ffmpeg" : null;
        }

        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        if (ProcessHelper.FindOnPath("apt-get") is not null)
        {
            return "sudo apt install ffmpeg";
        }

        if (ProcessHelper.FindOnPath("dnf") is not null)
        {
            return "sudo dnf install ffmpeg";
        }

        if (ProcessHelper.FindOnPath("pacman") is not null)
        {
            return "sudo pacman -S ffmpeg";
        }

        if (ProcessHelper.FindOnPath("zypper") is not null)
        {
            return "sudo zypper install ffmpeg";
        }

        return null;
    }

    public static Task DownloadFfmpegAsync(IProgress<TransferProgress>? progress = null, CancellationToken ct = default) =>
        CanDownloadFfmpeg
            ? WithGate(FfmpegGate, () => DownloadFfmpegCoreAsync(progress, ct), ct)
            : throw new PlatformNotSupportedException(FfmpegInstallHint);

    private static async Task DownloadFfmpegCoreAsync(IProgress<TransferProgress>? progress, CancellationToken ct)
    {
        var asset = FfmpegAsset();
        var work = CreateWorkFolder();
        var archivePath = Path.Combine(work, asset);
        var extractDir = Path.Combine(work, "ffmpeg");
        Directory.CreateDirectory(AppPaths.BinDir);
        try
        {
            // FFmpeg-Builds re-publishes "latest" in place; if it changes between these two requests the hash
            // check fails and the user can simply retry.
            var expected = ReleaseDownloader.FindChecksum(await ReleaseDownloader.GetTextAsync(FfmpegReleaseBase + "checksums.sha256", ct), asset)
                ?? throw new InvalidDataException($"{asset} is not listed in the release checksums; refusing to install it.");
            await ReleaseDownloader.DownloadFileAsync(FfmpegReleaseBase + asset, archivePath, progress, ct, expected);

            // Unpacking and copying hundreds of MB happens on a worker thread, so a caller on the UI thread isn't held up.
            if (asset.EndsWith(".zip", StringComparison.Ordinal))
            {
                await Task.Run(() => ZipFile.ExtractToDirectory(archivePath, extractDir), ct);
            }
            else
            {
                Directory.CreateDirectory(extractDir);
                var tar = await ProcessHelper.RunAsync(ProcessHelper.FindOnPath("tar")!, ["-xJf", archivePath, "-C", extractDir], ct);
                if (tar.ExitCode != 0)
                {
                    throw new InvalidDataException("Could not unpack ffmpeg (tar): " + tar.StdErr.Trim());
                }
            }

            await Task.Run(() => InstallUnpackedFfmpeg(extractDir, AppPaths.BinDir), ct);
        }
        finally
        {
            DeleteWorkFolder(work);
        }
    }

    /// <summary>Copies ffmpeg and ffprobe from an unpacked build into <paramref name="binDir"/>.</summary>
    internal static void InstallUnpackedFfmpeg(string extractDir, string binDir)
    {
        foreach (var name in new[] { AppPaths.ExeName("ffmpeg"), AppPaths.ExeName("ffprobe") })
        {
            var source = Directory.EnumerateFiles(extractDir, name, SearchOption.AllDirectories)
                .FirstOrDefault(f => Path.GetFileName(Path.GetDirectoryName(f)) == "bin")
                ?? throw new InvalidDataException($"{name} not found in the ffmpeg download");
            var target = Path.Combine(binDir, name);
            File.Copy(source, target + ".download", overwrite: true);
            // A copy keeps the time it was built. IsDueForRefresh needs the time it was installed, or it would download
            // ffmpeg on every start if new builds stopped coming out.
            File.SetLastWriteTimeUtc(target + ".download", DateTime.UtcNow);
            ReleaseDownloader.MakeExecutable(target + ".download");
            ReleaseDownloader.ReplaceFile(target + ".download", target);
        }
    }

    private static string FfmpegAsset()
    {
        var arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        if (OperatingSystem.IsWindows())
        {
            return arm ? "ffmpeg-master-latest-winarm64-gpl.zip" : "ffmpeg-master-latest-win64-gpl.zip";
        }

        return arm ? "ffmpeg-master-latest-linuxarm64-gpl.tar.xz" : "ffmpeg-master-latest-linux64-gpl.tar.xz";
    }
}
