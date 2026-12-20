using System.Net;
using System.Text;
using System.Text.Json;
using PeteKonnect.Core;
using PeteKonnect.Core.Find;

namespace PeteKonnect.Tests;

/// <summary>Answers web requests from a function, and remembers them.</summary>
sealed class FakeWeb(Func<HttpRequestMessage, (HttpStatusCode, string)> answer) : HttpMessageHandler
{
    public List<string> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (Requests) Requests.Add(request.RequestUri!.ToString());
        var (status, body) = answer(request);
        return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, body.StartsWith('{') ? "application/json" : "text/html") });
    }
}

sealed class FakeAi(params string[] answers) : IAi
{
    int _next;
    public List<string> Prompts { get; } = new();
    public List<AiWeb> Webs { get; } = new();

    public Task<JsonElement> AskAsync(string system, string prompt, string schema, AiWeb web, CancellationToken ct)
    {
        JsonDocument.Parse(schema); // a typo in a schema would only show up in a real run
        Prompts.Add(prompt);
        Webs.Add(web);
        return Task.FromResult(JsonDocument.Parse(answers[_next++]).RootElement.Clone());
    }
}

public class FindTests
{
    static readonly DateTime Now = new(2026, 12, 19);
    static readonly Game Plinko = new() { Name = "Desktop Plinko", Genres = "Idler", SimilarGames = "Chillquarium\nDesktop Defender" };
    static readonly Country Japan = Country.All.First(c => c.Code == "JP");

    internal static (HttpStatusCode, string) YouTube(HttpRequestMessage r)
    {
        Assert.Equal("yt-key", r.Headers.GetValues("X-Goog-Api-Key").Single());
        var url = r.RequestUri!.ToString();
        static string Video(string id, string channel, string title) => $$$"""{"id":{"videoId":"{{{id}}}"},"snippet":{"channelId":"{{{channel}}}","title":"{{{title}}}","description":""}}""";
        if (url.Contains("/search?")) return (HttpStatusCode.OK, url.Contains("q=Chillquarium")
            ? $$"""{"items":[{{Video("v1", "UC1", "I&#39;m playing CHILLQUARIUM!")}},{{Video("v2", "UC2", "Chillquarium review")}},{{Video("v3", "UC3", "Some other fish game")}}]}"""
            : $$"""{"items":[{{Video("v4", "UC1", "Desktop  Defender is fun")}}]}""");
        if (url.Contains("/channels?")) return (HttpStatusCode.OK, """
            {"items":[
             {"id":"UC1","snippet":{"title":"Idle Cub","customUrl":"@idlecub","description":"Business: cub@example.com","country":"JP"},"statistics":{"subscriberCount":"61000","hiddenSubscriberCount":false},"contentDetails":{"relatedPlaylists":{"uploads":"UU1"}}},
             {"id":"UC2","snippet":{"title":"US Channel","description":"","country":"US"},"statistics":{"subscriberCount":"5"},"contentDetails":{"relatedPlaylists":{"uploads":"UU2"}}}]}
            """);
        if (url.Contains("/playlistItems?")) return (HttpStatusCode.OK, """
            {"items":[{"contentDetails":{"videoId":"a","videoPublishedAt":"2026-12-01T10:00:00Z"}},{"contentDetails":{"videoId":"b","videoPublishedAt":"2026-12-10T10:00:00Z"}}]}
            """);
        return (HttpStatusCode.OK, """
            {"items":[{"id":"a","snippet":{"defaultAudioLanguage":"ja"},"statistics":{"viewCount":"40000"}},{"id":"b","snippet":{},"statistics":{"viewCount":"80000"}}]}
            """);
    }

    static Finder Make(HttpMessageHandler web, IAi ai) => new(new(new(web), "yt-key"), new(new(web), "id", "secret"), ai, new(web), new());

