using PeteKonnect.Core;

namespace PeteKonnect.Tests;

/// <summary>A database in its own temporary folder, with one game.</summary>
public sealed class Scratch : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("petekonnect-test-").FullName;
    public Database Db { get; }
    public Game Game { get; } = new() { Name = "Desktop Plinko", StoreUrl = "https://store.steampowered.com/app/5069840/" };
    public static readonly DateTime Now = new(2026, 12, 19, 12, 0, 0);

    public Scratch()
    {
        Db = new Database(Path.Combine(Folder, "test.db"));
        Db.Save(Game);
    }

    public Contact Add(string name, string email = "", string link = "")
    {
        var c = new Contact { Name = name, Email = email, PrimaryMedia = link };
        Db.Save(c);
        return c;
    }

    public void Dispose() { Db.Dispose(); Directory.Delete(Folder, true); }
}

public class KeyTests
{
    [Fact]
    public void Import_skips_duplicates_and_lists_bad_lines()
    {
        using var s = new Scratch();
        var r = KeyImport.Import(s.Db, s.Game.Id, "\uFEFFAAAAA-BBBBB-CCCC1\r\n\r\n aaaaa-bbbbb-cccc2 \r\nAAAAA-BBBBB-CCCC1\r\nnot a key\r\nAAAAA-BBBBB-CCCCC-DDDDD-EEEEE\r\nAAAAA-BBBBB-CCCCC-DDDDD", "a.txt", Scratch.Now);
        Assert.Equal((3, 1), (r.Added, r.Duplicates));
        Assert.Equal([(5, "not a key"), (7, "AAAAA-BBBBB-CCCCC-DDDDD")], r.Rejected);
        Assert.Contains(s.Db.Keys(s.Game.Id), k => k.Key == "AAAAA-BBBBB-CCCC2");
        Assert.Equal(3, KeyImport.Import(s.Db, s.Game.Id, "AAAAA-BBBBB-CCCC1\nAAAAA-BBBBB-CCCC2\nAAAAA-BBBBB-CCCCC-DDDDD-EEEEE", "a.txt", Scratch.Now).Duplicates);
    }

    [Fact]
    public void A_key_belongs_to_one_contact_and_a_failed_assignment_changes_nothing()
    {
        using var s = new Scratch();
        KeyImport.Import(s.Db, s.Game.Id, "AAAAA-AAAAA-AAAA1\nAAAAA-AAAAA-AAAA2\nAAAAA-AAAAA-AAAA3", "", Scratch.Now);
        Contact a = s.Add("A"), b = s.Add("B");
        s.Db.AssignNextKeys(s.Game.Id, a.Id, 2, Scratch.Now);
        Assert.Equal(2, s.Db.KeysOf(s.Game.Id, a.Id).Count);

        var all = s.Db.Keys(s.Game.Id).Select(k => k.Id).Reverse().ToList(); // the free key comes first
        Assert.Throws<InvalidOperationException>(() => s.Db.AssignKeys(all, b.Id, Scratch.Now));
        Assert.Throws<InvalidOperationException>(() => s.Db.AssignNextKeys(s.Game.Id, b.Id, 2, Scratch.Now));
        Assert.Empty(s.Db.KeysOf(s.Game.Id, b.Id));

        s.Db.UnassignKey(s.Db.KeysOf(s.Game.Id, a.Id)[0].Id);
        s.Db.AssignNextKeys(s.Game.Id, b.Id, 2, Scratch.Now);
        Assert.Equal((1, 2), (s.Db.KeysOf(s.Game.Id, a.Id).Count, s.Db.KeysOf(s.Game.Id, b.Id).Count));
    }

