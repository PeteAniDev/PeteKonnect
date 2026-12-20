using System.Text.Json;
using PeteKonnect.Core;
using PeteKonnect.Core.Find;

namespace PeteKonnect.Tests;

/// <summary>Uses the real Steam, web and Claude Code. Runs only when PETEKONNECT_LIVE is set to a folder for the results.</summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute() { if (LiveTests.Output is null) Skip = "Set PETEKONNECT_LIVE to a folder to run it."; }
}

public class LiveTests
{
    public static readonly string? Output = Environment.GetEnvironmentVariable("PETEKONNECT_LIVE");

    [LiveFact]
    public async Task Steam_similar_games_and_press()
    {
        var game = await new SteamStore(Web.ApiClient()).LoadAsync(5069840, default);
        Assert.Equal("Desktop Plinko", game.Name);
        Assert.NotEmpty(game.Genres);
        var japan = Country.All.First(c => c.Code == "JP");
        var finder = new Finder(null, null, new ClaudeAi("sonnet"), Web.PublicClient(), new());
        game.SimilarGames = await finder.SuggestGamesAsync(game, japan, default);
        Assert.NotEmpty(game.SimilarGames);
        Save("game.json", game);
        var result = await finder.FindAsync(new FindRequest { Game = game, Country = japan, Genres = ["Idler"], Press = true }, null, DateTime.Now, default);
        Save("press.json", new { result.Problems, Found = result.Candidates.Select(c => new { c.Contact.Name, c.Contact.PrimaryMedia, c.Contact.Email, c.Contact.OtherLinks, c.Contact.Country, c.Contact.Language, Audience = Labels.Of(c.Contact.Audience), Coverability = Labels.Of(c.Coverability), c.Contact.Notes, c.Contact.SimilarCovered, c.Check }) });
        Assert.NotEmpty(result.Candidates);
    }

    [LiveFact]
    public async Task Stop_ends_the_AI_at_once()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var finder = new Finder(null, null, new ClaudeAi("sonnet"), Web.PublicClient(), new());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => finder.FindAsync(new FindRequest { Game = new() { Name = "Desktop Plinko", SimilarGames = "Peglin" }, Press = true }, null, DateTime.Now, cts.Token));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    [LiveFact]
    public async Task Creators_are_found_by_web_search()
    {
        var game = new Game { Name = "Desktop Plinko", Genres = "Idler, Incremental", Description = "An idle incremental plinko game that sits in the corner of your screen.", SimilarGames = "Ball x Pit\nPeglin\nRusty's Retirement\nDesktop Mate" };
        var finder = new Finder(null, null, new ClaudeAi("sonnet"), Web.PublicClient(), new());
        // Two countries at once: a small one, and one with its own language and names.
        await Task.WhenAll(new[] { "JP", "US" }.Select(async code =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = await finder.FindAsync(new FindRequest { Game = game, Country = Country.All.First(c => c.Code == code), YouTube = true, Twitch = true }, null, DateTime.Now, default);
            Save($"creators-{code}.json", new { Seconds = (int)watch.Elapsed.TotalSeconds, result.Problems, Found = result.Candidates.Select(c => new { c.Contact.Name, Type = c.Contact.Type.ToString(), c.Contact.PrimaryMedia, c.Contact.Country, c.Contact.Language, Audience = Labels.Of(c.Contact.Audience), Coverability = Labels.Of(c.Coverability), c.Contact.Notes, c.Contact.SimilarCovered, c.Check }) });
            Assert.NotEmpty(result.Candidates);
        }));
    }

    [LiveFact]
    public async Task One_person_is_looked_up()
    {
        var game = new Game { Name = "Desktop Plinko", Genres = "Idler, Incremental", Description = "An idle incremental plinko game that sits in the corner of your screen.", SimilarGames = "Ball x Pit\nPeglin\nRusty's Retirement\nDesktop Mate" };
        var finder = new Finder(null, null, new ClaudeAi("sonnet"), Web.PublicClient(), new());
        var people = new[] { "Retromation", "https://www.twitch.tv/splattercatgaming", "https://www.automaton-media.com", "Zxqv Nobody Plays 88123" };
        var found = await Task.WhenAll(people.Select(async who =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var r = await finder.FindPersonAsync(game, who, null, null, DateTime.Now, default);
            return new { Who = who, Seconds = (int)watch.Elapsed.TotalSeconds, r.Problems, Found = r.Candidates.Select(c => new { c.Contact, c.Coverability, c.Check }).ToList() };
        }));
        Save("people.json", found);
        Assert.All(found.Take(3), f => Assert.NotEmpty(f.Found));
        Assert.Empty(found[3].Found);
    }

    static void Save(string name, object value) => File.WriteAllText(Path.Combine(Output!, name),
        JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
}
