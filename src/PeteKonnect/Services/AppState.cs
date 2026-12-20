using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Windows;
using PeteKonnect.Core;
using PeteKonnect.Core.Find;

namespace PeteKonnect.Services;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

/// <summary>What every screen shares: the database, the settings, the current game and its rows.</summary>
public sealed class AppState : ObservableObject
{
    readonly string _settingsFile;
    readonly bool _persistSettings;
    static readonly HttpClient Api = Web.ApiClient(), Pages = Web.PublicClient();

    public Database Db { get; }
    public AppSettings Settings { get; }
    public string DataFolder { get; }
    public ObservableCollection<Game> Games { get; }
    public List<ContactRow> Rows { get; private set; } = new();
    /// <summary>The rows were rebuilt: another game, an import, or added or removed contacts.</summary>
    public event Action? Reloaded;

    Game? _game;
    public Game? Game { get => _game; private set => Set(ref _game, value); }
    string _status = "";
    public string Status { get => _status; set => Set(ref _status, value); }

    public AppState(string dataFolder, bool persistSettings)
    {
        DataFolder = dataFolder;
        _persistSettings = persistSettings;
        _settingsFile = Path.Combine(dataFolder, "settings.json");
        Settings = AppSettings.Load(_settingsFile);
        Db = new Database(Path.Combine(dataFolder, "petekonnect.db"));
        Games = new(Db.Games());
        _game = Games.FirstOrDefault(g => g.Id == Settings.LastGameId) ?? Games.FirstOrDefault();
        LoadRows();
    }

    public void SaveSettings() { if (_persistSettings) Settings.Save(_settingsFile); }

    public void SelectGame(Game? game)
    {
        Game = game;
        Settings.LastGameId = game?.Id;
        SaveSettings();
        Reload();
        _ = UpdateLanguagesAsync();
    }

    /// <summary>The current game's languages were read from Steam again and changed.</summary>
    public event Action? LanguagesChanged;

    /// <summary>Reads the languages on the Steam page again, since translations get added over time. Without an answer the stored ones stay.</summary>
    public async Task UpdateLanguagesAsync()
    {
        if (Game is not Game game || game.SteamAppId is not long id) return;
        string languages;
        try { languages = await Steam.LanguagesAsync(id, default); }
        catch (FindException) { return; }
        // The game may have been edited or deleted while Steam was answering.
        if (languages.Length == 0 || languages == game.Languages || game.SteamAppId != id || !Games.Contains(game)) return;
        game.Languages = languages;
        Db.Save(game);
        LanguagesChanged?.Invoke();
    }

    /// <summary>The game's details were edited in place.</summary>
    public void GameEdited() => OnPropertyChanged(nameof(Game));

    public void Reload() { LoadRows(); Reloaded?.Invoke(); }

    void LoadRows()
    {
        if (Game is not Game game) { Rows = new(); return; }
        var outreach = Db.OutreachFor(game.Id);
        var keys = Db.Keys(game.Id).Where(k => k.ContactId is not null).ToLookup(k => k.ContactId!.Value);
        Rows = Db.Contacts().Select(c => new ContactRow(this, c, outreach.GetValueOrDefault(c.Id) ?? new Outreach { GameId = game.Id, ContactId = c.Id }, keys[c.Id].ToList())).ToList();
    }

    public SteamStore Steam => new(Api);

    public Finder Finder => new(
        Settings.YouTubeApiKey.Length > 0 ? new(Api, Settings.YouTubeApiKey) : null,
        Settings.TwitchClientId.Length > 0 && Settings.TwitchClientSecret.Length > 0 ? new(Api, Settings.TwitchClientId, Settings.TwitchClientSecret) : null,
        new ClaudeAi(Settings.AiModel), Pages, Settings.Audience);

    /// <summary>Updates channel numbers. Without <paramref name="rows"/>, only the ones that are getting old.</summary>
    public async Task RefreshStatsAsync(IReadOnlyList<ContactRow>? rows, CancellationToken ct)
    {
        var now = DateTime.Now;
        bool automatic = rows is null;
        rows ??= Rows.Where(r => r.Contact.StatsUpdated is DateTime t && now - t > Finder.RefreshAfter).ToList();
        if (rows.Count == 0) return;
        var byContact = rows.ToDictionary(r => r.Contact);
        var (updated, problems) = await Finder.RefreshAsync(byContact.Keys, new Progress<string>(s => Status = s), now, ct);
        foreach (var c in updated) { Db.Save(c); byContact[c].Refresh(); }
        int cleared = automatic ? ClearExpiredStats(rows, now) : 0;
        Status = $"Updated the numbers of {Plural(updated.Count, "contact")}."
            + (cleared > 0 ? $" Cleared {Plural(cleared, "contact")} whose YouTube numbers were over 30 days old." : "")
            + (problems.Count > 0 ? " " + string.Join(" ", problems.Distinct().Take(3)) : "");
    }