    [Fact]
    public void Contacts_games_and_keys_in_use_cannot_be_deleted()
    {
        using var s = new Scratch();
        KeyImport.Import(s.Db, s.Game.Id, "AAAAA-AAAAA-AAAA1", "", Scratch.Now);
        var a = s.Add("A");
        s.Db.AssignNextKeys(s.Game.Id, a.Id, 1, Scratch.Now);
        Assert.Throws<InvalidOperationException>(() => s.Db.DeleteContact(a.Id));
        Assert.Throws<InvalidOperationException>(() => s.Db.DeleteGame(s.Game.Id));
        Assert.Throws<InvalidOperationException>(() => s.Db.DeleteKey(s.Db.Keys(s.Game.Id)[0].Id));
        s.Db.UnassignKey(s.Db.Keys(s.Game.Id)[0].Id);
        s.Db.DeleteContact(a.Id);
        s.Db.DeleteKey(s.Db.Keys(s.Game.Id)[0].Id);
        s.Db.DeleteGame(s.Game.Id);
        Assert.Empty(s.Db.Games());
    }
}

public class CsvTests
{
    const string Header = "Primary Media,Name,Email,Audience,Coverability,Notes,Contact Status,Steam Keys\r\n";

    [Fact]
    public void Imports_the_sheet()
    {
        using var s = new Scratch();
        var r = ContactCsv.Import(s.Db, s.Game.Id, Header
            + "https://www.youtube.com/@idlecub,Idle Cub,idlecub@example.com,High,Medium,\"Plays incremental games, covered \"\"Chillquarium\"\"\",Haven\u2019t Contacted,\r\n"
            + ",Denfaminico,Name,Medium,High,Japanese press,Ready To Contact,AAAAA-AAAAA-AAAA1\r\n"
            + ",,,,,,,\r\n"
            + "https://example.org/,Site,nonsense,Huge,Low,,Maybe,\r\n", Scratch.Now);
        Assert.Equal((3, 0, 1), (r.Added, r.Updated, r.KeysAssigned));
        Assert.Equal(3, r.Warnings.Count); // bad email, bad audience, unknown status
        Assert.All(r.Warnings, w => Assert.StartsWith("Row 5 (Site)", w));

        var all = s.Db.Contacts();
        Assert.Equal("Plays incremental games, covered \"Chillquarium\"", all[0].Notes);
        Assert.Equal((ContactType.YouTube, Rating.High), (all[0].Type, all[0].Audience));
        Assert.Equal((ContactType.Press, ""), (all[1].Type, all[1].Email));
        var o = s.Db.OutreachFor(s.Game.Id);
        Assert.Equal((ContactStatus.ReadyToContact, Rating.High), (o[all[1].Id].Status, o[all[1].Id].Coverability));
    }

    [Fact]
    public void Importing_again_adds_nobody_and_keeps_edits()
    {
        using var s = new Scratch();
        string csv = Header + "https://www.youtube.com/@IdleCub/videos,Idle Cub,idlecub@example.com,High,Medium,Idle games,Contacted,\r\n";
        ContactCsv.Import(s.Db, s.Game.Id, csv, Scratch.Now);
        var c = s.Db.Contacts()[0];
        c.Notes = "My edit"; c.Country = "";
        s.Db.Save(c);
        var r = ContactCsv.Import(s.Db, s.Game.Id, Header + "youtube.com/@idlecub,Renamed,other@example.com,Low,Low,Other,Covered,\r\n", Scratch.Now);
        Assert.Equal((0, 0, 1), (r.Added, r.Updated, r.Unchanged));
        c = Assert.Single(s.Db.Contacts());
        Assert.Equal(("My edit", "Idle Cub", Rating.High), (c.Notes, c.Name, c.Audience));
        Assert.Equal(ContactStatus.Contacted, s.Db.OutreachFor(s.Game.Id)[c.Id].Status);
    }