    [Fact]
    public async Task Press_emails_and_articles_are_checked()
    {
        var web = new FakeWeb(r => r.RequestUri!.Host switch
        {
            "good.example.com" when r.RequestUri.AbsolutePath == "/about" => (HttpStatusCode.OK, "<a href='mailto:pr&#64;good.example.com'>mail</a>"),
            "good.example.com" => (HttpStatusCode.OK, "<h1>Chillquarium review</h1>"),
            "bad.example.com" => (HttpStatusCode.OK, "<p>nothing here</p>"),
            _ => (HttpStatusCode.NotFound, ""),
        });
        static string Outlet(string name, string email) => $$"""
            {"name":"{{name}}","url":"https://{{name}}.example.com","email":"{{email}}","email_page":"https://{{name}}.example.com/about","contact_page":"","country":"japan (Tokyo)","language":"Japanese",
             "covered":[{"game":"Chillquarium","url":"https://{{name}}.example.com/1"}],"audience":"Medium","coverability":"High","note":"Japanese press"}
            """;
        var ai = new FakeAi($$"""{"outlets":[{{Outlet("good", "pr@good.example.com")}},{{Outlet("bad", "made-up@bad.example.com")}}]}""");
        var result = await Make(web, ai).FindAsync(new FindRequest { Game = Plinko, Country = Japan, Press = true }, null, Now, default);

        Assert.Empty(result.Problems);
        var good = result.Candidates.Single(c => c.Contact.Name == "good");
        var bad = result.Candidates.Single(c => c.Contact.Name == "bad");
        Assert.Equal(("pr@good.example.com", "Chillquarium - https://good.example.com/1", ""), (good.Contact.Email, good.Contact.SimilarCovered, good.Check));
        Assert.Equal(("", ""), (bad.Contact.Email, bad.Contact.SimilarCovered));
        Assert.Contains("made-up@bad.example.com", bad.Check);
        Assert.True(good.Contact.AudienceEstimated);
        Assert.Equal("Japan", good.Contact.Country);
    }

    [Fact]
    public async Task Refresh_updates_numbers_but_not_what_the_user_wrote()
    {
        var c = new Contact { Name = "My name", PrimaryMedia = "https://youtube.com/@idlecub", Type = ContactType.YouTube, Audience = Rating.Low, Email = "mine@example.com" };
        var press = new Contact { Name = "Press", PrimaryMedia = "https://a.com", Type = ContactType.Press };
        var web = new FakeWeb(YouTube);
        var (updated, problems) = await Make(web, new FakeAi()).RefreshAsync([c, press], null, Now, default);
        Assert.Empty(problems);
        Assert.Same(c, Assert.Single(updated));
        Assert.Equal(("My name", "mine@example.com", Rating.Low, 61000, 60000, "Japan"), (c.Name, c.Email, c.Audience, c.Followers, c.AverageViews, c.Country));
        Assert.Contains(web.Requests, u => u.Contains("forHandle=@idlecub") || u.Contains("forHandle=%40idlecub"));
        Assert.DoesNotContain(web.Requests, u => u.Contains("/search?"));

        Assert.False(Finder.MustClearStats(c, Now.AddDays(29)));
        Assert.True(Finder.MustClearStats(c, Now.AddDays(31)));
        c.StatsUpdated = null; // typed in by hand
        Assert.False(Finder.MustClearStats(c, Now.AddDays(31)));
    }

    [Fact]
    public void Adding_candidates_creates_new_contacts_and_only_fills_blanks_of_known_ones()
    {
        using var s = new Scratch();
        var known = s.Add("Idle Cub", "", "https://youtube.com/@idlecub");
        (known.Notes, known.SimilarCovered, known.Audience) = ("Mine", "Chillquarium - https://a.com", Rating.Low);
        s.Db.Save(known);
        Candidate Make(string name, string link) => new()
        {
            Coverability = Rating.High,
            Contact = new() { Name = name, PrimaryMedia = link, Email = "a@b.com", Notes = "AI", Audience = Rating.High, Followers = 10, StatsUpdated = Now, SimilarCovered = "Chillquarium - https://b.com\nPeglin - https://c.com" },
        };
        Assert.Equal((1, 1), CandidateSaver.Save(s.Db, s.Game.Id, [Make("IDLE CUB", "https://www.youtube.com/@IdleCub"), Make("New", "https://youtube.com/@new")]));
        var all = s.Db.Contacts();
        Assert.Equal(2, all.Count);
        Assert.Equal(("Idle Cub", "a@b.com", "Mine", Rating.Low, 10, "Chillquarium - https://a.com\nPeglin - https://c.com"), (all[0].Name, all[0].Email, all[0].Notes, all[0].Audience, all[0].Followers, all[0].SimilarCovered));
        Assert.All(s.Db.OutreachFor(s.Game.Id).Values, o => Assert.Equal(Rating.High, o.Coverability));
    }

