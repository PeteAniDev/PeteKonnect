using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using PeteKonnect.Core;
using PeteKonnect.Core.Find;
using PeteKonnect.Services;

namespace PeteKonnect.Views;

public sealed class CandidateRow(Candidate c, bool isKnown) : ObservableObject
{
    public Candidate C => c;
    public bool IsKnown => isKnown;
    bool _ticked = !isKnown;
    public bool IsTicked { get => _ticked; set => Set(ref _ticked, value); }
    public string Country => c.Contact.Country.Length > 0 ? c.Contact.Country : "Unknown";
    public string Audience => Labels.Of(c.Contact.Audience);
    public string Coverability => Labels.Of(c.Coverability);
    public int AudienceOrder => (int?)c.Contact.Audience ?? -1;
    public int CoverabilityOrder => (int?)c.Coverability ?? -1;
    public List<CoveredGame> Covered => c.Contact.SimilarCovered.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l =>
    {
        int at = l.LastIndexOf(" - http", StringComparison.OrdinalIgnoreCase);
        return at > 0 ? new CoveredGame(l[..at], l[(at + 3)..]) : new CoveredGame(l, "");
    }).ToList();
}

/// <summary>Searches for new creators and press, and adds the ticked ones to the List.</summary>
public partial class FindView : UserControl
{
    const string AnyCountry = "Any country";

    readonly AppState _app;
    List<CandidateRow> _results = new();
    CancellationTokenSource? _running;
    long? _gameId;

    public FindView(AppState app)
    {
        _app = app;
        InitializeComponent();
        _app.Reloaded += LoadGame;
        _app.LanguagesChanged += LoadCountries;
        LoadGame();
    }

    List<Country> _countries = new();
    Country? SelectedCountry => _countries.FirstOrDefault(c => c.Name == CountryBox.SelectedItem as string);
    List<string> SelectedGenres => GenrePanel.Children.Cast<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();

    /// <summary>Offers only countries whose language is listed on the game's Steam page.</summary>
    void LoadCountries()
    {
        var selected = CountryBox.SelectedItem as string;
        _countries = Country.ForLanguages(_app.Game?.Languages ?? "");
        CountryBox.ItemsSource = _countries.Select(c => c.Name).Prepend(AnyCountry).ToList();
        CountryBox.SelectedItem = _countries.Any(c => c.Name == selected) ? selected : AnyCountry;
        ShowCountryHint();
    }