    [Fact]
    public void Matching_keeps_channels_of_one_agency_apart()
    {
        using var s = new Scratch();
        s.Add("Blitz", "mail@agency.com", "https://youtube.com/@blitz");
        var known = s.Db.Contacts();
        Assert.Null(ContactCsv.Find(known, "https://youtube.com/@other", "Other", "mail@agency.com"));
        Assert.NotNull(ContactCsv.Find(known, "https://twitch.tv/blitz", "blitz", "MAIL@agency.com"));
        Assert.NotNull(ContactCsv.Find(known, "", "", "mail@agency.com"));
        Assert.NotNull(ContactCsv.Find(known, "", "Blitz", ""));
        Assert.Null(ContactCsv.Find(known, "https://blitz.example", "Blitz", "someone@else.com"));
    }

    [Fact]
    public void Export_can_be_imported_back_and_disarms_formulas()
    {
        using var s = new Scratch();
        KeyImport.Import(s.Db, s.Game.Id, "AAAAA-AAAAA-AAAA1\nAAAAA-AAAAA-AAAA2", "", Scratch.Now);
        var c = s.Add("=HYPERLINK(\"x\")", "a@b.com", "https://a.com");
        c.Followers = 1200; c.LastActive = new(2026, 12, 1); c.SimilarCovered = "A - https://a.com/1\nB - https://a.com/2"; c.Type = ContactType.Press;
        s.Db.Save(c);
        s.Db.AssignNextKeys(s.Game.Id, c.Id, 2, Scratch.Now);
        s.Db.Save(new Outreach { GameId = s.Game.Id, ContactId = c.Id, Status = ContactStatus.Replied, Priority = Rating.High, FollowUp = new(2026, 12, 24) });
        var csv = ContactCsv.Export(s.Db, s.Game.Id, s.Db.Contacts());
        Assert.Contains("\"'=HYPERLINK", csv);

        using var other = new Scratch();
        var r = ContactCsv.Import(other.Db, other.Game.Id, csv, Scratch.Now);
        Assert.Empty(r.Warnings);
        Assert.Equal(2, r.KeysAssigned);
        var back = other.Db.Contacts()[0];
        Assert.Equal((c.Name, c.Followers, c.LastActive, c.SimilarCovered, c.Type), (back.Name, back.Followers, back.LastActive, back.SimilarCovered, back.Type));
        Assert.Equal((ContactStatus.Replied, new DateOnly(2026, 12, 24)), (other.Db.OutreachFor(other.Game.Id)[back.Id].Status, other.Db.OutreachFor(other.Game.Id)[back.Id].FollowUp));
        Assert.Equal(Rating.High, other.Db.OutreachFor(other.Game.Id)[back.Id].Priority);
    }

    [Fact]
    public void A_file_without_the_right_columns_is_refused() 
    {
        using var s = new Scratch();
        Assert.Throws<InvalidDataException>(() => ContactCsv.Import(s.Db, s.Game.Id, "a,b\r\n1,2", Scratch.Now));
    }
}

public class EmailTests
{
    static readonly EmailTemplate Template = new() { Kind = TemplateKind.FirstContact, Subject = "{game} for {name}", Body = "Hi {Name}\n{keys}\n{my_name} {typo}" };

    [Fact]
    public void Fills_fields_and_warns_about_gaps()
    {
        var game = new Game { Name = "Desktop Plinko" };
        var contact = new Contact { Name = "{keys}", Email = "a@b.com" };
        var mail = EmailComposer.Compose(Template, game, contact, [new() { Key = "K1" }, new() { Key = "K2" }], "Pete");
        Assert.Equal("Desktop Plinko for {keys}", mail.Subject);
        Assert.Equal("Hi {keys}\r\nK1\r\nK2\r\nPete {typo}", mail.Body);
        Assert.Equal(["{typo} isn't a known field."], mail.Warnings);
        Assert.Equal(2, mail.Keys.Count);

        var gaps = EmailComposer.Compose(Template, game, new Contact { Name = "A" }, [], "");
        Assert.Equal(4, gaps.Warnings.Count); // keys, my_name, typo, email
    }