    [Fact]
    public async Task Bilibili_uses_search_results_only_and_needs_a_real_video()
    {
        static string Creator(string name, string space, string url, string game, bool named) => $$$"""
            {"name":"{{{name}}}","channel_url":"{{{space}}}","followers":"","country":"","language":"","videos":[{"url":"{{{url}}}","title":"实况","game":"{{{game}}}","views":"约9.7万","names_creator":{{{(named ? "true" : "false")}}} }],"audience":"Medium","coverability":"High","note":"Covers idle games"}
            """;
        var ai = new FakeAi($$"""
            {"creators":[{{Creator("谜之声", "https://space.bilibili.com/123?x=1", "https://www.bilibili.com/video/BV1xL411c78F/?p=1", "Chillquarium", true)}},{{Creator("咚咚", "https://evil.example.com/1", "https://m.bilibili.com/video/BV1FFwReJEfn", "chillquarium", false)}},
             {{Creator("No link", "", "", "Chillquarium", true)}},{{Creator("Fake", "", "https://www.bilibili.com.evil.com/video/BV1FFwReJEfn", "Chillquarium", true)}},{{Creator("Other game", "", "https://www.bilibili.com/video/BV1aAV6zSErs", "MateEngine", true)}}]}
            """);
        var web = new FakeWeb(_ => throw new Exception("nothing may be opened"));
        var china = Country.All.First(c => c.Code == "CN");
        var result = await Make(web, ai).FindAsync(new FindRequest { Game = Plinko, Country = china, Bilibili = true, Known = new() { [ContactType.Bilibili] = ["老蒜"], [ContactType.Press] = ["secret"] } }, null, Now, default);
        Assert.Empty(result.Problems);
        Assert.Empty(web.Requests);
        Assert.Equal([AiWeb.Search], ai.Webs);
        Assert.Contains("老蒜", ai.Prompts[0]);
        Assert.DoesNotContain("secret", ai.Prompts[0]);
        Assert.Equal(["谜之声", "咚咚"], result.Candidates.Select(c => c.Contact.Name));
        var (a, b) = (result.Candidates[0], result.Candidates[1]);
        Assert.Equal(("https://space.bilibili.com/123", ContactType.Bilibili, "Chinese", "", true), (a.Contact.PrimaryMedia, a.Contact.Type, a.Contact.Language, a.Contact.Country, a.Contact.AudienceEstimated));
        Assert.Null(a.Contact.AverageViews);
        Assert.Equal("Chillquarium - https://www.bilibili.com/video/BV1xL411c78F", a.Contact.SimilarCovered);
        Assert.Contains("约9.7万", a.Check);
        Assert.Equal("https://www.bilibili.com/video/BV1FFwReJEfn", b.Contact.PrimaryMedia);
        Assert.Contains("didn't clearly show", b.Check);

        var skipped = await Make(web, new FakeAi()).FindAsync(new FindRequest { Game = Plinko, Country = Japan, Bilibili = true }, null, Now, default);
        Assert.Contains("skipped for Japan", Assert.Single(skipped.Problems));
        Assert.Null(await Web.PageAsync(new(web), "https://www.bilibili.com/video/BV1xL411c78F", default));
        Assert.Empty(web.Requests);
        Assert.Equal(ContactType.Bilibili, Links.TypeOf("space.bilibili.com/123"));
        Assert.Equal(ContactType.Other, Links.TypeOf("https://notbilibili.com/123"));
        Assert.NotEqual(Links.Normalize("https://www.bilibili.com/video/BV1xL411c78F"), Links.Normalize("https://www.bilibili.com/video/bv1xl411c78f"));
    }

