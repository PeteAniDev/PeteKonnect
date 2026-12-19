using System.Text.RegularExpressions;

namespace PeteKonnect.Core;

public static partial class Links
{
    /// <summary>A web address the app may open: http or https only. Adds https:// when it is missing.</summary>
    public static Uri? ToWebUri(string? text)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0 || text.Contains(' ')) return null;
        if (!text.Contains("://")) text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https") && uri.Host.Contains('.')
            ? uri : null;
    }

    /// <summary>The same page written in different ways gives the same text, so contacts can be matched by link.</summary>
    public static string Normalize(string? text)
    {
        if (ToWebUri(text) is not Uri uri) return "";
        var host = uri.Host.ToLowerInvariant();
        foreach (var prefix in new[] { "www.", "m." })
            if (host.StartsWith(prefix, StringComparison.Ordinal)) host = host[prefix.Length..];
        var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimEnd('/');
        if (YouTubeVideoId(uri) is string video) return "youtube.com/watch?v=" + video;
        if (host == "youtube.com") path = YouTubeTab().Replace(path, "");
        // YouTube channel IDs are case-sensitive; handles, Twitch names and sites are not.
        // So are Bilibili's video IDs.
        if (!path.StartsWith("/channel/", StringComparison.OrdinalIgnoreCase) && !(IsBilibili(host) && path.StartsWith("/video/", StringComparison.OrdinalIgnoreCase))) path = path.ToLowerInvariant();
        return host + path;
    }

    /// <summary>The ID in a YouTube video link (watch, youtu.be, shorts or live), or null.</summary>
    public static string? YouTubeVideoId(Uri uri) => YouTubeVideo().Match(uri.AbsoluteUri) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"^https?://(?:(?:www\.|m\.)?youtube\.com/(?:watch\?(?:[^#]*&)?v=|shorts/|live/)|youtu\.be/)([0-9A-Za-z_-]{11})(?![0-9A-Za-z_-])")]
    private static partial Regex YouTubeVideo();

    public static bool IsBilibili(string host) => host.Equals("bilibili.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".bilibili.com", StringComparison.OrdinalIgnoreCase) || host.Equals("b23.tv", StringComparison.OrdinalIgnoreCase);

    public static ContactType TypeOf(string? link)
    {
        var n = Normalize(link);
        if (n.StartsWith("youtube.com", StringComparison.Ordinal)) return ContactType.YouTube;
        if (n.StartsWith("twitch.tv", StringComparison.Ordinal)) return ContactType.Twitch;
        if (IsBilibili(n.Split('/')[0])) return ContactType.Bilibili;
        return ContactType.Other;
    }

    [GeneratedRegex("/(videos|featured|about|streams|shorts|community|playlists)$", RegexOptions.IgnoreCase)]
    private static partial Regex YouTubeTab();
}

public static partial class Emails
{
    public static bool IsValid(string? text) => text is not null && Whole().IsMatch(text.Trim());

    /// <summary>Addresses written in a text, in order, without repeats. Image names such as logo@2x.png are left out.</summary>
    public static List<string> FindAll(string? text) =>
        Any().Matches(text ?? "").Select(m => m.Value.Trim('.', '-'))
            .Where(e => !FileName().IsMatch(e)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    const string Address = @"[A-Za-z0-9._%+\-]{1,64}@(?:[A-Za-z0-9\-]{1,63}\.){1,6}[A-Za-z]{2,24}";

    [GeneratedRegex("^" + Address + "$")]
    private static partial Regex Whole();

    [GeneratedRegex("(?<![A-Za-z0-9._%+-])" + Address)]
    private static partial Regex Any();

    [GeneratedRegex(@"\.(png|jpe?g|gif|webp|svg|avif|css|js)$", RegexOptions.IgnoreCase)]
    private static partial Regex FileName();
}
