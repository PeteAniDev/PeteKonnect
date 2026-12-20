using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace PeteKonnect.Core;

/// <summary>All of the app's data, in one SQLite file. Every change is saved at once.</summary>
public sealed class Database : IDisposable
{
    readonly SqliteConnection _db;
    SqliteTransaction? _tx;

    public string FilePath { get; }

    public Database(string path)
    {
        FilePath = path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString());
        _db.Open();
        Migrate();
    }

    public void Dispose() => _db.Dispose();

    void Migrate()
    {
        long version = Count("PRAGMA user_version");
        if (version > 4) throw new InvalidOperationException("This database was made by a newer PeteKonnect. Update the app to open it.");
        if (version == 0) InTransaction(() => Run("""
            CREATE TABLE games (
                id INTEGER PRIMARY KEY, name TEXT NOT NULL, steam_app_id INTEGER, store_url TEXT NOT NULL DEFAULT '',
                description TEXT NOT NULL DEFAULT '', genres TEXT NOT NULL DEFAULT '', similar_games TEXT NOT NULL DEFAULT '');
            CREATE TABLE contacts (
                id INTEGER PRIMARY KEY, primary_media TEXT NOT NULL DEFAULT '', name TEXT NOT NULL DEFAULT '', email TEXT NOT NULL DEFAULT '',
                audience TEXT, audience_estimated INTEGER NOT NULL DEFAULT 0, notes TEXT NOT NULL DEFAULT '', type TEXT NOT NULL DEFAULT 'Other',
                country TEXT NOT NULL DEFAULT '', language TEXT NOT NULL DEFAULT '', other_links TEXT NOT NULL DEFAULT '',
                followers INTEGER, average_views INTEGER, last_active TEXT, similar_covered TEXT NOT NULL DEFAULT '', stats_updated TEXT);
            CREATE TABLE outreach (
                game_id INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE,
                contact_id INTEGER NOT NULL REFERENCES contacts(id) ON DELETE CASCADE,
                coverability TEXT, status TEXT NOT NULL DEFAULT 'HaventContacted', last_contacted TEXT, follow_up TEXT,
                coverage_link TEXT NOT NULL DEFAULT '', PRIMARY KEY (game_id, contact_id));
            CREATE TABLE keys (
                id INTEGER PRIMARY KEY, game_id INTEGER NOT NULL REFERENCES games(id) ON DELETE RESTRICT, key TEXT NOT NULL UNIQUE,
                contact_id INTEGER REFERENCES contacts(id) ON DELETE RESTRICT, batch TEXT NOT NULL DEFAULT '',
                imported_at TEXT NOT NULL, assigned_at TEXT, sent_at TEXT);
            CREATE INDEX keys_contact ON keys(contact_id);
            CREATE TABLE templates (
                id INTEGER PRIMARY KEY, game_id INTEGER NOT NULL REFERENCES games(id) ON DELETE CASCADE, kind TEXT NOT NULL,
                language TEXT NOT NULL, subject TEXT NOT NULL DEFAULT '', body TEXT NOT NULL DEFAULT '', UNIQUE (game_id, kind, language));
            CREATE TABLE views (id INTEGER PRIMARY KEY, name TEXT NOT NULL, filter TEXT NOT NULL);
            PRAGMA user_version = 1;
            """));
        if (version < 2) InTransaction(() => Run("ALTER TABLE games ADD COLUMN languages TEXT NOT NULL DEFAULT ''; PRAGMA user_version = 2;"));
        if (version < 3) InTransaction(() => Run("ALTER TABLE games ADD COLUMN search_instructions TEXT NOT NULL DEFAULT ''; PRAGMA user_version = 3;"));
        if (version < 4) InTransaction(() => Run("ALTER TABLE outreach ADD COLUMN priority TEXT; PRAGMA user_version = 4;"));
    }

    /// <summary>Runs several changes as one: either all are saved or none.</summary>
    public void InTransaction(Action action)
    {
        if (_tx is not null) { action(); return; }
        using var tx = _db.BeginTransaction();
        _tx = tx;
        try { action(); tx.Commit(); }
        finally { _tx = null; }
    }

    // ------------------------------------------------------------------ backups

    /// <summary>Copies the database to <paramref name="folder"/>, then keeps the newest 20 copies and one per day for 30 days.</summary>
    public string Backup(string folder, DateTime now)
    {
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "petekonnect-" + now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".db");
        using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString()))
        {
            copy.Open();
            _db.BackupDatabase(copy);
        }
        var days = new HashSet<string>();
        var oldest = now.AddDays(-30).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        int index = 0;
        foreach (var old in Directory.GetFiles(folder, "petekonnect-????????-*.db").OrderByDescending(f => f, StringComparer.Ordinal))
        {
            var day = Path.GetFileName(old).Substring("petekonnect-".Length, 8);
            bool keepForDay = days.Add(day) && string.CompareOrdinal(day, oldest) >= 0;
            if (index++ >= 20 && !keepForDay) File.Delete(old);
        }
        return file;
    }

    // ------------------------------------------------------------------ games

    public List<Game> Games() => Query("SELECT * FROM games ORDER BY id", r => new Game
    {
        Id = r.Long("id"), Name = r.Text("name"), SteamAppId = r.LongOrNull("steam_app_id"), StoreUrl = r.Text("store_url"),
        Description = r.Text("description"), Genres = r.Text("genres"), SimilarGames = r.Text("similar_games"), Languages = r.Text("languages"),
        SearchInstructions = r.Text("search_instructions"),
    });

    public void Save(Game g)
    {
        (string, object?)[] p = [("$name", g.Name), ("$app", g.SteamAppId), ("$url", g.StoreUrl), ("$desc", g.Description), ("$genres", g.Genres), ("$similar", g.SimilarGames), ("$languages", g.Languages),
            ("$instructions", g.SearchInstructions)];
        if (g.Id == 0)
            g.Id = Insert("INSERT INTO games (name, steam_app_id, store_url, description, genres, similar_games, languages, search_instructions) VALUES ($name, $app, $url, $desc, $genres, $similar, $languages, $instructions)", p);
        else
            Run("UPDATE games SET name=$name, steam_app_id=$app, store_url=$url, description=$desc, genres=$genres, similar_games=$similar, languages=$languages, search_instructions=$instructions WHERE id=$id", [.. p, ("$id", g.Id)]);
    }

    /// <summary>Deletes a game with its templates and statuses. Refused while it has Steam keys.</summary>
    public void DeleteGame(long id)
    {
        if (Count("SELECT COUNT(*) FROM keys WHERE game_id=$id", ("$id", id)) > 0)
            throw new InvalidOperationException("This game still has Steam keys. Delete its keys first.");
        Run("DELETE FROM games WHERE id=$id", ("$id", id));
    }

    // ------------------------------------------------------------------ contacts

    public List<Contact> Contacts() => Query("SELECT * FROM contacts ORDER BY id", r => new Contact
    {
        Id = r.Long("id"), PrimaryMedia = r.Text("primary_media"), Name = r.Text("name"), Email = r.Text("email"),
        Audience = r.EnumOrNull<Rating>("audience"), AudienceEstimated = r.Long("audience_estimated") != 0, Notes = r.Text("notes"),
        Type = r.EnumOrNull<ContactType>("type") ?? ContactType.Other, Country = r.Text("country"), Language = r.Text("language"),
        OtherLinks = r.Text("other_links"), Followers = r.LongOrNull("followers"), AverageViews = r.LongOrNull("average_views"),
        LastActive = r.DateOrNull("last_active"), SimilarCovered = r.Text("similar_covered"), StatsUpdated = r.TimeOrNull("stats_updated"),
    });

    public void Save(Contact c)
    {
        (string, object?)[] p =
        [
            ("$media", c.PrimaryMedia), ("$name", c.Name), ("$email", c.Email), ("$audience", c.Audience?.ToString()), ("$estimated", c.AudienceEstimated ? 1 : 0),
            ("$notes", c.Notes), ("$type", c.Type.ToString()), ("$country", c.Country), ("$language", c.Language), ("$links", c.OtherLinks),
            ("$followers", c.Followers), ("$views", c.AverageViews), ("$active", Text(c.LastActive)), ("$similar", c.SimilarCovered), ("$stats", Text(c.StatsUpdated)),
        ];
        if (c.Id == 0)
            c.Id = Insert("""
                INSERT INTO contacts (primary_media, name, email, audience, audience_estimated, notes, type, country, language, other_links, followers, average_views, last_active, similar_covered, stats_updated)
                VALUES ($media, $name, $email, $audience, $estimated, $notes, $type, $country, $language, $links, $followers, $views, $active, $similar, $stats)
                """, p);
        else
            Run("""
                UPDATE contacts SET primary_media=$media, name=$name, email=$email, audience=$audience, audience_estimated=$estimated, notes=$notes, type=$type, country=$country,
                language=$language, other_links=$links, followers=$followers, average_views=$views, last_active=$active, similar_covered=$similar, stats_updated=$stats WHERE id=$id
                """, [.. p, ("$id", c.Id)]);
    }

    /// <summary>Deletes a contact. Refused while they hold Steam keys of any game, so a key that was given out never looks unused.</summary>
    public void DeleteContact(long id)
    {
        long keys = Count("SELECT COUNT(*) FROM keys WHERE contact_id=$id", ("$id", id));
        if (keys > 0) throw new InvalidOperationException($"This contact has {keys} Steam key{(keys == 1 ? "" : "s")}, counting every game. Unassign {(keys == 1 ? "it" : "them")} first.");
        Run("DELETE FROM contacts WHERE id=$id", ("$id", id));
    }

    public Dictionary<long, Outreach> OutreachFor(long gameId) => Query("SELECT * FROM outreach WHERE game_id=$g", r => new Outreach
    {
        GameId = gameId, ContactId = r.Long("contact_id"), Coverability = r.EnumOrNull<Rating>("coverability"), Priority = r.EnumOrNull<Rating>("priority"),
        Status = r.EnumOrNull<ContactStatus>("status") ?? ContactStatus.HaventContacted, LastContacted = r.DateOrNull("last_contacted"),
        FollowUp = r.DateOrNull("follow_up"), CoverageLink = r.Text("coverage_link"),
    }, ("$g", gameId)).ToDictionary(o => o.ContactId);

    public void Save(Outreach o) => Run("""
        INSERT INTO outreach (game_id, contact_id, coverability, priority, status, last_contacted, follow_up, coverage_link)
        VALUES ($g, $c, $cover, $priority, $status, $last, $follow, $link)
        ON CONFLICT (game_id, contact_id) DO UPDATE SET coverability=$cover, priority=$priority, status=$status, last_contacted=$last, follow_up=$follow, coverage_link=$link
        """, ("$g", o.GameId), ("$c", o.ContactId), ("$cover", o.Coverability?.ToString()), ("$priority", o.Priority?.ToString()), ("$status", o.Status.ToString()),
        ("$last", Text(o.LastContacted)), ("$follow", Text(o.FollowUp)), ("$link", o.CoverageLink));

    // ------------------------------------------------------------------ keys

    public List<SteamKey> Keys(long gameId) => Query("SELECT * FROM keys WHERE game_id=$g ORDER BY id", ReadKey, ("$g", gameId));

    public List<SteamKey> KeysOf(long gameId, long contactId) =>
        Query("SELECT * FROM keys WHERE game_id=$g AND contact_id=$c ORDER BY assigned_at, id", ReadKey, ("$g", gameId), ("$c", contactId));

    public SteamKey? FindKey(string key) => Query("SELECT * FROM keys WHERE key=$k", ReadKey, ("$k", key)).FirstOrDefault();

    static SteamKey ReadKey(Row r) => new()
    {
        Id = r.Long("id"), GameId = r.Long("game_id"), Key = r.Text("key"), ContactId = r.LongOrNull("contact_id"), Batch = r.Text("batch"),
        ImportedAt = r.TimeOrNull("imported_at") ?? default, AssignedAt = r.TimeOrNull("assigned_at"), SentAt = r.TimeOrNull("sent_at"),
    };

    /// <summary>Adds a key. Returns false when it is already in the database, for this game or another.</summary>
    public bool AddKey(long gameId, string key, string batch, DateTime now) =>
        Run("INSERT INTO keys (game_id, key, batch, imported_at) VALUES ($g, $k, $b, $now) ON CONFLICT (key) DO NOTHING",
            ("$g", gameId), ("$k", key), ("$b", batch), ("$now", Text(now))) == 1;

    /// <summary>Gives free keys to a contact. If any of them is already taken, nothing is assigned.</summary>
    public void AssignKeys(IReadOnlyCollection<long> keyIds, long contactId, DateTime now) => InTransaction(() =>
    {
        foreach (var id in keyIds)
            if (Run("UPDATE keys SET contact_id=$c, assigned_at=$now WHERE id=$id AND contact_id IS NULL", ("$c", contactId), ("$now", Text(now)), ("$id", id)) != 1)
                throw new InvalidOperationException("One of these keys is already assigned to a contact. Nothing was assigned.");
    });

    /// <summary>Gives a contact the next <paramref name="count"/> free keys, oldest first. All or nothing.</summary>
    public void AssignNextKeys(long gameId, long contactId, int count, DateTime now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        InTransaction(() =>
        {
            var free = Query("SELECT id FROM keys WHERE game_id=$g AND contact_id IS NULL ORDER BY id LIMIT $n", r => r.Long("id"), ("$g", gameId), ("$n", count));
            if (free.Count < count)
                throw new InvalidOperationException((free.Count == 0 ? "No free keys are" : free.Count == 1 ? "Only 1 free key is" : $"Only {free.Count} free keys are") + " left for this game. Nothing was assigned.");
            AssignKeys(free, contactId, now);
        });
    }

    /// <summary>Makes a key free again. The caller asks the user first.</summary>
    public void UnassignKey(long keyId) => Run("UPDATE keys SET contact_id=NULL, assigned_at=NULL, sent_at=NULL WHERE id=$id", ("$id", keyId));

    /// <summary>Deletes a key that isn't assigned to anyone.</summary>
    public void DeleteKey(long keyId)
    {
        if (Run("DELETE FROM keys WHERE id=$id AND contact_id IS NULL", ("$id", keyId)) != 1)
            throw new InvalidOperationException("An assigned key can't be deleted. Unassign it first.");
    }

    // ------------------------------------------------------------------ templates

    public List<EmailTemplate> Templates(long gameId) => Query("SELECT * FROM templates WHERE game_id=$g ORDER BY id", r => new EmailTemplate
    {
        Id = r.Long("id"), GameId = gameId, Kind = r.EnumOrNull<TemplateKind>("kind") ?? TemplateKind.FirstContact,
        Language = r.Text("language"), Subject = r.Text("subject"), Body = r.Text("body"),
    }, ("$g", gameId));

    public void Save(EmailTemplate t)
    {
        (string, object?)[] p = [("$g", t.GameId), ("$kind", t.Kind.ToString()), ("$lang", t.Language), ("$subject", t.Subject), ("$body", t.Body)];
        if (t.Id == 0) t.Id = Insert("INSERT INTO templates (game_id, kind, language, subject, body) VALUES ($g, $kind, $lang, $subject, $body)", p);
        else Run("UPDATE templates SET kind=$kind, language=$lang, subject=$subject, body=$body WHERE id=$id AND game_id=$g", [.. p, ("$id", t.Id)]);
    }

    public void DeleteTemplate(long id) => Run("DELETE FROM templates WHERE id=$id", ("$id", id));

    /// <summary>Records that an email went out: status, dates, and the keys that were in it. Saved as one change.</summary>
    public void MarkSent(Outreach o, TemplateKind kind, IEnumerable<SteamKey> keysInEmail, DateTime now, int followUpDays) => InTransaction(() =>
    {
        // Someone who replied or covered the game stays that way.
        if (o.Status is not (ContactStatus.Replied or ContactStatus.Covered))
        {
            var next = kind switch
            {
                TemplateKind.FirstContact => ContactStatus.Contacted,
                TemplateKind.Reminder => ContactStatus.Reminder,
                _ => ContactStatus.ExtraReminder,
            };
            if (next > o.Status) o.Status = next;
            o.FollowUp = kind == TemplateKind.ExtraReminder || followUpDays <= 0 ? null : DateOnly.FromDateTime(now).AddDays(followUpDays);
        }
        o.LastContacted = DateOnly.FromDateTime(now);
        Save(o);
        foreach (var k in keysInEmail)
            Run("UPDATE keys SET sent_at=COALESCE(sent_at, $now) WHERE id=$id AND contact_id=$c", ("$now", Text(now)), ("$id", k.Id), ("$c", o.ContactId));
    });

    // ------------------------------------------------------------------ views

    public List<SavedView> Views() => Query("SELECT * FROM views ORDER BY id", r => new SavedView
    {
        Id = r.Long("id"), Name = r.Text("name"), Filter = JsonSerializer.Deserialize<ListFilter>(r.Text("filter")) ?? new(),
    });

    public void Save(SavedView v)
    {
        var json = JsonSerializer.Serialize(v.Filter);
        if (v.Id == 0) v.Id = Insert("INSERT INTO views (name, filter) VALUES ($n, $f)", ("$n", v.Name), ("$f", json));
        else Run("UPDATE views SET name=$n, filter=$f WHERE id=$id", ("$n", v.Name), ("$f", json), ("$id", v.Id));
    }

    public void DeleteView(long id) => Run("DELETE FROM views WHERE id=$id", ("$id", id));

    // ------------------------------------------------------------------ SQL helpers

    SqliteCommand Command(string sql, (string Name, object? Value)[] p)
    {
        var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = _tx;
        foreach (var (name, value) in p) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    int Run(string sql, params (string, object?)[] p) { using var cmd = Command(sql, p); return cmd.ExecuteNonQuery(); }
    long Count(string sql, params (string, object?)[] p) { using var cmd = Command(sql, p); return Convert.ToInt64(cmd.ExecuteScalar()); }
    long Insert(string sql, params (string, object?)[] p) => Count(sql + " RETURNING id", p);

    List<T> Query<T>(string sql, Func<Row, T> read, params (string, object?)[] p)
    {
        using var cmd = Command(sql, p);
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read()) list.Add(read(new Row(reader)));
        return list;
    }

    static string? Text(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    static string? Text(DateTime? t) => t?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    readonly struct Row(SqliteDataReader r)
    {
        object? Value(string col) { var v = r[col]; return v is DBNull ? null : v; }
        public string Text(string col) => Value(col) as string ?? "";
        public long Long(string col) => Convert.ToInt64(Value(col));
        public long? LongOrNull(string col) => Value(col) is object v ? Convert.ToInt64(v) : null;
        public T? EnumOrNull<T>(string col) where T : struct, Enum => Enum.TryParse<T>(Text(col), out var v) ? v : null;
        public DateOnly? DateOrNull(string col) => DateOnly.TryParse(Text(col), CultureInfo.InvariantCulture, out var d) ? d : null;
        public DateTime? TimeOrNull(string col) => DateTime.TryParse(Text(col), CultureInfo.InvariantCulture, out var d) ? d : null;
    }
}