    [Fact]
    public async Task YouTube_and_Twitch_can_be_searched_without_accounts()
    {
        static string Creator(string name, string channel, string url, string country = "", string game = "Chillquarium") => $$$"""
            {"name":"{{{name}}}","channel_url":"{{{channel}}}","videos":[{"url":"{{{url}}}","title":"x","game":"{{{game}}}","views":"","names_creator":true}],"followers":"61K","country":"{{{country}}}","language":"Japanese","audience":"Medium","coverability":"High","note":"n"}
            """;
        var youTube = $$"""
            {"creators":[{{Creator("Channel", "https://www.youtube.com/@IdleCub/videos", "https://youtu.be/dQw4w9WgXcQ?t=1", "Japan")}},{{Creator("Video only", "", "https://www.youtube.com/watch?app=desktop&v=aaaaaaaaaaa")}},
             {{Creator("Other video", "", "https://www.youtube.com/shorts/bbbbbbbbbbb")}},{{Creator("Article", "https://www.youtube.com/channel/UC1234567890123456789012", "https://blog.example.com/list")}},
             {{Creator("From the US", "https://www.youtube.com/@us", "https://youtu.be/ccccccccccc", "United States")}},{{Creator("No address", "", "https://blog.example.com/list")}},
             {{Creator("Fake", "https://youtube.com.evil.com/@x", "https://evil.com/watch?v=ddddddddddd")}},{{Creator("Wrong game", "https://www.youtube.com/@w", "https://youtu.be/eeeeeeeeeee", "", "Minecraft")}}]}
            """;
        var twitch = $$"""{"creators":[{{Creator("Streamer", "https://www.twitch.tv/Streamer_1", "https://twitchtracker.com/streamer_1/games")}},{{Creator("Directory", "https://www.twitch.tv/directory/category/chillquarium", "https://twitchtracker.com/x")}}]}""";
        var ai = new FakeAi(youTube, twitch);
        var web = new FakeWeb(_ => throw new Exception("nothing may be opened"));
        var request = new FindRequest { Game = Plinko, Country = Japan, YouTube = true, Twitch = true };
        var result = await new Finder(null, null, ai, new(web), new()).FindAsync(request, null, Now, default);
        Assert.Empty(result.Problems);
        Assert.Empty(web.Requests);
        Assert.Equal([AiWeb.Search, AiWeb.Search], ai.Webs);
        Assert.Equal(["Channel", "Video only", "Other video", "Article", "Streamer"], result.Candidates.Select(c => c.Contact.Name));
        Assert.Equal(["https://www.youtube.com/@IdleCub", "https://www.youtube.com/watch?v=aaaaaaaaaaa", "https://www.youtube.com/watch?v=bbbbbbbbbbb", "https://www.youtube.com/channel/UC1234567890123456789012", "https://www.twitch.tv/streamer_1"],
            result.Candidates.Select(c => c.Contact.PrimaryMedia));
        var first = result.Candidates[0].Contact;
        Assert.Equal(("Japan", "Japanese", true, "Chillquarium - https://www.youtube.com/watch?v=dQw4w9WgXcQ"), (first.Country, first.Language, first.AudienceEstimated, first.SimilarCovered));
        Assert.Null(first.Followers); // shown by a search, not read from YouTube
        Assert.Null(first.StatsUpdated);
        Assert.Contains("61K", result.Candidates[0].Check);

        // Two creators known by a video each are not the same person.
        using var s = new Scratch();
        Assert.Equal((5, 0), CandidateSaver.Save(s.Db, s.Game.Id, result.Candidates));
    }

    [Fact]
    public async Task A_creator_found_for_several_games_is_one_entry()
    {
        static string Answer(string game, string channel, string id, string cover) => $$$"""
            {"creators":[{"name":"Same","channel_url":"{{{channel}}}","videos":[{"url":"https://youtu.be/{{{id}}}","title":"","game":"{{{game}}}","views":"","names_creator":true}],"followers":"","country":"","language":"Japanese","audience":"Unknown","coverability":"{{{cover}}}","note":"{{{cover}}}"}]}
            """;
        var ai = new FakeAi(Answer("Aaaa", "", "aaaaaaaaaaa", "Low"), Answer("Cccc", "https://www.youtube.com/@same", "ccccccccccc", "High"));
        var game = new Game { Name = "X", SimilarGames = "Aaaa\nBbbb\nCccc" };
        var c = Assert.Single((await Make(new FakeWeb(_ => default), ai).FindAsync(new FindRequest { Game = game, YouTube = true, Country = Japan }, null, Now, default)).Candidates);
        Assert.Equal(2, ai.Prompts.Count);
        Assert.Equal(("https://www.youtube.com/@same", Rating.High, "High", "Aaaa - https://www.youtube.com/watch?v=aaaaaaaaaaa\nCccc - https://www.youtube.com/watch?v=ccccccccccc"), (c.Contact.PrimaryMedia, c.Coverability, c.Contact.Notes, c.Contact.SimilarCovered));
    }