    [Fact]
    public void Marking_as_sent_moves_the_status_forward_only()
    {
        using var s = new Scratch();
        KeyImport.Import(s.Db, s.Game.Id, "AAAAA-AAAAA-AAAA1", "", Scratch.Now);
        var c = s.Add("A");
        s.Db.AssignNextKeys(s.Game.Id, c.Id, 1, Scratch.Now);
        var o = new Outreach { GameId = s.Game.Id, ContactId = c.Id };
        s.Db.MarkSent(o, TemplateKind.FirstContact, s.Db.KeysOf(s.Game.Id, c.Id), Scratch.Now, 7);
        o = s.Db.OutreachFor(s.Game.Id)[c.Id];
        Assert.Equal((ContactStatus.Contacted, new DateOnly(2026, 12, 19), new DateOnly(2026, 12, 26)), (o.Status, o.LastContacted, o.FollowUp));
        Assert.NotNull(s.Db.KeysOf(s.Game.Id, c.Id)[0].SentAt);

        s.Db.MarkSent(o, TemplateKind.ExtraReminder, [], Scratch.Now, 7);
        Assert.Equal((ContactStatus.ExtraReminder, null), (o.Status, o.FollowUp));
        s.Db.MarkSent(o, TemplateKind.Reminder, [], Scratch.Now, 7);
        Assert.Equal(ContactStatus.ExtraReminder, o.Status);
        o.Status = ContactStatus.Covered;
        s.Db.MarkSent(o, TemplateKind.Reminder, [], Scratch.Now, 7);
        Assert.Equal(ContactStatus.Covered, o.Status);
    }

    [Fact]
    public void Picks_the_language_then_english()
    {
        EmailTemplate en = new() { Language = "English" }, ja = new() { Language = "Japanese" };
        Assert.Same(ja, EmailComposer.Pick([en, ja], TemplateKind.FirstContact, "japanese"));
        Assert.Same(en, EmailComposer.Pick([ja, en], TemplateKind.FirstContact, "French"));
        Assert.Null(EmailComposer.Pick([en], TemplateKind.Reminder, ""));
        Assert.Equal("mailto:a+b@c.com?subject=Hi%20%26%20bye&body=x%0D%0Ay", EmailComposer.MailTo("a+b@c.com", "Hi & bye", "x\r\ny").Replace("%2B", "+"));
        Assert.Equal("Chillquarium", EmailComposer.FirstSimilar("\nChillquarium - https://youtu.be/x\nOther"));
    }

    [Fact]
    public void Default_templates_only_use_known_fields()
    {
        var known = EmailComposer.Fields.Select(f => f.Field).ToList();
        foreach (var t in EmailComposer.Defaults(1))
            Assert.All(System.Text.RegularExpressions.Regex.Matches(t.Subject + t.Body, @"\{\w+\}"), m => Assert.Contains(m.Value, known));
    }
}

public class DataTests
{
    [Fact]
    public void Links_are_normalized()
    {
        Assert.Equal("youtube.com/@idlecub", Links.Normalize("https://www.YouTube.com/@IdleCub/videos?x=1"));
        Assert.NotEqual(Links.Normalize("https://youtube.com/channel/UCa"), Links.Normalize("https://youtube.com/channel/UCA"));
        Assert.Equal("", Links.Normalize("javascript:alert(1)"));
        Assert.Equal(Links.Normalize("https://youtu.be/dQw4w9WgXcQ"), Links.Normalize("https://www.youtube.com/watch?t=5&v=dQw4w9WgXcQ&x=1"));
        Assert.NotEqual(Links.Normalize("https://www.youtube.com/watch?v=aaaaaaaaaaa"), Links.Normalize("https://www.youtube.com/watch?v=bbbbbbbbbbb"));
        Assert.Equal(ContactType.YouTube, Links.TypeOf("https://youtu.be/dQw4w9WgXcQ"));
        Assert.Null(Links.ToWebUri("file:///c:/windows/notepad.exe"));
        Assert.Null(Links.ToWebUri("ftp://a.com"));
    }

