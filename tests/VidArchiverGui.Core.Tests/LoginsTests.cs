using VidArchiverGui.Core.Services;

namespace VidArchiverGui.Core.Tests;

public class LoginsTests
{
    [Theory]
    [InlineData("--username me --password hunter2 -x", "--username *** --password *** -x")]
    [InlineData("-u me -p hunter2 --video-password=abc", "-u *** -p *** --video-password=***")]
    [InlineData("--pass hunter2", "--pass ***")] // yt-dlp takes the start of an option
    [InlineData("--add-header Authorization:abc", "--add-header ***")]
    [InlineData("--proxy socks5://me:hunter2@host:1080", "--proxy socks5://***@host:1080")]
    [InlineData("--proxy=me:hunt/er2@host:8080", "--proxy=***@host:8080")]
    [InlineData("--proxy http://host:8080", "--proxy http://host:8080")]
    [InlineData("-- https://me:hunter2@example.com/video", "-- https://***@example.com/video")]
    [InlineData("-o a@b.%(ext)s --paths x --print title -- https://example.com/@channel", "-o a@b.%(ext)s --paths x --print title -- https://example.com/@channel")]
    public void Hides_logins_in_arguments(string args, string expected) =>
        Assert.Equal(expected, string.Join(' ', Logins.Hide(args.Split(' '))));

    [Fact]
    public void Hides_the_proxy_login_in_what_yt_dlp_prints()
    {
        var text = Assert.IsType<OutputEvent.Text>(YtDlpOutputParser.Parse("[debug] Proxy map: {'all': 'socks5://me:hunter2@host:1080'}"));
        Assert.Equal("[debug] Proxy map: {'all': 'socks5://***@host:1080'}", text.Line);

        var error = Assert.IsType<OutputEvent.Error>(YtDlpOutputParser.Parse("ERROR: can't reach http://me:hunter2@host:1080"));
        Assert.Equal("can't reach http://***@host:1080", error.Message);
        Assert.Equal("can't reach http://***@host:1080", YtDlpOutputParser.LastError("ERROR: can't reach http://me:hunter2@host:1080"));
    }
}
