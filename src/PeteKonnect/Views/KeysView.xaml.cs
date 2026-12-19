using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PeteKonnect.Core;
using PeteKonnect.Services;

namespace PeteKonnect.Views;

public sealed record KeyRow(SteamKey Key, string Contact)
{
    public string State => Key.ContactId is null ? "Free" : Key.SentAt is null ? "Assigned" : "Sent";
}

/// <summary>Every Steam key of the current game, and who has it.</summary>
public partial class KeysView : UserControl
{
    readonly AppState _app;
    List<KeyRow> _all = new();

    Window Owner => Window.GetWindow(this)!;
    List<KeyRow> Selected => Table.SelectedItems.Cast<KeyRow>().ToList();

    public KeysView(AppState app)
    {
        _app = app;
        InitializeComponent();
        StateFilter.Options = () => ["Free", "Assigned", "Sent"];
        StateFilter.Changed += Show;
        IsVisibleChanged += (_, _) => { if (IsVisible) Load(); };
        _app.Reloaded += () => { if (IsVisible) Load(); };
        Load();
    }

    void Load()
    {
        IsEnabled = _app.Game is not null;
        var names = _app.Rows.ToDictionary(r => r.Contact.Id, r => r.Name);
        _all = _app.Game is null ? new() : _app.Db.Keys(_app.Game.Id).Select(k => new KeyRow(k, k.ContactId is long id ? names.GetValueOrDefault(id, "") : "")).ToList();
        Show();
    }

    void Show()
    {
        var search = SearchBox.Text.Trim();
        var shown = _all.Where(r => (StateFilter.Selected.Count == 0 || StateFilter.Selected.Contains(r.State))
            && (r.Key.Key + " " + r.Contact + " " + r.Key.Batch).Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
        Table.ItemsSource = shown;
        int Count(string state) => _all.Count(r => r.State == state);
        CountText.Text = $"{Count("Free"):N0} free  ·  {Count("Assigned"):N0} assigned, not sent  ·  {Count("Sent"):N0} sent";
        EmptyText.Text = shown.Count > 0 || _app.Game is null ? "" : _all.Count == 0 ? "No keys yet. Import a .txt file with one key per line." : "No key matches.";
        Table_SelectionChanged(this, null);
    }

    void Table_SelectionChanged(object sender, SelectionChangedEventArgs? e)
    {
        var rows = Selected;
        CopyButton.IsEnabled = rows.Count > 0;
        AssignButton.IsEnabled = DeleteButton.IsEnabled = rows.Count > 0 && rows.All(r => r.Key.ContactId is null);
        UnassignButton.IsEnabled = rows.Count > 0 && rows.All(r => r.Key.ContactId is not null);
    }

    void Filter_Changed(object sender, TextChangedEventArgs e) => Show();

    /// <summary>Shows the change here and in the List.</summary>
    void KeysChanged(IEnumerable<long?> contacts)
    {
        var ids = contacts.ToHashSet();
        foreach (var r in _app.Rows.Where(r => ids.Contains(r.Contact.Id))) r.ReloadKeys();
        Load();
    }

    void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = $"Import Steam keys for {_app.Game!.Name}", Filter = "Text files|*.txt|All files|*.*" };
        if (dialog.ShowDialog(Owner) != true) return;
        KeyImportResult r;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 20_000_000) { MessageBox.Show(Owner, "This file is too big to be a list of keys.", "Import keys"); return; }
            r = KeyImport.Import(_app.Db, _app.Game.Id, File.ReadAllText(dialog.FileName), Path.GetFileName(dialog.FileName), DateTime.Now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(Owner, ex.Message, "Import keys", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        Load();
        _app.Status = $"{AppState.Plural(r.Added, "key")} imported for {_app.Game.Name}" + (r.Duplicates > 0 ? $", {AppState.Plural(r.Duplicates, "duplicate")} skipped." : ".");
        if (r.Rejected.Count > 0)
            TextWindow.Show(Owner, "Import keys: please check", $"{_app.Status}\n\n{AppState.Plural(r.Rejected.Count, "line")} didn't look like a Steam key (AAAAA-BBBBB-CCCCC) and {(r.Rejected.Count == 1 ? "was" : "were")} left out:\n\n"
                + string.Join("\n", r.Rejected.Take(500).Select(x => $"Line {x.Line}: {(x.Text.Length > 120 ? x.Text[..120] + "…" : x.Text)}")));
    }

    void Assign_Click(object sender, RoutedEventArgs e)
    {
        var keys = Selected.Select(r => r.Key.Id).ToList();
        if (PickContactWindow.Ask(Owner, _app, $"Assign {AppState.Plural(keys.Count, "key")} to") is not ContactRow to) return;
        _app.Db.AssignKeys(keys, to.Contact.Id, DateTime.Now);
        KeysChanged([to.Contact.Id]);
        _app.Status = $"Assigned {AppState.Plural(keys.Count, "key")} to {to.Name}.";
    }

    void Unassign_Click(object sender, RoutedEventArgs e)
    {
        var rows = Selected;
        if (!KeyActions.ConfirmUnassign(Owner, rows.Select(r => (r.Key, r.Contact)).ToList())) return;
        _app.Db.InTransaction(() => { foreach (var r in rows) _app.Db.UnassignKey(r.Key.Id); });
        KeysChanged(rows.Select(r => r.Key.ContactId));
    }

    void Copy_Click(object sender, RoutedEventArgs e) { AppState.Copy(string.Join("\r\n", Selected.Select(r => r.Key.Key))); _app.Status = $"Copied {AppState.Plural(Selected.Count, "key")}."; }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        var rows = Selected;
        if (MessageBox.Show(Owner, $"Delete {AppState.Plural(rows.Count, "free key")} from the app? You would need the .txt file to get {(rows.Count == 1 ? "it" : "them")} back.", "Delete keys", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        _app.Db.InTransaction(() => { foreach (var r in rows) _app.Db.DeleteKey(r.Key.Id); });
        Load();
    }
}
