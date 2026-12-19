using System.Net;
using System.Text.Json;

namespace PeteKonnect.Core.Find;

/// <summary>A channel as a platform describes it.</summary>
public sealed class Channel
{
    public string Id { get; init; } = "";
    public ContactType Type { get; init; }
    public string Name { get; set; } = "";
    public string Link { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Country name, or empty when the platform doesn't say.</summary>
    public string Country { get; set; } = "";
    public string Language { get; set; } = "";
    public long? Followers { get; set; }
    public long? AverageViews { get; set; }
    public DateOnly? LastActive { get; set; }
    internal string Uploads { get; set; } = "";
}

/// <summary>A video found by a search: who made it and where it is.</summary>
public sealed record VideoHit(string ChannelId, string Title, string Text, string Url);

/// <summary>YouTube Data API v3. Searches have their own daily limit (100 by default); the other calls are cheap.</summary>
public sealed class YouTubeClient(HttpClient http, string apiKey)
{
    const int RecentVideos = 10;

    async Task<JsonElement> GetAsync(string resource, string query, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://www.googleapis.com/youtube/v3/{resource}?{query}");
        request.Headers.Add("X-Goog-Api-Key", apiKey); // in a header, so it never shows up in an error's address
        JsonElement root = default;
        HttpStatusCode status;
        try
        {
            using var response = await http.SendAsync(request, ct);
            status = response.StatusCode;
            try { using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)); root = doc.RootElement.Clone(); }
            catch (JsonException) { }
            if (response.IsSuccessStatusCode && root.ValueKind == JsonValueKind.Object) return root;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new FindException("YouTube didn't answer. Check the internet connection and try again.");
        }
        var reason = root.Items("error", "errors").Select(e => e.Str("reason")).FirstOrDefault() ?? "";
        if (reason is "quotaExceeded" or "dailyLimitExceeded" or "rateLimitExceeded" || status == HttpStatusCode.TooManyRequests)
            throw new FindException("Today's YouTube limit is used up. It resets at midnight Pacific Time.");
        var message = root.ValueKind == JsonValueKind.Object ? root.Str("error", "message") : "";
        throw new FindException($"YouTube refused the request: {(message.Length > 0 ? WebUtility.HtmlDecode(message) : status.ToString())}");
    }

    /// <summary>Recent gaming videos for a search text. Costs one of the daily searches.</summary>
    public async Task<List<VideoHit>> SearchAsync(string text, Country? country, DateTime since, CancellationToken ct)
    {
        var query = $"part=snippet&type=video&videoCategoryId=20&maxResults=50&order=relevance&publishedAfter={since:yyyy-MM-dd}T00:00:00Z&q={Uri.EscapeDataString(text)}";
        if (country is not null) query += $"&regionCode={country.Code}&relevanceLanguage={(country.LanguageCode == "zh" ? country.Code == "CN" ? "zh-Hans" : "zh-Hant" : country.LanguageCode)}";
        var root = await GetAsync("search", query, ct);
        return root.Items("items").Where(i => i.Str("id", "videoId").Length > 0).Select(i => new VideoHit(
            i.Str("snippet", "channelId"), WebUtility.HtmlDecode(i.Str("snippet", "title")), WebUtility.HtmlDecode(i.Str("snippet", "description")),
            "https://www.youtube.com/watch?v=" + i.Str("id", "videoId"))).ToList();
    }

    public async Task<List<Channel>> ChannelsAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var list = new List<Channel>();
        foreach (var batch in ids.Distinct().Chunk(50))
            list.AddRange(Read(await GetAsync("channels", ChannelParts + "&maxResults=50&id=" + string.Join(",", batch.Select(Uri.EscapeDataString)), ct)));
        return list;
    }

    /// <summary>The channel behind a youtube.com link, or null when YouTube doesn't find it.</summary>
    public async Task<Channel?> ResolveAsync(string link, CancellationToken ct)
    {
        var path = Links.Normalize(link);
        if (!path.StartsWith("youtube.com/", StringComparison.Ordinal)) return null;
        var parts = path["youtube.com/".Length..].Split('/');
        string? query = parts[0] switch
        {
            "channel" when parts.Length > 1 => "id=" + Uri.EscapeDataString(parts[1]),
            "user" when parts.Length > 1 => "forUsername=" + Uri.EscapeDataString(parts[1]),
            "c" when parts.Length > 1 => "forHandle=" + Uri.EscapeDataString(parts[1]),
            ['@', ..] or { Length: > 0 } when parts.Length == 1 && !parts[0].StartsWith("watch", StringComparison.Ordinal) && parts[0] is not ("playlist" or "results") => "forHandle=" + Uri.EscapeDataString(parts[0]),
            _ => null,
        };
        return query is null ? null : Read(await GetAsync("channels", ChannelParts + "&" + query, ct)).FirstOrDefault();
    }

    const string ChannelParts = "part=snippet,statistics,contentDetails";

    static IEnumerable<Channel> Read(JsonElement root) => root.Items("items").Select(i =>
    {
        var handle = i.Str("snippet", "customUrl");
        return new Channel
        {
            Id = i.Str("id"), Type = ContactType.YouTube, Name = i.Str("snippet", "title"), Description = i.Str("snippet", "description"),
            Link = "https://www.youtube.com/" + (handle.StartsWith('@') ? handle : "channel/" + i.Str("id")),
            Country = Country.NameOf(i.Str("snippet", "country")), Language = Country.LanguageOf(i.Str("snippet", "defaultLanguage")),
            Followers = i.At("statistics", "hiddenSubscriberCount")?.ValueKind == JsonValueKind.True ? null : i.Num("statistics", "subscriberCount"),
            Uploads = i.Str("contentDetails", "relatedPlaylists", "uploads"),
        };
    });

    /// <summary>Fills average views, last upload and spoken language from each channel's latest videos.</summary>
    public async Task AddRecentStatsAsync(IReadOnlyList<Channel> channels, CancellationToken ct)
    {
        var owner = new Dictionary<string, Channel>();
        foreach (var c in channels.Where(c => c.Uploads.Length > 0))
        {
            JsonElement root;
            try { root = await GetAsync("playlistItems", $"part=contentDetails&maxResults={RecentVideos}&playlistId={Uri.EscapeDataString(c.Uploads)}", ct); }
            catch (FindException ex) when (ex.Message.StartsWith("YouTube refused", StringComparison.Ordinal)) { continue; } // a channel without public videos
            foreach (var v in root.Items("items"))
            {
                owner[v.Str("contentDetails", "videoId")] = c;
                if (v.Day("contentDetails", "videoPublishedAt") is DateOnly day && (c.LastActive is null || day > c.LastActive)) c.LastActive = day;
            }
        }
        var stats = new List<(Channel Channel, long? Views, string Language)>();
        foreach (var batch in owner.Keys.Chunk(50))
            foreach (var v in (await GetAsync("videos", "part=snippet,statistics&maxResults=50&id=" + string.Join(",", batch.Select(Uri.EscapeDataString)), ct)).Items("items"))
                if (owner.TryGetValue(v.Str("id"), out var c)) stats.Add((c, v.Num("statistics", "viewCount"), Country.LanguageOf(v.Str("snippet", "defaultAudioLanguage"))));
        foreach (var group in stats.GroupBy(s => s.Channel))
        {
            var views = group.Where(s => s.Views is not null).Select(s => s.Views!.Value).ToList();
            if (views.Count > 0) group.Key.AverageViews = (long)views.Average();
            var spoken = group.Where(s => s.Language.Length > 0).GroupBy(s => s.Language).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
            if (spoken is not null) group.Key.Language = spoken;
        }
    }
}
