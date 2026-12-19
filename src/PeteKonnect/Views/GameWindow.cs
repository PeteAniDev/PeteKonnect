using System.Windows;
using System.Windows.Controls;
using PeteKonnect.Core;
using PeteKonnect.Core.Find;
using PeteKonnect.Services;

namespace PeteKonnect.Views;

/// <summary>Adds a game from its Steam link, or edits one.</summary>
public sealed class GameWindow : Window
{
    readonly AppState _app;
    readonly Game _game;
    readonly TextBox _link, _name, _genres, _description, _similar;
    readonly TextBlock _message = Ui.Hint("", 6);
    readonly Button _load;
    string? _loadedLanguages;
    readonly CancellationTokenSource _closed = new();

    GameWindow(AppState app, Game game)
    {
        (_app, _game) = (app, game);
        Ui.Styled(this, "Dialog");
        (Title, Width, SizeToContent) = (game.Id == 0 ? "Add game" : "Edit game", 560, SizeToContent.Height);
        _link = Ui.Styled(new TextBox { Text = game.StoreUrl, Tag = "https://store.steampowered.com/app/…" }, "InputBox");
        _name = Ui.Styled(new TextBox { Text = game.Name }, "InputBox");
        _genres = Ui.Styled(new TextBox { Text = game.Genres }, "InputBox");
        _description = Ui.Styled(new TextBox { Text = game.Description, Height = 64 }, "Multiline");
        _similar = Ui.Styled(new TextBox { Text = game.SimilarGames, Height = 96 }, "Multiline");
        _load = Ui.Button("Load from Steam", Load_Click);
        DockPanel.SetDock(_load, Dock.Right);
        var save = Ui.Button("Save", Save_Click, primary: true);
        var cancel = Ui.Button("Cancel", (_, _) => { });
        cancel.IsCancel = true;
        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Children =
            {
                Ui.Label("Steam link", 0), new DockPanel { Children = { _load, _link } }, _message,
                Ui.Label("Name"), _name,
                Ui.Label("Genres and tags"), Ui.Hint("Separated by commas. Find offers these to search with."), _genres,
                Ui.Label("Description"), _description,
                Ui.Label("Similar games"), Ui.Hint("One per line. The Find screen can suggest these with AI."), _similar,
                Ui.Buttons(save, cancel),
            },
        };
        Loaded += (_, _) => _link.Focus();
        Closed += (_, _) => _closed.Cancel();
    }

    async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (SteamStore.ParseAppId(_link.Text) is not long id) { _message.Text = "Paste the link of a Steam store page."; return; }
        _load.IsEnabled = false;
        _message.Text = "Reading the Steam page…";
        try
        {
            var g = await _app.Steam.LoadAsync(id, _closed.Token);
            (_link.Text, _name.Text, _genres.Text, _description.Text) = (g.StoreUrl, g.Name, g.Genres, g.Description);
            _loadedLanguages = g.Languages;
            _message.Text = $"Loaded from Steam. Languages on the page: {g.Languages}.";
        }
        catch (FindException ex) { _message.Text = ex.Message; }
        catch (OperationCanceledException) { }
        finally { _load.IsEnabled = true; }
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_name.Text.Trim().Length == 0) { _message.Text = "The game needs a name."; return; }
        _game.Name = _name.Text.Trim();
        var appId = SteamStore.ParseAppId(_link.Text);
        // With another link that wasn't loaded, the old page's languages don't apply. They are read again after saving.
        if (appId != _game.SteamAppId) _game.Languages = "";
        if (_loadedLanguages is not null) _game.Languages = _loadedLanguages;
        _game.SteamAppId = appId;
        _game.StoreUrl = _game.SteamAppId is long id ? SteamStore.UrlOf(id) : _link.Text.Trim();
        (_game.Genres, _game.Description, _game.SimilarGames) = (_genres.Text.Trim(), _description.Text.Trim(), _similar.Text.ReplaceLineEndings("\n").Trim());
        bool isNew = _game.Id == 0;
        _app.Db.InTransaction(() =>
        {
            _app.Db.Save(_game);
            if (isNew) foreach (var t in EmailComposer.Defaults(_game.Id)) _app.Db.Save(t);
        });
        DialogResult = true;
    }

    public static void Add(Window owner, AppState app)
    {
        var game = new Game();
        if (new GameWindow(app, game) { Owner = owner }.ShowDialog() != true) return;
        app.Games.Add(game);
        app.SelectGame(game);
    }

    public static void Edit(Window owner, AppState app)
    {
        if (app.Game is Game game && new GameWindow(app, game) { Owner = owner }.ShowDialog() == true) app.SelectGame(game);
    }

    /// <summary>For snapshots.</summary>
    public static Window Preview(AppState app) => new GameWindow(app, app.Game ?? new Game());
}