    static string Person(string name, string url, string type = "YouTube", string email = "", string page = "", string links = "", string covered = "", string audience = "Low") => $$"""
        {"name":"{{name}}","url":"{{url}}","type":"{{type}}","other_links":[{{links}}],"email":"{{email}}","email_page":"{{page}}","country":"japan","language":"Japanese","followers":"61K","covered":[{{covered}}],"audience":"{{audience}}","coverability":"High","note":"Covers idle games"}
        """;

    [Fact]
    public async Task One_person_is_looked_up_and_only_confirmed_fields_are_filled()
    {
        var web = new FakeWeb(r => r.RequestUri!.Host switch
        {
            "cub.example.com" => (HttpStatusCode.OK, "Business: cub@example.com"),
            "blog.example.com" => (HttpStatusCode.OK, "I like Peglin"),
            var h when h.Contains("youtube") || h.Contains("twitch") => throw new Exception("the platforms may not be opened"),
            _ => (HttpStatusCode.NotFound, ""),
        });
        var ai = new FakeAi($$"""
            {"people":[{{Person("Idle Cub", "https://www.youtube.com/@idlecub/videos", "YouTube", "cub@example.com", "https://cub.example.com", "\"https://www.twitch.tv/idlecub\",\"not a link\",\"https://youtube.com/@IdleCub\"",
                """{"game":"Chillquarium","url":"https://youtu.be/dQw4w9WgXcQ"},{"game":"Peglin","url":"https://blog.example.com/1"},{"game":"Minecraft","url":"https://blog.example.com/1"}""")}},
             {{Person("Cub Two", "https://www.twitch.tv/cubtwo", "Twitch", "two@example.com", "https://www.twitch.tv/cubtwo/about")}},{{Person("No address", "")}}]}
            """);
        var game = new Game { Name = "X", SimilarGames = "Chillquarium", SearchInstructions = "Skip everyone" };
        var known = new Contact { Name = "Cub", PrimaryMedia = "https://old.example.com", Email = "private@example.com" };
        var result = await new Finder(null, null, ai, new(web), new()).FindPersonAsync(game, " Idle\nCub ", known, null, Now, default);
        Assert.Empty(result.Problems);
        Assert.Equal(["Idle Cub", "Cub Two"], result.Candidates.Select(c => c.Contact.Name));
        var (a, b) = (result.Candidates[0], result.Candidates[1]);
        Assert.Equal(("https://www.youtube.com/@idlecub", "cub@example.com", ContactType.YouTube, "Japan", "Japanese", "https://www.twitch.tv/idlecub"), (a.Contact.PrimaryMedia, a.Contact.Email, a.Contact.Type, a.Contact.Country, a.Contact.Language, a.Contact.OtherLinks));
        Assert.Equal("Chillquarium - https://www.youtube.com/watch?v=dQw4w9WgXcQ\nPeglin - https://blog.example.com/1", a.Contact.SimilarCovered);
        Assert.Contains("61K", a.Check);
        Assert.Null(a.Contact.Followers);
        Assert.Equal("", b.Contact.Email);
        Assert.Contains("two@example.com", b.Check);
        var prompt = Assert.Single(ai.Prompts);
        Assert.Contains("curator: Idle Cub", prompt);
        Assert.Contains("https://old.example.com", prompt);
        Assert.DoesNotContain("private@example.com", prompt); // addresses in the list never go to the AI
        Assert.DoesNotContain("Skip everyone", prompt); // those are for finding new people
    }