    [Fact]
    public void Finds_emails_in_text() =>
        Assert.Equal(["pr@site.co.jp", "biz+key@a.com"], Emails.FindAll("Mail: pr@site.co.jp. or <biz+key@a.com>, PR@SITE.co.jp logo@2x.png @handle"));

    [Fact]
    public void Views_filter_and_survive_a_restart()
    {
        using var s = new Scratch();
        s.Db.Save(new SavedView { Name = "CN & JP", Filter = new() { Countries = ["China", "Japan"], Search = "press" } });
        var f = s.Db.Views()[0].Filter;
        var today = new DateOnly(2026, 12, 19);
        Assert.True(f.Matches(new() { Country = "Japan", Notes = "Japanese press" }, new(), today));
        Assert.False(f.Matches(new() { Country = "Japan" }, new(), today));
        Assert.False(f.Matches(new() { Country = "France", Notes = "press" }, new(), today));
        Assert.True(new ListFilter { Audience = [ListFilter.Blank] }.Matches(new(), new(), today));
        var important = new ListFilter { Priority = ["High"] }.Clone();
        Assert.True(important.Matches(new(), new() { Priority = Rating.High }, today));
        Assert.False(important.Matches(new(), new(), today));
        var due = new ListFilter { DueOnly = true };
        Assert.True(due.Matches(new(), new() { FollowUp = today }, today));
        Assert.False(due.Matches(new(), new() { FollowUp = today, Status = ContactStatus.Replied }, today));
        Assert.False(due.Matches(new(), new() { FollowUp = today.AddDays(1) }, today));
    }

    [Fact]
    public void A_database_of_the_first_version_is_updated_without_loss()
    {
        using var s = new Scratch();
        var a = s.Add("A");
        s.Db.Save(new Outreach { GameId = s.Game.Id, ContactId = a.Id, Status = ContactStatus.Contacted });
        s.Db.Dispose();
        using (var old = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={s.Db.FilePath};Pooling=False"))
        {
            old.Open();
            using var cmd = old.CreateCommand();
            cmd.CommandText = "ALTER TABLE games DROP COLUMN languages; ALTER TABLE games DROP COLUMN search_instructions; ALTER TABLE outreach DROP COLUMN priority; PRAGMA user_version = 1;";
            cmd.ExecuteNonQuery();
        }
        using (var db = new Database(s.Db.FilePath))
        {
            Assert.Single(db.Contacts());
            var game = db.Games().Single();
            Assert.Equal(("Desktop Plinko", ""), (game.Name, game.Languages));
            (game.Languages, game.SearchInstructions) = ("English, Japanese", "Skip VTubers\nOnly active ones");
            db.Save(game);
            var o = db.OutreachFor(game.Id)[a.Id];
            Assert.Equal((ContactStatus.Contacted, null), (o.Status, o.Priority));
            o.Priority = Rating.Medium;
            db.Save(o);
        }
        using var again = new Database(s.Db.FilePath);
        Assert.Equal(("English, Japanese", "Skip VTubers\nOnly active ones"), (again.Games().Single().Languages, again.Games().Single().SearchInstructions));
        Assert.Equal(Rating.Medium, again.OutreachFor(s.Game.Id)[a.Id].Priority);
    }

    [Fact]
    public void Backups_hold_the_data_and_old_ones_go()
    {
        using var s = new Scratch();
        s.Add("A");
        var folder = Path.Combine(s.Folder, "backups");
        string last = "";
        for (int i = 0; i < 25; i++) last = s.Db.Backup(folder, Scratch.Now.AddMinutes(i));
        Assert.Equal(20, Directory.GetFiles(folder).Length);
        for (int i = 1; i <= 25; i++) last = s.Db.Backup(folder, Scratch.Now.AddDays(i));
        Assert.Equal(26, Directory.GetFiles(folder).Length); // one per day
        using var copy = new Database(last);
        Assert.Single(copy.Contacts());
    }
}
