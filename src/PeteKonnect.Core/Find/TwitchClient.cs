using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace PeteKonnect.Core.Find;

/// <summary>Twitch's Helix API with an app token. Twitch has no country, only a language.</summary>
public sealed class TwitchClient(HttpClient http, string clientId, string clientSecret)
{
    string? _token;

    async Task<JsonElement> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var _ = request;
        try
        {
            using var response = await http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            JsonElement root = default;
            try { using var doc = JsonDocument.Parse(text); root = doc.RootElement.Clone(); } catch (JsonException) { }
            if (response.IsSuccessStatusCode && root.ValueKind == JsonValueKind.Object) return root;
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new FindException("Twitch asked to slow down. Try again in a minute.");
            var message = root.ValueKind == JsonValueKind.Object ? root.Str("message") : "";
            throw new FindException($"Twitch refused the request: {(message.Length > 0 ? message : response.StatusCode.ToString())}");
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new FindException("Twitch didn't answer. Check the internet connection and try again.");
        }
    }

    async Task<JsonElement> GetAsync(string pathAndQuery, CancellationToken ct)
    {
        if (_token is null)
        {
            var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["client_id"] = clientId, ["client_secret"] = clientSecret, ["grant_type"] = "client_credentials" });
            _token = (await SendAsync(new HttpRequestMessage(HttpMethod.Post, "https://id.twitch.tv/oauth2/token") { Content = form }, ct)).Str("access_token");
        }
        var request = new HttpRequestMessage(HttpMethod.Get, "https://api.twitch.tv/helix/" + pathAndQuery);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        request.Headers.Add("Client-Id", clientId);
        return await SendAsync(request, ct);
    }

    /// <summary>Twitch's ID for a game with exactly this name, or null.</summary>
    public async Task<string?> GameIdAsync(string name, CancellationToken ct) =>
        (await GetAsync("games?name=" + Uri.EscapeDataString(name), ct)).Items("data").Select(g => g.Str("id")).FirstOrDefault(id => id.Length > 0);

    /// <summary>The past month's most watched streams of a game, optionally in one language.</summary>
    public async Task<List<VideoHit>> StreamsAsync(string gameId, string? languageCode, CancellationToken ct)
    {
        var query = $"videos?game_id={Uri.EscapeDataString(gameId)}&type=archive&period=month&sort=views&first=100" + (languageCode is null ? "" : "&language=" + languageCode);
        return (await GetAsync(query, ct)).Items("data").Select(v => new VideoHit(v.Str("user_id"), v.Str("title"), v.Str("language"), v.Str("url"))).ToList();
    }

    public async Task<List<Channel>> ChannelsAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var list = new List<Channel>();
        foreach (var batch in ids.Distinct().Chunk(100))
            list.AddRange(Read(await GetAsync("users?" + string.Join("&", batch.Select(id => "id=" + Uri.EscapeDataString(id))), ct)));
        return list;
    }

    public async Task<Channel?> ResolveAsync(string link, CancellationToken ct)
    {
        var path = Links.Normalize(link);
        if (!path.StartsWith("twitch.tv/", StringComparison.Ordinal)) return null;
        return Read(await GetAsync("users?login=" + Uri.EscapeDataString(path["twitch.tv/".Length..].Split('/')[0]), ct)).FirstOrDefault();
    }

    static IEnumerable<Channel> Read(JsonElement root) => root.Items("data").Select(u => new Channel
    {
        Id = u.Str("id"), Type = ContactType.Twitch, Name = u.Str("display_name"), Link = "https://www.twitch.tv/" + u.Str("login"), Description = u.Str("description"),
    });

    public async Task AddRecentStatsAsync(IReadOnlyList<Channel> channels, CancellationToken ct)
    {
        foreach (var c in channels)
        {
            var videos = (await GetAsync($"videos?user_id={Uri.EscapeDataString(c.Id)}&type=archive&first=10", ct)).Items("data").ToList();
            var views = videos.Select(v => v.Num("view_count")).OfType<long>().ToList();
            if (views.Count > 0) c.AverageViews = (long)views.Average();
            c.LastActive = videos.Select(v => v.Day("created_at")).Max();
            c.Language = videos.Select(v => Country.LanguageOf(v.Str("language"))).FirstOrDefault(l => l.Length > 0) ?? c.Language;
            c.Followers = (await GetAsync("channels/followers?first=1&broadcaster_id=" + Uri.EscapeDataString(c.Id), ct)).Num("total");
        }
    }
}
