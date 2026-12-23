using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PeteKonnect.Controls;
using PeteKonnect.Core;
using PeteKonnect.Services;
using PeteKonnect.Views;

namespace PeteKonnect;

public partial class MainWindow : Window
{
    readonly AppState _app;
    readonly StartupOptions _options;
    readonly ContactListView _list;
    readonly FindView _find;
    readonly KeysView _keys;
    readonly EmailsView _emails;
    bool _loading = true;

    public MainWindow(AppState app, StartupOptions options)
    {
        (_app, _options) = (app, options);
        DataContext = app;
        InitializeComponent();
        Icon = AppIcon.Render(256);
        TitleIcon.Source = AppIcon.Render(40);
        (_list, _find, _keys, _emails) = (new(app), new(app), new(app), new(app));
        _list.WriteEmail += row => { EmailsTab.IsChecked = true; _emails.WriteTo(row); };
        GameList.ItemsSource = app.Games;
        app.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppState.Game)) ShowGame(); };
        app.Reloaded += ShowGame;
        StateChanged += (_, _) => UpdateMaximizedLayout();
        (options.Tab switch { "find" => FindTab, "keys" => KeysTab, "emails" or "templates" => EmailsTab, _ => ListTab }).IsChecked = true;
        _loading = false;
        ShowGame();
        PlaceWindow();
        Loaded += async (_, _) =>
        {
            if (options.Snapshot is not null) await SnapshotAsync();
            else { _ = _app.UpdateLanguagesAsync(); await _app.RefreshStatsAsync(null, default); }
        };
    }

    void ShowGame()
    {
        GameDropdown.Text = _app.Game?.Name ?? "No game yet";
        _loading = true;
        GameList.Items.Refresh();
        GameList.SelectedItem = _app.Game;
        _loading = false;
        NoGame.Visibility = _app.Game is null ? Visibility.Visible : Visibility.Collapsed;
        EditGameButton.IsEnabled = EditGameMenu.IsEnabled = DeleteGameMenu.IsEnabled = _app.Game is not null;
    }

    void Screen_Checked(object sender, RoutedEventArgs e)
    {
        var next = sender == ListTab ? (UserControl)_list : sender == FindTab ? _find : sender == KeysTab ? _keys : _emails;
        if (Screen.Content == _emails && next != _emails && !_emails.KeepOrSaveTemplate())
        {
            Dispatcher.BeginInvoke(() => EmailsTab.IsChecked = true);
            return;
        }
        Screen.Content = next;
    }

    void GameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || GameList.SelectedItem is not Game game || game == _app.Game) return;
        GameDropdown.IsOpen = false;
        if (_emails.KeepOrSaveTemplate()) _app.SelectGame(game); else ShowGame();
    }

    // ------------------------------------------------------------------ menus

    void MenuButton_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        (button.ContextMenu!.PlacementTarget, button.ContextMenu.Placement, button.ContextMenu.IsOpen) = (button, PlacementMode.Bottom, true);
    }

    void AddGame_Click(object sender, RoutedEventArgs e) { GameDropdown.IsOpen = false; if (_emails.KeepOrSaveTemplate()) GameWindow.Add(this, _app); }
    void EditGame_Click(object sender, RoutedEventArgs e) { GameDropdown.IsOpen = false; if (_emails.KeepOrSaveTemplate()) GameWindow.Edit(this, _app); }

    void DeleteGame_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Game is not Game game) return;
        if (MessageBox.Show(this, $"Delete \"{game.Name}\"? Its statuses, coverability and email templates go too. Contacts stay.", "Delete game", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try { _app.Db.DeleteGame(game.Id); }
        catch (InvalidOperationException ex) { MessageBox.Show(this, ex.Message, "Delete game", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        _app.Games.Remove(game);
        _app.SelectGame(_app.Games.FirstOrDefault());
    }

    void DataFolder_Click(object sender, RoutedEventArgs e) => Process.Start(new ProcessStartInfo(_app.DataFolder) { UseShellExecute = true });
    void Settings_Click(object sender, RoutedEventArgs e) => new SettingsWindow(_app) { Owner = this }.ShowDialog();

    // ------------------------------------------------------------------ window

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

    /// <summary>A maximized window hangs over the screen's edges by its frame: pull the content back in.</summary>
    void UpdateMaximizedLayout()
    {
        bool max = WindowState == WindowState.Maximized;
        double frame = max ? (GetSystemMetrics(32) + GetSystemMetrics(92)) / VisualTreeHelper.GetDpi(this).DpiScaleX : 0;
        RootGrid.Margin = new Thickness(frame);
        (MaxButton.Content, MaxButton.ToolTip) = max ? ("\uE923", "Restore") : ("\uE922", "Maximize");
    }

    void PlaceWindow()
    {
        if (_options.Snapshot is not null)
        {
            // Off-screen, so a check never covers or takes focus from what the user is doing.
            (WindowStartupLocation, ShowInTaskbar, ShowActivated) = (WindowStartupLocation.Manual, false, false);
            (Left, Top, Width, Height) = (-30000, -30000, _options.Width, _options.Height);
            return;
        }
        if (_options.EmbedIn != 0) { Embedding.Attach(this, _options.EmbedIn); return; }
        var s = _app.Settings;
        if (s.WindowWidth is double w && s.WindowHeight is double h) (Width, Height) = (Math.Max(w, MinWidth), Math.Max(h, MinHeight));
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (s.WindowLeft is double left && s.WindowTop is double top && screen.Contains(new Point(left + 100, top + 15))) (Left, Top) = (left, top);
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_options.Snapshot is not null) return;
        if (!_emails.KeepOrSaveTemplate()) { e.Cancel = true; return; }
        if (_options.EmbedIn != 0) { _app.SaveSettings(); return; }
        var s = _app.Settings;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        (s.WindowLeft, s.WindowTop, s.WindowWidth, s.WindowHeight, s.WindowMaximized) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height, WindowState == WindowState.Maximized);
        _app.SaveSettings();
    }

    // ------------------------------------------------------------------ snapshots for automated checks

    async Task SnapshotAsync()
    {
        if (_options.View is string view) _list.OpenView(view);
        var row = _app.Rows.FirstOrDefault(r => r.Name == _options.Contact);
        if (_options.Tab == "emails" && row is not null) _emails.WriteTo(row);
        if (_options.Tab == "templates") _emails.ShowTemplates();
        await _app.UpdateLanguagesAsync();
        if (_options.Find is string places) await _find.RunAsync(places, _options.Country);
        if (_options.Person is string who) await _find.RunPersonAsync(who);
        FrameworkElement picture = RootGrid;
        Window? dialog = _options.Dialog switch { "settings" => new SettingsWindow(_app), "game" => GameWindow.Preview(_app), "keys" when row is not null => new ContactKeysWindow(_app, row), _ => null };
        if (dialog is not null)
        {
            (dialog.WindowStartupLocation, dialog.ShowActivated, dialog.Left, dialog.Top) = (WindowStartupLocation.Manual, false, -30000, -30000);
            dialog.Show();
            picture = (FrameworkElement)dialog.Content;
        }
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); // let it lay out and draw
        var size = new Size(picture.ActualWidth + picture.Margin.Left + picture.Margin.Right, picture.ActualHeight + picture.Margin.Top + picture.Margin.Bottom);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(picture) { Stretch = Stretch.None }, null, new Rect(picture.Margin.Left, picture.Margin.Top, picture.ActualWidth, picture.ActualHeight));
        }
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using (var fs = File.Create(_options.Snapshot!)) encoder.Save(fs);
        Application.Current.Shutdown();
    }
}
