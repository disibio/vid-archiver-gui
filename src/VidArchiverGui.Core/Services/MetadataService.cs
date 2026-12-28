using VidArchiverGui.Core.Models;

namespace VidArchiverGui.Core.Services;

/// <summary>Reads just enough information about a URL (site, channel, playlist...) to route it.</summary>
public static class MetadataService
{
    /// <param name="cookieArgs">Cookie options chosen in the app; when present they replace any cookie options in the preset.</param>
    /// <param name="gentle">Pause between requests (see <see cref="DownloadRunner.GentleLookupArgs"/>).</param>
    public static async Task<MediaInfo> FetchAsync(string url, IReadOnlyList<string> presetArgs, ResolvedDownloader downloader,
        IReadOnlyList<string>? cookieArgs = null, string? proxy = null, bool gentle = false, CancellationToken ct = default)
    {
        var args = BuildArguments(url, presetArgs, downloader, cookieArgs, proxy, gentle);
        var result = await ProcessHelper.RunAsync(downloader.Path, args, ct);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StdOut))
        {
            throw new DownloaderException(YtDlpOutputParser.LastError(result.StdErr) ?? $"{downloader.Downloader.Name} exited with code {result.ExitCode}");
        }

        return MediaInfo.FromJson(url, result.StdOut);
    }

    // --flat-playlist + a single item keeps channel/playlist lookups fast. youtube-dl supports all of these too.
    // --ignore-config: the same options as the download (see DownloadRunner.BuildArguments).
    internal static List<string> BuildArguments(string url, IReadOnlyList<string> presetArgs, ResolvedDownloader downloader,
        IReadOnlyList<string>? cookieArgs, string? proxy, bool gentle) =>
    [
        "-J", "--flat-playlist", "--playlist-items", "1", "--no-warnings", "--encoding", "utf-8", "--ignore-config",
        .. gentle ? DownloadRunner.GentleLookupArgs(downloader.Flavor) : [],
        .. ArgumentParser.ExtractAccessOptions([.. ArgumentParser.ProxyArgs(proxy), .. ArgumentParser.WithCookies(presetArgs, cookieArgs ?? [])]),
        .. downloader.ExtraArgs,
        "--", url,
    ];
}
