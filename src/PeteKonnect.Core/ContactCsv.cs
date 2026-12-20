using System.Globalization;
using System.Text;

namespace PeteKonnect.Core;

public sealed class CsvImportResult
{
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Unchanged { get; set; }
    public int KeysAssigned { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>Imports the outreach sheet (a CSV download) and exports the list in the same columns.</summary>
public static class ContactCsv
{
    static readonly string[] Headers =
    {
        "Primary Media", "Name", "Email", "Audience", "Coverability", "Notes", "Contact Status", "Steam Keys",
        "Priority", "Type", "Country", "Language", "Other Links", "Followers", "Average Views", "Last Active", "Similar Games Covered",
        "Last Contacted", "Follow-up Date", "Coverage Link",
    };

    const string FormulaStarts = "=+-@\t";

    /// <summary>Adds new contacts and fills the blanks of known ones. A value that is already in the app is never overwritten.</summary>
    public static CsvImportResult Import(Database db, long gameId, string csv, DateTime now)
    {
        var rows = Parse(csv);
        var result = new CsvImportResult();
        int headerRow = rows.FindIndex(r => r.Any(c => Same(c, "Name")) && r.Any(c => Same(c, "Email") || Same(c, "Primary Media")));
        if (headerRow < 0) throw new InvalidDataException("No header row found. The file needs a \"Name\" column and an \"Email\" or \"Primary Media\" column.");
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rows[headerRow].Length; i++) columns.TryAdd(rows[headerRow][i].Trim(), i);

        db.InTransaction(() =>
        {
            var contacts = db.Contacts();
            var outreach = db.OutreachFor(gameId);
            for (int i = headerRow + 1; i < rows.Count; i++)
                ImportRow(db, gameId, new SheetRow(rows[i], columns, i + 1, result.Warnings), contacts, outreach, result, now);
        });
        return result;
    }

    static void ImportRow(Database db, long gameId, SheetRow row, List<Contact> contacts, Dictionary<long, Outreach> outreach, CsvImportResult result, DateTime now)
    {
        var link = row["Primary Media"];
        var name = row["Name"];
        var email = row["Email"];
        if (email.Length > 0 && !Emails.IsValid(email))
        {
            var inside = Emails.FindAll(email);
            // Empty people chips in Google Sheets hold the placeholder "Name".
            if (inside.Count == 0 && !Same(email, "Name")) row.Warn($"\"{email}\" isn't an email address, left blank.");
            email = inside.FirstOrDefault() ?? "";
        }
        if (link.Length + name.Length + email.Length == 0) return;

        var contact = Find(contacts, link, name, email);
        bool isNew = contact is null;
        contact ??= new Contact();

        bool changed = false;
        string Fill(string current, string value)
        {
            if (current.Length > 0 || value.Length == 0) return current;
            changed = true;
            return value;
        }
        T? FillValue<T>(T? current, T? value) where T : struct
        {
            if (current is not null || value is null) return current;
            changed = true;
            return value;
        }

        contact.PrimaryMedia = Fill(contact.PrimaryMedia, link);
        contact.Name = Fill(contact.Name, name);
        contact.Email = Fill(contact.Email, email);
        contact.Notes = Fill(contact.Notes, row["Notes"]);
        contact.Country = Fill(contact.Country, row["Country"]);
        contact.Language = Fill(contact.Language, row["Language"]);
        contact.OtherLinks = Fill(contact.OtherLinks, row["Other Links"]);
        contact.SimilarCovered = Fill(contact.SimilarCovered, row["Similar Games Covered"]);
        contact.Audience = FillValue(contact.Audience, row.Rating("Audience"));
        contact.Followers = FillValue(contact.Followers, row.Number("Followers"));
        contact.AverageViews = FillValue(contact.AverageViews, row.Number("Average Views"));
        contact.LastActive = FillValue(contact.LastActive, row.Date("Last Active"));
        if (contact.Type == ContactType.Other)
        {
            var type = Enum.TryParse<ContactType>(row["Type"], true, out var t) && Enum.IsDefined(t) ? t : Links.TypeOf(contact.PrimaryMedia);
            if (type == ContactType.Other && contact.Notes.Contains("press", StringComparison.OrdinalIgnoreCase)) type = ContactType.Press;
            if (type != contact.Type) { contact.Type = type; changed = true; }
        }
        if (isNew || changed) db.Save(contact);
        if (isNew) contacts.Add(contact);
        bool anyChange = changed;

        // ---- per game
        changed = false;
        if (!outreach.TryGetValue(contact.Id, out var o)) outreach[contact.Id] = o = new Outreach { GameId = gameId, ContactId = contact.Id };
        o.Coverability = FillValue(o.Coverability, row.Rating("Coverability"));
        o.Priority = FillValue(o.Priority, row.Rating("Priority"));
        o.LastContacted = FillValue(o.LastContacted, row.Date("Last Contacted"));
        o.FollowUp = FillValue(o.FollowUp, row.Date("Follow-up Date"));
        o.CoverageLink = Fill(o.CoverageLink, row["Coverage Link"]);
        var statusText = row["Contact Status"];
        if (statusText.Length > 0)
        {
            if (Labels.ParseStatus(statusText) is not ContactStatus s) row.Warn($"unknown status \"{statusText}\", not imported.");
            else if (o.Status == ContactStatus.HaventContacted && s != o.Status) { o.Status = s; changed = true; }
        }
        if (changed) db.Save(o);
        anyChange |= changed;

        var keyText = row["Steam Keys"];
        var keys = KeyImport.FindAll(keyText);
        if (keyText.Length > 0 && keys.Count == 0) row.Warn($"\"{keyText}\" isn't a Steam key, not imported.");
        foreach (var key in keys)
        {
            db.AddKey(gameId, key, "Sheet import", now);
            var stored = db.FindKey(key)!;
            if (stored.GameId != gameId) row.Warn($"key {key} belongs to another game, not assigned.");
            else if (stored.ContactId is null) { db.AssignKeys([stored.Id], contact.Id, now); result.KeysAssigned++; anyChange = true; }
            else if (stored.ContactId != contact.Id) row.Warn($"key {key} is already assigned to someone else, not assigned.");
        }

        if (isNew) result.Added++;
        else if (anyChange) result.Updated++;
        else result.Unchanged++;
    }

    sealed class SheetRow(string[] cells, Dictionary<string, int> columns, int number, List<string> warnings)
    {
        public string this[string header]
        {
            get
            {
                var text = columns.TryGetValue(header, out int c) && c < cells.Length ? cells[c].Trim() : "";
                // Undo the quote that Export puts before a formula character.
                return text.Length > 1 && text[0] == '\'' && FormulaStarts.Contains(text[1]) ? text[1..] : text;
            }
        }

        public void Warn(string text) => warnings.Add($"Row {number}{(this["Name"].Length > 0 ? $" ({this["Name"]})" : "")}: {text}");

        public Rating? Rating(string header)
        {
            var rating = Labels.ParseRating(this[header]);
            if (this[header].Length > 0 && rating is null) Warn($"{header} \"{this[header]}\" isn't High, Medium or Low, left blank.");
            return rating;
        }

        public DateOnly? Date(string header)
        {
            var text = this[header];
            if (text.Length == 0) return null;
            if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                || DateOnly.TryParse(text, CultureInfo.CurrentCulture, out d)) return d;
            Warn($"{header} \"{text}\" isn't a date, left blank.");
            return null;
        }

        public long? Number(string header)
        {
            var text = this[header];
            if (text.Length == 0) return null;
            if (long.TryParse(text.Replace(",", "").Replace(" ", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return n;
            Warn($"{header} \"{text}\" isn't a whole number, left blank.");
            return null;
        }
    }

    /// <summary>Finds a contact by link, then email, then name. Two different channels that share an agency's email stay separate.</summary>
    public static Contact? Find(IReadOnlyList<Contact> contacts, string link, string name, string email)
    {
        var key = Links.Normalize(link);
        if (key.Length > 0 && contacts.FirstOrDefault(c => Links.Normalize(c.PrimaryMedia) == key) is Contact byLink) return byLink;

        bool OtherLink(Contact c) => key.Length > 0 && Links.Normalize(c.PrimaryMedia) is { Length: > 0 } theirs && theirs != key;
        if (email.Length > 0)
        {
            var sameEmail = contacts.Where(c => Same(c.Email, email)).ToList();
            if (sameEmail.FirstOrDefault(c => Same(c.Name, name)) is Contact exact) return exact;
            if (sameEmail.FirstOrDefault(c => !OtherLink(c) && (name.Length == 0 || c.Name.Length == 0)) is Contact byEmail) return byEmail;
        }
        bool OtherEmail(Contact c) => email.Length > 0 && c.Email.Length > 0 && !Same(c.Email, email);
        return name.Length == 0 ? null : contacts.FirstOrDefault(c => Same(c.Name, name) && !(OtherLink(c) && OtherEmail(c)));
    }

    public static string Export(Database db, long gameId, IEnumerable<Contact> contacts)
    {
        var outreach = db.OutreachFor(gameId);
        var keys = db.Keys(gameId).Where(k => k.ContactId is not null).ToLookup(k => k.ContactId!.Value, k => k.Key);
        var sb = new StringBuilder();
        Line(sb, Headers);
        foreach (var c in contacts)
        {
            var o = outreach.GetValueOrDefault(c.Id) ?? new Outreach();
            Line(sb, [c.PrimaryMedia, c.Name, c.Email, Labels.Of(c.Audience), Labels.Of(o.Coverability), c.Notes, Labels.Of(o.Status), string.Join("\n", keys[c.Id]),
                Labels.Of(o.Priority), c.Type.ToString(), c.Country, c.Language, c.OtherLinks, Number(c.Followers), Number(c.AverageViews),
                Iso(c.LastActive), c.SimilarCovered, Iso(o.LastContacted), Iso(o.FollowUp), o.CoverageLink]);
        }
        return sb.ToString();
    }

    static string Number(long? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "";
    static string Iso(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    static void Line(StringBuilder sb, IReadOnlyList<string> cells)
    {
        for (int i = 0; i < cells.Count; i++)
        {
            if (i > 0) sb.Append(',');
            var cell = cells[i];
            // Text from the web must not run as a formula when the file is opened in a spreadsheet.
            if (cell.Length > 0 && FormulaStarts.Contains(cell[0])) cell = "'" + cell;
            sb.Append(cell.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell);
        }
        sb.Append("\r\n");
    }

    /// <summary>Splits CSV text into rows. Quoted cells may hold commas, quotes and line breaks.</summary>
    public static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        for (int i = text.StartsWith('\uFEFF') ? 1 : 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch != '"') cell.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (ch == '"' && cell.Length == 0) quoted = true;
            else if (ch == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch is '\n' or '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                rows.Add(row.ToArray()); row.Clear();
            }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