    int ClearExpiredStats(IEnumerable<ContactRow> rows, DateTime now)
    {
        int cleared = 0;
        foreach (var r in rows.Where(r => Finder.MustClearStats(r.Contact, now)))
        {
            (r.Contact.Followers, r.Contact.AverageViews, r.Contact.StatsUpdated) = (null, null, null);
            Db.Save(r.Contact);
            r.Refresh();
            cleared++;
        }
        return cleared;
    }

    public static string Plural(long n, string noun) => $"{n:N0} {noun}{(n == 1 ? "" : "s")}";

    /// <summary>Opens a web page in the browser. Anything that isn't http or https is ignored.</summary>
    public static void OpenWeb(string? link)
    {
        if (Links.ToWebUri(link) is Uri uri) Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    public static void Copy(string text)
    {
        // Another program can hold the clipboard for a moment.
        for (int i = 0; ; i++)
        {
            try { Clipboard.SetDataObject(text, true); return; }
            catch (System.Runtime.InteropServices.COMException) when (i < 5) { Thread.Sleep(50); }
        }
    }
}

public sealed record CoveredGame(string Name, string Link);

/// <summary>One line of the List: a contact with its outreach for the current game. Every edit is saved at once.</summary>
public sealed class ContactRow(AppState app, Contact contact, Outreach outreach, List<SteamKey> keys) : ObservableObject
{
    public static string[] RatingOptions { get; } = ["High", "Medium", "Low", ""];
    public static string[] StatusOptions { get; } = Enum.GetValues<ContactStatus>().Select(Labels.Of).ToArray();
    public static string[] TypeOptions { get; } = ["YouTube", "Twitch", "Bilibili", "Press", "Other"];

    public Contact Contact => contact;
    public Outreach Outreach => outreach;
    public List<SteamKey> Keys { get; private set; } = keys;

    /// <summary>Shows every value again after the contact was changed elsewhere.</summary>
    public void Refresh() => OnPropertyChanged("");

    public void ReloadKeys() { Keys = app.Db.KeysOf(outreach.GameId, contact.Id); Refresh(); }

    public string PrimaryMedia
    {
        get => contact.PrimaryMedia;
        set => Put(contact.PrimaryMedia, value, v => { contact.PrimaryMedia = v; if (contact.Type == ContactType.Other) contact.Type = Links.TypeOf(v); });
    }
    public string Name { get => contact.Name; set => Put(contact.Name, value, v => contact.Name = v); }
    public string Email { get => contact.Email; set => Put(contact.Email, value, v => contact.Email = v); }
    public bool EmailInvalid => contact.Email.Length > 0 && !Emails.IsValid(contact.Email);
    public string Notes { get => contact.Notes; set => Put(contact.Notes, value, v => contact.Notes = v); }
    public string Country { get => contact.Country; set => Put(contact.Country, value, v => contact.Country = v); }
    public string Language { get => contact.Language; set => Put(contact.Language, value, v => contact.Language = v); }
    public string OtherLinks { get => contact.OtherLinks; set => Put(contact.OtherLinks, value, v => contact.OtherLinks = v); }
    public string SimilarCovered { get => contact.SimilarCovered; set => Put(contact.SimilarCovered, value?.ReplaceLineEndings("\n"), v => contact.SimilarCovered = v); }
    public List<CoveredGame> SimilarItems => contact.SimilarCovered.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(line =>
    {
        int at = line.LastIndexOf(" - http", StringComparison.OrdinalIgnoreCase);
        return at > 0 ? new CoveredGame(line[..at], line[(at + 3)..]) : new CoveredGame(line, "");
    }).ToList();