    void LoadGame()
    {
        var game = _app.Game;
        IsEnabled = game is not null;
        if (game?.Id != _gameId)
        {
            // Results and searches belong to the game they were made for.
            _running?.Cancel();
            _gameId = game?.Id;
            ShowResults([], null);
        }
        LoadCountries();
        if (!SimilarBox.IsKeyboardFocused) SimilarBox.Text = game?.SimilarGames ?? "";
        if (!InstructionsBox.IsKeyboardFocused) InstructionsBox.Text = game?.SearchInstructions ?? "";
        var ticked = SelectedGenres;
        GenrePanel.Children.Clear();
        foreach (var genre in (game?.Genres ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct())
        {
            var check = new CheckBox { Content = genre, Tag = genre, IsChecked = ticked.Contains(genre), Margin = new Thickness(0, 3, 14, 3) };
            check.Click += (_, _) =>
            {
                if (SelectedGenres.Count > Finder.MaxGenres) { check.IsChecked = false; _app.Status = $"Up to {Finder.MaxGenres} genres at a time."; }
            };
            GenrePanel.Children.Add(check);
        }
    }

    FindRequest MakeRequest()
    {
        var audience = new HashSet<Rating>();
        if (HighCheck.IsChecked == true) audience.Add(Rating.High);
        if (MediumCheck.IsChecked == true) audience.Add(Rating.Medium);
        if (LowCheck.IsChecked == true) audience.Add(Rating.Low);
        if (audience.Count == 3) audience.Clear();
        return new FindRequest
        {
            Game = _app.Game!, Country = SelectedCountry, Genres = SelectedGenres, Audience = audience, YouTube = YouTubeCheck.IsChecked == true, Twitch = TwitchCheck.IsChecked == true,
            Bilibili = BilibiliCheck.IsChecked == true && BilibiliCheck.IsEnabled, Press = PressCheck.IsChecked == true, Known = _app.Rows.Where(r => r.Name.Length > 0).GroupBy(r => r.Contact.Type).ToDictionary(g => g.Key, g => g.Select(r => r.Name).ToList()),
        };
    }

    void Country_Changed(object sender, SelectionChangedEventArgs e) => ShowCountryHint();

    void ShowCountryHint()
    {
        var country = SelectedCountry;
        BilibiliCheck.IsEnabled = country is null || country.LanguageCode == "zh"; // a Chinese site
        CountryHint.Text = country is not null ? $"Looks for creators from {country.Name} or who speak {country.Language}. Unknown means the search didn't show a country."
            : _countries.Count > 0 ? "Lists the countries whose language is on your Steam page."
            : _app.Game?.SteamAppId is null ? "To list countries, add the game's Steam link under Edit this game." : "Countries appear once the languages on your Steam page could be read.";
    }

    void Similar_TextChanged(object sender, TextChangedEventArgs e) { if (SimilarBox.IsKeyboardFocused) StoreSimilar(); }
    void Similar_LostFocus(object sender, RoutedEventArgs e) => StoreSimilar();

    void StoreSimilar()
    {
        var text = SimilarBox.Text.ReplaceLineEndings("\n").Trim();
        if (_app.Game is not Game game || game.SimilarGames == text) return;
        game.SimilarGames = text;
        _app.Db.Save(game);
    }

    void Instructions_TextChanged(object sender, TextChangedEventArgs e) { if (InstructionsBox.IsKeyboardFocused) StoreInstructions(); }
    void Instructions_LostFocus(object sender, RoutedEventArgs e) => StoreInstructions();

    void StoreInstructions()
    {
        var text = InstructionsBox.Text.ReplaceLineEndings("\n").Trim();
        if (_app.Game is not Game game || game.SearchInstructions == text) return;
        game.SearchInstructions = text;
        _app.Db.Save(game);
    }

    void SetRunning(CancellationTokenSource? running, string text)
    {
        _running = running;
        FindButton.Content = running is null ? "Find" : "Stop";
        Criteria.IsEnabled = running is null;
        Progress.Visibility = running is null ? Visibility.Collapsed : Visibility.Visible;
        WaitingText.Text = text;
        Waiting.Visibility = running is not null || _results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Table.Visibility = ResultBar.Visibility = running is null && _results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    async void Suggest_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Game is not Game game || _running is not null) return;
        if (SimilarBox.Text.Trim().Length > 0 && MessageBox.Show(Window.GetWindow(this)!, "Replace the list of similar games with new suggestions?", "Similar games", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        using var cts = new CancellationTokenSource();
        SetRunning(cts, "AI: looking for similar games");
        string message = "";
        try
        {
            var finder = _app.Finder;
            var country = SelectedCountry;
            var games = await Task.Run(() => finder.SuggestGamesAsync(game, country, cts.Token));
            game.SimilarGames = games;
            _app.Db.Save(game);
            if (_app.Game == game) SimilarBox.Text = games;
            _app.Status = "Check the similar games and remove any that don't fit.";
        }
        catch (FindException ex) { message = ex.Message; }
        catch (OperationCanceledException) { }
        finally { SetRunning(null, message); }
    }

    async void Find_Click(object sender, RoutedEventArgs e)
    {
        if (_running is not null) { _running.Cancel(); return; }
        await FindAsync();
    }

    async Task FindAsync()
    {
        StoreSimilar();
        StoreInstructions();
        var request = MakeRequest();
        if (!request.YouTube && !request.Twitch && !request.Bilibili && !request.Press) { ShowResults([], "Tick YouTube, Twitch, Bilibili or Press first."); return; }
        if (HighCheck.IsChecked != true && MediumCheck.IsChecked != true && LowCheck.IsChecked != true) { ShowResults([], "Tick at least one audience size."); return; }
        await SearchAsync((finder, progress, ct) => finder.FindAsync(request, progress, DateTime.Now, ct), "Nobody found. Try other similar games, another country or more audience sizes.");
    }

    // ------------------------------------------------------------------ one person

    void Person_TextChanged(object sender, TextChangedEventArgs e) => PersonButton.IsEnabled = PersonBox.Text.Trim().Length > 1;
    async void Person_Click(object sender, RoutedEventArgs e) => await FindPersonAsync();
    async void Person_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; await FindPersonAsync(); } }

    async Task FindPersonAsync()
    {
        var who = PersonBox.Text.Trim();
        if (_running is not null || who.Length < 2 || _app.Game is not Game game) return;
        StoreSimilar();
        var known = ContactCsv.Find(_app.Rows.Select(r => r.Contact).ToList(), who, who, "");
        await SearchAsync((finder, progress, ct) => finder.FindPersonAsync(game, who, known, progress, DateTime.Now, ct),
            $"The AI didn't find \"{who}\". Check the spelling, or paste a link to their channel or site.", found => PreparePerson(found, known));
    }

