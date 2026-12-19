using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PeteKonnect.Core.Find;

/// <summary>Reads a game's name, description, genres and tags from its Steam page.</summary>
public sealed partial class SteamStore(HttpClient http)
{
    /// <summary>The app ID in a Steam link, or a plain number.</summary>
    public static long? ParseAppId(string? text)
    {
        text = text?.Trim() ?? "";
        var m = AppLink().Match(text);
        return long.TryParse(m.Success ? m.Groups[1].Value : text, out var id) && id > 0 ? id : null;
    }

    public static string UrlOf(long appId) => $"https://store.steampowered.com/app/{appId}/";

    public async Task<Game> LoadAsync(long appId, CancellationToken ct)
    {
        var data = await DetailsAsync(appId, ct);

        // The tags players see are only on the page itself; the app still works without them.
        var genres = new List<string>();
        try { genres.AddRange(ParseTags(await http.GetStringAsync(UrlOf(appId) + "?l=english", ct)).Take(8)); }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        if (genres.Count == 0) genres.AddRange(data.Items("genres").Select(g => g.Str("description")));

        return new Game
        {
            Name = data.Str("name"), SteamAppId = appId, StoreUrl = UrlOf(appId),
            Description = WebUtility.HtmlDecode(data.Str("short_description")), Genres = string.Join(", ", genres),
            Languages = ParseLanguages(data.Str("supported_languages")),
        };
    }

    /// <summary>Only the languages listed on the Steam page.</summary>
    public async Task<string> LanguagesAsync(long appId, CancellationToken ct) => ParseLanguages((await DetailsAsync(appId, ct)).Str("supported_languages"));

    /// <summary>"English&lt;strong&gt;*&lt;/strong&gt;, French&lt;br&gt;…" as "English, French".</summary>
    public static string ParseLanguages(string html) =>
        string.Join(", ", Markup().Replace(html.Split("<br", StringSplitOptions.None)[0], "").Replace("*", "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Markup();

    async Task<JsonElement> DetailsAsync(long appId, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={appId}&l=english&cc=us", ct));
            var entry = doc.RootElement.At(appId.ToString());
            if (entry?.At("success")?.ValueKind != JsonValueKind.True) throw new FindException($"Steam has no public page for app {appId}.");
            return entry.Value.At("data")!.Value.Clone();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new FindException("Steam didn't answer. Try again in a minute.");
        }
    }

    public static IEnumerable<string> ParseTags(string html) =>
        Tag().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value).Trim()).Where(t => t.Length > 1).Distinct();

    [GeneratedRegex(@"(?:/app/|^app/)(\d+)")]
    private static partial Regex AppLink();

    [GeneratedRegex("""<a[^>]*class="app_tag"[^>]*>([^<]+)</a>""")]
    private static partial Regex Tag();
}