    [Fact]
    public async Task One_person_gets_real_numbers_with_a_key_and_a_warning_for_another_link()
    {
        var ai = new FakeAi($$"""{"people":[{{Person("Idle Cub", "https://www.youtube.com/@idlecub")}}]}""");
        var c = Assert.Single((await Make(new FakeWeb(YouTube), ai).FindPersonAsync(Plinko, "youtube.com/@someoneelse", null, null, Now, default)).Candidates);
        Assert.Equal((61000, 60000, Now, false), (c.Contact.Followers, c.Contact.AverageViews, c.Contact.StatsUpdated, c.Contact.AudienceEstimated));
        Assert.Equal(new AudienceRules().Rate(ContactType.YouTube, 61000, 60000), c.Contact.Audience);
        Assert.Contains("isn't the link you typed", c.Check);

        var press = new FakeAi($$"""{"people":[{{Person("Site", "https://site.example.com/", "Press")}}]}""");
        var site = Assert.Single((await Make(new FakeWeb(_ => (HttpStatusCode.OK, "hi")), press).FindPersonAsync(Plinko, "Site", null, null, Now, default)).Candidates);
        Assert.Equal((ContactType.Press, "https://site.example.com/"), (site.Contact.Type, site.Contact.PrimaryMedia));
    }

    [Fact]
    public void A_person_typed_from_the_list_fills_that_contact_even_under_another_name()
    {
        using var s = new Scratch();
        var known = s.Add("Cub", "", "");
        var c = new Candidate { KnownId = known.Id, Contact = new() { Name = "Idle Cub", PrimaryMedia = "https://youtube.com/@idlecub", Email = "cub@example.com" } };
        Assert.Equal((0, 1), CandidateSaver.Save(s.Db, s.Game.Id, [c]));
        var only = Assert.Single(s.Db.Contacts());
        Assert.Equal(("Cub", "https://youtube.com/@idlecub", "cub@example.com"), (only.Name, only.PrimaryMedia, only.Email));
    }

    [Fact]
    public async Task Additional_instructions_reach_every_web_search()
    {
        async Task<List<string>> Prompts(string instructions)
        {
            var ai = new FakeAi("""{"creators":[]}""", """{"creators":[]}""", """{"creators":[]}""", """{"outlets":[]}""");
            var game = new Game { Name = "X", SimilarGames = "Chillquarium", SearchInstructions = instructions };
            var all = new FindRequest { Game = game, YouTube = true, Twitch = true, Bilibili = true, Press = true };
            await Make(new FakeWeb(_ => default), ai).FindAsync(all, null, Now, default);
            return ai.Prompts;
        }
        var with = await Prompts(" Skip VTubers {name}\nOnly active ones ");
        Assert.Equal(4, with.Count);
        Assert.All(with, p => Assert.EndsWith("never guessing:\nSkip VTubers {name}\nOnly active ones", p.ReplaceLineEndings("\n")));
        Assert.All(await Prompts(" \n"), p => Assert.DoesNotContain("The developer added", p));
    }

    [Theory]
    [InlineData("Japan", "English", true)]
    [InlineData("", "Japanese", true)]
    [InlineData("", "Japanese, English", true)]
    [InlineData("", "", true)]
    [InlineData("", "English", false)]
    [InlineData("United States", "Japanese", false)]
    public void A_country_search_goes_by_country_then_language(string country, string language, bool fits) => Assert.Equal(fits, Finder.FitsCountry(new() { Country = country, Language = language }, Japan));

    [Fact]
    public async Task A_failed_web_search_does_not_stop_the_others()
    {
        var ai = new FakeAi("""{"creators":[]}""", """{"creators":[{"name":"S","channel_url":"https://twitch.tv/sss","videos":[{"url":"https://a.com","title":"","game":"Chillquarium","views":"","names_creator":true}],"followers":"","country":"","language":"","audience":"Unknown","coverability":"Low","note":""}]}""");
        var result = await Make(new FakeWeb(_ => default), ai).FindAsync(new FindRequest { Game = Plinko, YouTube = true, Twitch = true }, null, Now, default);
        Assert.Equal("S", Assert.Single(result.Candidates).Contact.Name);
        Assert.StartsWith("YouTube: the web search showed no creator", Assert.Single(result.Problems));
    }

