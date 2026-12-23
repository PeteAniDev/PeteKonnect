using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PeteKonnect.Core.Find;

namespace PeteKonnect.Services;

public sealed class AppSettings
{
    public string MyName { get; set; } = "";
    public int FollowUpDays { get; set; } = 7;
    public string AiModel { get; set; } = "sonnet";
    public AudienceRules Audience { get; set; } = new();
    /// <summary>Stored encrypted for this Windows user.</summary>
    [JsonConverter(typeof(ProtectedText))] public string YouTubeApiKey { get; set; } = "";
    public string TwitchClientId { get; set; } = "";
    [JsonConverter(typeof(ProtectedText))] public string TwitchClientSecret { get; set; } = "";

    public long? LastGameId { get; set; }
    public HashSet<string> HiddenColumns { get; set; } = new();
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Load(string file)
    {
        try { if (File.Exists(file)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Options) ?? new(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A broken settings file must not stop the app. Keep a copy, since saving replaces it.
            try { File.Copy(file, file + ".broken", overwrite: true); } catch (Exception) { }
        }
        return new();
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
        File.Move(temp, file, overwrite: true);
    }
}

sealed class ProtectedText : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var text = reader.GetString() ?? "";
        if (text.Length == 0) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return ""; } // copied from another computer: enter it again
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser)));
}

/// <summary>
/// Command line: <c>--data FOLDER</c> keeps the database and settings in another folder.
/// For automated checks, <c>--snapshot out.png [--tab list|find|keys|emails|templates] [--size 1500x860] [--view NAME] [--contact NAME] [--dialog settings|game|keys]
/// [--find youtube,twitch,bilibili,press] [--country NAME] [--person NAME]</c> draws the window off-screen and quits.
/// </summary>
public sealed class StartupOptions
{
    public string DataFolder { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PeteKonnect");
    public string? ExportIcon { get; private set; }
    public string? Snapshot { get; private set; }
    public string Tab { get; private set; } = "list";
    public string? View { get; private set; }
    public string? Contact { get; private set; }
    public string? Dialog { get; private set; }
    public string? Find { get; private set; }
    public string? Country { get; private set; }
    public string? Person { get; private set; }
    /// <summary>--embed=HWND: open inside this window (see <see cref="Embedding"/>).</summary>
    public nint EmbedIn { get; private set; }
    public int Width { get; private set; } = 1500;
    public int Height { get; private set; } = 860;

    public static StartupOptions Parse(string[] args)
    {
        var o = new StartupOptions { EmbedIn = Embedding.ParentFrom(args) };
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (args[i])
            {
                case "--data": o.DataFolder = Path.GetFullPath(Next()); break;
                case "--export-icon": o.ExportIcon = Next(); break;
                case "--snapshot": o.Snapshot = Path.GetFullPath(Next()); break;
                case "--tab": o.Tab = Next(); break;
                case "--view": o.View = Next(); break;
                case "--contact": o.Contact = Next(); break;
                case "--dialog": o.Dialog = Next(); break;
                case "--find": o.Find = Next(); break;
                case "--country": o.Country = Next(); break;
                case "--person": o.Person = Next(); break;
                case "--size":
                    var size = Next().Split('x');
                    if (size.Length == 2 && int.TryParse(size[0], out var w) && int.TryParse(size[1], out var h)) (o.Width, o.Height) = (w, h);
                    break;
            }
        }
        return o;
    }
}