    public string Type { get => contact.Type.ToString(); set { if (Enum.TryParse<ContactType>(value, out var t)) Put(contact.Type.ToString(), value, _ => contact.Type = t); } }
    public string Audience
    {
        get => Labels.Of(contact.Audience);
        set { if (value is not null) Put(Audience, value, v => { contact.Audience = Labels.ParseRating(v); contact.AudienceEstimated = false; }); }
    }
    public bool AudienceEstimated => contact.AudienceEstimated && contact.Audience is not null;
    public string Followers { get => contact.Followers?.ToString("N0") ?? ""; set => PutNumber(contact.Followers, value, v => contact.Followers = v); }
    public string AverageViews { get => contact.AverageViews?.ToString("N0") ?? ""; set => PutNumber(contact.AverageViews, value, v => contact.AverageViews = v); }
    public string StatsTip => contact.StatsUpdated is DateTime t ? $"Updated {t:d}" : "Typed in by hand";
    public string LastActive { get => Iso(contact.LastActive); set => PutDate(contact.LastActive, value, v => contact.LastActive = v, SaveContact); }

    public string Coverability { get => Labels.Of(outreach.Coverability); set { if (value is not null) Put(Coverability, value, v => outreach.Coverability = Labels.ParseRating(v), SaveOutreach); } }
    public string Priority { get => Labels.Of(outreach.Priority); set { if (value is not null) Put(Priority, value, v => outreach.Priority = Labels.ParseRating(v), SaveOutreach); } }
    public string Status { get => Labels.Of(outreach.Status); set { if (Labels.ParseStatus(value) is ContactStatus s) Put(Status, value, _ => outreach.Status = s, SaveOutreach); } }
    public string LastContacted { get => Iso(outreach.LastContacted); set => PutDate(outreach.LastContacted, value, v => outreach.LastContacted = v, SaveOutreach); }
    public string FollowUp { get => Iso(outreach.FollowUp); set => PutDate(outreach.FollowUp, value, v => outreach.FollowUp = v, SaveOutreach); }
    public string CoverageLink { get => outreach.CoverageLink; set => Put(outreach.CoverageLink, value, v => outreach.CoverageLink = v, SaveOutreach); }
    public bool IsDue => ListFilter.IsDue(outreach, DateOnly.FromDateTime(DateTime.Today));

    public string KeysText => Keys.Count switch { 0 => "", <= 2 => string.Join("\n", Keys.Select(k => k.Key)), _ => $"{Keys[0].Key}\n+{Keys.Count - 1} more" };

    // For sorting: by meaning, not by letter.
    public int AudienceOrder => (int?)contact.Audience ?? -1;
    public int CoverabilityOrder => (int?)outreach.Coverability ?? -1;
    /// <summary>High first, not set last, so one click on the header puts the most important contacts on top.</summary>
    public int PriorityOrder => outreach.Priority is Rating p ? Rating.High - p : 3;
    public int StatusOrder => (int)outreach.Status;
    public long FollowersOrder => contact.Followers ?? -1;
    public long ViewsOrder => contact.AverageViews ?? -1;
    public int KeysOrder => Keys.Count;

    void SaveContact() => app.Db.Save(contact);
    void SaveOutreach() => app.Db.Save(outreach);

    void Put(string current, string? value, Action<string> set, Action? save = null)
    {
        value = (value ?? "").Trim();
        if (current == value) return;
        set(value);
        (save ?? SaveContact)();
        Refresh();
    }

    void PutNumber(long? current, string? value, Action<long?> set)
    {
        value = (value ?? "").Trim();
        long? number = null;
        if (value.Length > 0)
        {
            if (!long.TryParse(value, NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var n) || n < 0) { app.Status = $"\"{value}\" isn't a whole number. Nothing was changed."; Refresh(); return; }
            number = n;
        }
        if (number == current) return;
        set(number);
        contact.StatsUpdated = null; // the user's own number now
        SaveContact();
        Refresh();
    }

    void PutDate(DateOnly? current, string? value, Action<DateOnly?> set, Action save)
    {
        value = (value ?? "").Trim();
        DateOnly? date = null;
        if (value.Length > 0)
        {
            if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && !DateOnly.TryParse(value, CultureInfo.CurrentCulture, out d))
            { app.Status = $"\"{value}\" isn't a date. Write it like 2026-12-31. Nothing was changed."; Refresh(); return; }
            date = d;
        }
        if (date == current) return;
        set(date);
        save();
        Refresh();
    }

    static string Iso(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
}
