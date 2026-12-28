using System.Text.RegularExpressions;

namespace VidArchiverGui.Core.Services;

/// <summary>Takes user names and passwords out of what's shown in a download's log, as logs get pasted into bug reports.</summary>
public static partial class Logins
{
    private const string Hidden = "***";

    private static readonly string[] ProxyOptions = ["--proxy", "--geo-verification-proxy"];

    // What yt-dlp hides in its own -v output, plus the others that can hold a login.
    private static readonly string[] LoginOptions =
    [
        "-u", "--username", "-p", "--password", "-2", "--twofactor", "--video-password", "--ap-username", "--ap-password",
        "--client-certificate-password", "--add-headers", .. ProxyOptions,
    ];

    /// <summary>Hides the login in any address in <paramref name="text"/>: "socks5://user:password@host" becomes "socks5://***@host".</summary>
    public static string Hide(string text) => AddressLoginRegex().Replace(text, Hidden);

    /// <summary>The arguments with the values of login options, and logins in addresses, hidden.</summary>
    public static IReadOnlyList<string> Hide(IReadOnlyList<string> args)
    {
        var result = new List<string>(args.Count);
        string? option = null; // the login option whose value comes next
        foreach (var arg in args)
        {
            if (option is not null)
            {
                result.Add(HideValue(option, arg));
                option = null;
                continue;
            }

            var parts = arg.Split('=', 2);
            if (!IsLoginOption(parts[0]))
            {
                result.Add(Hide(arg));
            }
            else if (parts.Length == 2)
            {
                result.Add(parts[0] + "=" + HideValue(parts[0], parts[1]));
            }
            else
            {
                result.Add(arg);
                option = arg;
            }
        }

        return result;
    }

    // yt-dlp also takes the start of a long option (--pass for --password).
    private static bool IsLoginOption(string name) => LoginOptions.Any(o => IsOrStarts(name, o));

    private static bool IsOrStarts(string name, string option) =>
        name == option || (name.Length > 3 && name.StartsWith("--", StringComparison.Ordinal) && option.StartsWith(name, StringComparison.Ordinal));

    /// <summary>A proxy keeps its address, which is worth seeing in a log; it may have no scheme ("user:password@host").</summary>
    private static string HideValue(string option, string value) =>
        ProxyOptions.Any(o => IsOrStarts(option, o)) ? ProxyLoginRegex().Replace(value, "$1" + Hidden) : Hidden;

    [GeneratedRegex(@"(?<=://)[^/?#\s]+(?=@)")]
    private static partial Regex AddressLoginRegex();

    [GeneratedRegex(@"^([a-z][a-z0-9+.-]*://)?.+(?=@)", RegexOptions.IgnoreCase)]
    private static partial Regex ProxyLoginRegex();
}
