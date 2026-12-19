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

    static void Save(string name, object value) => File.WriteAllText(Path.Combine(Output!, name),
        JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
}