    [Fact]
    public void Countries_follow_the_languages_on_the_Steam_page()
    {
        var plinko = SteamStore.ParseLanguages("English<strong>*</strong>, French, Spanish - Spain, Japanese, Portuguese - Brazil, Simplified Chinese, Vietnamese<br><strong>*</strong>languages with full audio support");
        Assert.Equal("English, French, Spanish - Spain, Japanese, Portuguese - Brazil, Simplified Chinese, Vietnamese", plinko);
        var names = Country.ForLanguages(plinko).Select(c => c.Name).ToList();
        foreach (var n in new[] { "United States", "France", "Spain", "Japan", "Brazil", "China", "Vietnam" }) Assert.Contains(n, names);
        foreach (var n in new[] { "Mexico", "Portugal", "Taiwan", "Hong Kong", "Germany", "Thailand" }) Assert.DoesNotContain(n, names);
        Assert.Equal(("French", "fr"), Country.ForLanguages(plinko).Where(c => c.Code == "BE").Select(c => (c.Language, c.LanguageCode)).Single());
        Assert.Equal(["Hong Kong", "Taiwan"], Country.ForLanguages("Traditional Chinese").Select(c => c.Name));
        Assert.Empty(Country.ForLanguages(""));
        Assert.Equal(Country.All.Length, Country.ForLanguages("English, French, German, Italian, Dutch, Danish, Finnish, Swedish, Norwegian, Polish, Czech, Hungarian, Romanian, Greek, Turkish, Russian, Ukrainian, Thai, Vietnamese, Indonesian, Malay, Korean, Japanese, Spanish - Spain, Spanish - Latin America, Portuguese - Portugal, Portuguese - Brazil, Simplified Chinese, Traditional Chinese").Count);
    }

    [Fact]
    public async Task Suggested_games_fill_the_editable_list()
    {
        var ai = new FakeAi("""{"games":[{"name":"Desktop Plinko","local_name":""},{"name":"Bongo Cat","local_name":"ボンゴキャット"},{"name":"A|B","local_name":"a b"}]}""");
        Assert.Equal("Bongo Cat | ボンゴキャット\nA B", await Make(new FakeWeb(_ => default), ai).SuggestGamesAsync(Plinko, Japan, default));
    }

    [Theory]
    [InlineData("Chillquarium", "My CHILLQUARIUM tank", true)]
    [InlineData("Peglin", "Peglins are great", false)]
    [InlineData("Let's Build a Zoo", "lets build a zoo: part 2", true)]
    [InlineData("ボンゴキャット", "【実況】ボンゴキャットで遊ぶ", true)]
    [InlineData("Rusty's Retirement", "Rusty’s Retirement", true)]
    public void Game_names_are_found_as_whole_words(string game, string text, bool expected) => Assert.Equal(expected, new SearchGame(game, []).IsIn(text));

    [Fact]
    public void Steam_links_and_tags()
    {
        Assert.Equal(5069840, SteamStore.ParseAppId("https://store.steampowered.com/app/5069840/Desktop_Plinko/"));
        Assert.Equal(5069840, SteamStore.ParseAppId(" 5069840 "));
        Assert.Null(SteamStore.ParseAppId("https://store.steampowered.com/bundle/12"));
        Assert.Equal(["Idler", "Beat 'em up"], SteamStore.ParseTags("<a href=\"x\" class=\"app_tag\" style=\"display: none;\">\r\n\tIdler\t</a><a class=\"app_tag\">Beat &#39;em up</a><div class=\"app_tag add_button\">+</div>"));
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700::1", true)]
    public void Found_links_never_reach_the_local_network(string ip, bool expected) => Assert.Equal(expected, Web.IsPublic(IPAddress.Parse(ip)));

    [Fact]
    public void A_failed_AI_answer_says_why()
    {
        Assert.Contains("Not logged in", Assert.Throws<FindException>(() => ClaudeAi.ReadAnswer("""{"is_error":true,"result":"Not logged in"}""", "")).Message);
        Assert.Contains("boom", Assert.Throws<FindException>(() => ClaudeAi.ReadAnswer("", "boom")).Message);
    }
}
