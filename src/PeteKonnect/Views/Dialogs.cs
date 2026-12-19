using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PeteKonnect.Core;
using PeteKonnect.Services;

namespace PeteKonnect.Views;

/// <summary>Shared pieces of the small dialogs.</summary>
static class Ui
{
    public static T Styled<T>(T element, string style) where T : FrameworkElement
    {
        element.SetResourceReference(FrameworkElement.StyleProperty, style);
        if (element is Window w) w.WindowStartupLocation = WindowStartupLocation.CenterOwner; // a style can't set this
        return element;
    }
    public static TextBlock Label(string text, double top = 12) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, top, 0, 5) };
    public static TextBlock Hint(string text, double top = 0) => Styled(new TextBlock { Text = text, Margin = new Thickness(0, top, 0, 4) }, "Hint");

    public static Button Button(string text, RoutedEventHandler click, bool primary = false)
    {
        var b = Styled(new Button { Content = text, MinWidth = 76, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 5, 12, 5) }, primary ? "PrimaryButton" : "DefaultButton");
        b.Click += click;
        return b;
    }

    public static StackPanel Buttons(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var b in buttons) row.Children.Add(b);
        return row;
    }
}

/// <summary>Asks for one line of text.</summary>
public sealed class PromptWindow : Window
{
    readonly TextBox _box;

    PromptWindow(string title, string label, string text)
    {
        Ui.Styled(this, "Dialog");
        (Title, Width, SizeToContent) = (title, 380, SizeToContent.Height);
        _box = Ui.Styled(new TextBox { Text = text }, "InputBox");
        var ok = Ui.Button("OK", (_, _) => { if (_box.Text.Trim().Length > 0) DialogResult = true; }, primary: true);
        ok.IsDefault = true;
        var cancel = Ui.Button("Cancel", (_, _) => { });
        cancel.IsCancel = true;
        Content = new StackPanel { Margin = new Thickness(18), Children = { Ui.Label(label, 0), _box, Ui.Buttons(ok, cancel) } };
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    /// <summary>The text, or null when cancelled.</summary>
    public static string? Ask(Window owner, string title, string label, string text)
    {
        var w = new PromptWindow(title, label, text) { Owner = owner };
        return w.ShowDialog() == true ? w._box.Text.Trim() : null;
    }
}

/// <summary>Shows a longer text that can be scrolled and copied.</summary>
public static class TextWindow
{
    public static void Show(Window owner, string title, string text)
    {
        var w = Ui.Styled(new Window { Title = title, Width = 620, Height = 420, Owner = owner }, "Dialog");
        w.ResizeMode = ResizeMode.CanResize;
        var close = Ui.Button("Close", (_, _) => w.Close());
        close.IsCancel = close.IsDefault = true;
        var buttons = Ui.Buttons(Ui.Button("Copy", (_, _) => AppState.Copy(text)), close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        w.Content = new DockPanel { Margin = new Thickness(18), Children = { buttons, Ui.Styled(new TextBox { Text = text, IsReadOnly = true }, "Multiline") } };
        w.ShowDialog();
    }
}

/// <summary>Picks one contact from the list.</summary>
public sealed class PickContactWindow : Window
{
    readonly ListBox _list;

    PickContactWindow(AppState app, string title)
    {
        Ui.Styled(this, "Dialog");
        (Title, Width, Height) = (title, 420, 480);
        var search = Ui.Styled(new TextBox { Tag = "Search by name or email", Margin = new Thickness(0, 0, 0, 8) }, "InputBox");
        _list = Ui.Styled(new ListBox { DisplayMemberPath = nameof(ContactRow.Name), BorderThickness = new Thickness(1) }, "PlainList");
        _list.ItemContainerStyle = new Style(typeof(ListBoxItem), (Style)FindResource("ListRow")) { Setters = { new Setter(PaddingProperty, new Thickness(8, 6, 8, 6)) } };
        void Fill() => _list.ItemsSource = app.Rows.Where(r => (r.Name + " " + r.Email).Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).OrderBy(r => r.Name, StringComparer.CurrentCulture).ToList();
        search.TextChanged += (_, _) => Fill();
        Fill();
        var ok = Ui.Button("Choose", (_, _) => { if (_list.SelectedItem is not null) DialogResult = true; }, primary: true);
        ok.IsDefault = true;
        var cancel = Ui.Button("Cancel", (_, _) => { });
        cancel.IsCancel = true;
        _list.MouseDoubleClick += (_, _) => { if (_list.SelectedItem is not null) DialogResult = true; };
        var buttons = Ui.Buttons(ok, cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(search, Dock.Top);
        Content = new DockPanel { Margin = new Thickness(18), Children = { buttons, search, _list } };
        Loaded += (_, _) => search.Focus();
    }

    public static ContactRow? Ask(Window owner, AppState app, string title)
    {
        var w = new PickContactWindow(app, title) { Owner = owner };
        return w.ShowDialog() == true ? w._list.SelectedItem as ContactRow : null;
    }
}

/// <summary>The Steam keys of one contact for the current game: assign, copy, unassign.</summary>
public sealed class ContactKeysWindow : Window
{
    readonly AppState _app;
    readonly ContactRow _row;
    readonly StackPanel _keys = new();
    readonly TextBlock _free = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    readonly TextBox _count = Ui.Styled(new TextBox { Text = "1", Width = 48 }, "InputBox");
    readonly Button _assign;

