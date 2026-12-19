using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace PeteKonnect.Core.Find;

/// <summary>A problem to show to the user as it is written.</summary>
public sealed class FindException(string message) : Exception(message);

public static class Web
{
    const int MaxPageBytes = 3_000_000;

    /// <summary>For addresses found on the web: refuses the local machine and network, also after a redirect.</summary>
    public static HttpClient PublicClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All, MaxAutomaticRedirections = 5, UseProxy = false,
            ConnectCallback = async (context, ct) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
                var open = addresses.Where(IsPublic).ToArray();
                if (open.Length == 0) throw new HttpRequestException("Not a public address: " + context.DnsEndPoint.Host);
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await socket.ConnectAsync(open, context.DnsEndPoint.Port, ct); }
                catch { socket.Dispose(); throw; }
                return new NetworkStream(socket, ownsSocket: true);
            },
        };
        return Configure(new HttpClient(handler));
    }

    public static HttpClient ApiClient() => Configure(new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All }));

    static HttpClient Configure(HttpClient http)
    {
        http.Timeout = TimeSpan.FromSeconds(25);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; PeteKonnect/1.0)");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en,*;q=0.5");
        return http;
    }

    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6Multicast) return false;
        if (ip.AddressFamily != AddressFamily.InterNetwork) return !ip.Equals(IPAddress.IPv6Any);
        var b = ip.GetAddressBytes();
        return !(b[0] is 0 or 10 or >= 224 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and < 128));
    }

    /// <summary>The text of a web page with HTML codes decoded, or null when it can't be read.</summary>
    public static async Task<string?> PageAsync(HttpClient http, string? address, CancellationToken ct)
    {
        if (Links.ToWebUri(address) is not Uri uri) return null;
        if (Links.IsBilibili(uri.Host)) return null; // Bilibili refuses automated reading, so the app never tries
        try
        {
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType?.Contains("text", StringComparison.OrdinalIgnoreCase) == false) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[MaxPageBytes];
            int length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
            return WebUtility.HtmlDecode(Uri.UnescapeDataString(System.Text.Encoding.UTF8.GetString(buffer, 0, length)));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return null; } // unreachable, too slow, or not a page
    }
}

/// <summary>Short, forgiving reads from JSON answers.</summary>
static class JsonReads
{
    public static JsonElement? At(this JsonElement e, params string[] path)
    {
        foreach (var name in path)
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out e)) return null;
        return e;
    }

    public static string Str(this JsonElement e, params string[] path) => e.At(path) is { ValueKind: JsonValueKind.String } v ? v.GetString()!.Trim() : "";

    /// <summary>A number, also when the API writes it as text (YouTube does).</summary>
    public static long? Num(this JsonElement e, params string[] path) => e.At(path) switch
    {
        { ValueKind: JsonValueKind.Number } n when n.TryGetInt64(out var v) => v,
        { ValueKind: JsonValueKind.String } s when long.TryParse(s.GetString(), out var v) => v,
        _ => null,
    };

    public static IEnumerable<JsonElement> Items(this JsonElement e, params string[] path) =>
        e.At(path) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];

    public static DateOnly? Day(this JsonElement e, params string[] path) =>
        DateTimeOffset.TryParse(e.Str(path), System.Globalization.CultureInfo.InvariantCulture, out var t) ? DateOnly.FromDateTime(t.UtcDateTime) : null;
}