    /// <summary>Ties the best match to the contact the user typed, so adding it fills that contact instead of making a second one.</summary>
    static void PreparePerson(List<Candidate> found, Contact? known)
    {
        if (known is not null && found.Count > 0 && found.All(c => CandidateSaver.Known([known], c) is null)) found[0].KnownId = known.Id;
    }

    /// <summary>Runs a search and shows what it found.</summary>
    /// <param name="onePerson">Set when the results are people it could be, instead of people to add.</param>
    async Task SearchAsync(Func<Finder, IProgress<string>, CancellationToken, Task<FindResult>> search, string nobody, Action<List<Candidate>>? onePerson = null)
    {
        using var cts = new CancellationTokenSource();
        var gameId = _app.Game?.Id;
        ShowResults([], null);
        SetRunning(cts, "Starting");
        try
        {
            var finder = _app.Finder;
            IProgress<string> progress = new Progress<string>(s => { if (_running == cts) WaitingText.Text = s; });
            var result = await Task.Run(() => search(finder, progress, cts.Token));
            SetRunning(null, "");
            if (_app.Game?.Id != gameId) return;
            var known = _app.Rows.Select(r => r.Contact).ToList();
            onePerson?.Invoke(result.Candidates);
            var rows = result.Candidates.Select(c => new CandidateRow(c, CandidateSaver.Known(known, c) is not null)).ToList();
            if (onePerson is not null) for (int i = 0; i < rows.Count; i++) rows[i].IsTicked = i == 0;
            ShowResults(rows, nobody);
            var problems = result.Problems.ToList();
            if (onePerson is not null && rows.Count > 1) problems.Insert(0, "Several people fit. The best match is ticked: check that it's the right one.");
            ProblemText.Text = string.Join("\n", problems);
            ProblemBox.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (FindException ex) { SetRunning(null, ex.Message); }
        catch (OperationCanceledException) { SetRunning(null, "Stopped."); }
        finally { if (_running == cts) SetRunning(null, ""); }
    }

    void ShowResults(List<CandidateRow> rows, string? emptyText)
    {
        _results = rows;
        foreach (var r in rows) r.PropertyChanged += (_, _) => UpdateAdd();
        Table.ItemsSource = rows;
        ProblemBox.Visibility = Visibility.Collapsed;
        SetRunning(_running, emptyText ?? "Choose where to look and press Find. Nothing is added to your list until you tick it and press Add.");
        UpdateAdd();
    }

    void UpdateAdd()
    {
        int ticked = _results.Count(r => r.IsTicked), known = _results.Count(r => r.IsKnown);
        AddButton.Content = $"Add {ticked} to List";
        AddButton.IsEnabled = ticked > 0;
        ResultText.Text = $"{_results.Count} found" + (known > 0 ? $", {known} already in your list" : "");
    }

    void TickAll_Click(object sender, RoutedEventArgs e) { foreach (var r in _results) r.IsTicked = true; }
    void UntickAll_Click(object sender, RoutedEventArgs e) { foreach (var r in _results) r.IsTicked = false; }
    void Link_Click(object sender, RoutedEventArgs e) => AppState.OpenWeb((sender as Hyperlink)?.Tag as string);

    void Add_Click(object sender, RoutedEventArgs e)
    {
        var (added, updated) = CandidateSaver.Save(_app.Db, _app.Game!.Id, _results.Where(r => r.IsTicked).Select(r => r.C).ToList());
        ShowResults(_results.Where(r => !r.IsTicked).ToList(), null);
        _app.Reload();
        _app.Status = $"Added {AppState.Plural(added, "contact")}" + (updated > 0 ? $" and filled in {AppState.Plural(updated, "contact")} you already had." : ".");
    }

    /// <summary>For automated checks: looks up one person and waits for it.</summary>
    public Task RunPersonAsync(string who) { PersonBox.Text = who; return FindPersonAsync(); }

    /// <summary>For automated checks: runs a search with these places and waits for it.</summary>
    public Task RunAsync(string places, string? country)
    {
        (YouTubeCheck.IsChecked, TwitchCheck.IsChecked) = (places.Contains("youtube"), places.Contains("twitch"));
        (BilibiliCheck.IsChecked, PressCheck.IsChecked) = (places.Contains("bilibili"), places.Contains("press"));
        if (country is not null) CountryBox.SelectedItem = country;
        return FindAsync();
    }
}