    public ContactKeysWindow(AppState app, ContactRow row)
    {
        (_app, _row) = (app, row);
        Ui.Styled(this, "Dialog");
        (Title, Width, SizeToContent) = ($"Steam keys: {row.Name}", 500, SizeToContent.Height);
        _assign = Ui.Button("Assign", Assign_Click, primary: true);
        _assign.IsDefault = true;
        var assignRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "Assign the next", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, _count, _assign, _free } };
        var close = Ui.Button("Close", (_, _) => Close());
        close.IsCancel = true;
        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Children = { Ui.Label($"{app.Game!.Name} keys of {row.Name}", 0), new ScrollViewer { Content = _keys, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 14) }, assignRow, Ui.Buttons(close) },
        };
        Show(row.Keys);
    }

    void Show(List<SteamKey> keys)
    {
        _keys.Children.Clear();
        if (keys.Count == 0) _keys.Children.Add(Ui.Hint("No keys yet."));
        foreach (var k in keys)
        {
            var unassign = Ui.Styled(new Button { Content = "Unassign…", Margin = new Thickness(12, 0, 0, 0) }, "LinkButton");
            unassign.Click += (_, _) => { if (KeyActions.ConfirmUnassign(this, [(k, _row.Name)])) { _app.Db.UnassignKey(k.Id); Reload(); } };
            var copy = Ui.Styled(new Button { Content = "Copy", Margin = new Thickness(12, 0, 0, 0) }, "LinkButton");
            copy.Click += (_, _) => AppState.Copy(k.Key);
            var line = new DockPanel { Margin = new Thickness(0, 4, 6, 4) };
            foreach (var b in new[] { unassign, copy }) { DockPanel.SetDock(b, Dock.Right); line.Children.Add(b); }
            line.Children.Add(new TextBlock { Text = k.Key, FontFamily = new("Consolas"), FontSize = 13 });
            line.Children.Add(Ui.Styled(new TextBlock { Text = k.SentAt is DateTime sent ? $"   sent {sent:yyyy-MM-dd}" : "   not sent yet", VerticalAlignment = VerticalAlignment.Center }, "Hint"));
            _keys.Children.Add(line);
        }
        int free = _app.Db.Keys(_app.Game!.Id).Count(k => k.ContactId is null);
        _free.Text = $"{AppState.Plural(free, "key")} free";
        _assign.IsEnabled = free > 0;
    }

    void Reload() { _row.ReloadKeys(); Show(_row.Keys); }

    void Assign_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(_count.Text.Trim(), out int n) || n < 1) { MessageBox.Show(this, "Write how many keys to assign, such as 1 or 3.", Title); return; }
        try { _app.Db.AssignNextKeys(_app.Game!.Id, _row.Contact.Id, n, DateTime.Now); }
        catch (InvalidOperationException ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Information); }
        Reload();
    }
}

static class KeyActions
{
    public static bool ConfirmUnassign(Window owner, IReadOnlyList<(SteamKey Key, string Contact)> keys)
    {
        int sent = keys.Count(k => k.Key.SentAt is not null);
        var what = keys.Count == 1 ? $"Unassign {keys[0].Key.Key} from {keys[0].Contact}?" : $"Unassign {keys.Count} keys?";
        var warning = sent == 0 ? "" : $"\n\n{(keys.Count == 1 ? "This key was" : $"{AppState.Plural(sent, "key")} of these {(sent == 1 ? "was" : "were")}")} already emailed. The contact may have used it, so giving it to someone else could fail.";
        return MessageBox.Show(owner, $"{what} It becomes free for someone else.{warning}", "Unassign", MessageBoxButton.OKCancel, sent > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK;
    }
}
