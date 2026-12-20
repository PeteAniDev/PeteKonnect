using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using Microsoft.Win32;
using PeteKonnect.Core;
using PeteKonnect.Services;

namespace PeteKonnect.Views;

/// <summary>The sheet: every contact with its outreach for the current game.</summary>
public partial class ContactListView : UserControl
{
    const int FixedColumns = 8; // the sheet's own columns, always shown

    readonly AppState _app;
    ListFilter _filter = new();
    ListCollectionView _rows = null!;
    bool _loading;

    /// <summary>The user wants to write to this contact.</summary>
    public event Action<ContactRow>? WriteEmail;

    Window Owner => Window.GetWindow(this)!;
    List<ContactRow> Selected => Table.SelectedItems.Cast<ContactRow>().ToList();

    public ContactListView(AppState app)
    {
        _app = app;
        InitializeComponent();

        IEnumerable<string> Values(Func<ContactRow, string> value) =>
            _app.Rows.Select(value).Select(v => v.Length == 0 ? ListFilter.Blank : v).Distinct().OrderBy(v => v == ListFilter.Blank).ThenBy(v => v, StringComparer.CurrentCulture);
        StatusFilter.Options = () => ContactRow.StatusOptions;
        TypeFilter.Options = () => ContactRow.TypeOptions;
        CountryFilter.Options = () => Values(r => r.Country);
        LanguageFilter.Options = () => Values(r => r.Language);
        AudienceFilter.Options = CoverabilityFilter.Options = PriorityFilter.Options = () => ["High", "Medium", "Low", ListFilter.Blank];
        foreach (var f in new[] { StatusFilter, TypeFilter, CountryFilter, LanguageFilter, AudienceFilter, CoverabilityFilter, PriorityFilter }) f.Changed += ApplyFilter;

        var extra = Table.Columns.Skip(FixedColumns).ToList();
        ColumnsDropdown.Options = () => extra.Select(c => (string)c.Header);
        ColumnsDropdown.Selected = extra.Select(c => (string)c.Header).Where(h => !_app.Settings.HiddenColumns.Contains(h)).ToHashSet();
        void ShowColumns() { foreach (var c in extra) c.Visibility = ColumnsDropdown.Selected.Contains((string)c.Header) ? Visibility.Visible : Visibility.Collapsed; }
        ColumnsDropdown.Changed += () =>
        {
            ShowColumns();
            _app.Settings.HiddenColumns = extra.Select(c => (string)c.Header).Where(h => !ColumnsDropdown.Selected.Contains(h)).ToHashSet();
            _app.SaveSettings();
        };
        ShowColumns();

        foreach (var status in ContactRow.StatusOptions)
        {
            var item = new MenuItem { Header = status };
            item.Click += (_, _) => { foreach (var r in Selected) r.Status = status; };
            SetStatusMenu.Items.Add(item);
        }

        foreach (var priority in ContactRow.RatingOptions)
        {
            var item = new MenuItem { Header = priority.Length == 0 ? "None" : priority };
            item.Click += (_, _) => { foreach (var r in Selected) r.Priority = priority; };
            SetPriorityMenu.Items.Add(item);
        }

        LoadViews(null);
        _app.Reloaded += LoadRows;
        LoadRows();
    }

    void LoadRows()
    {
        var sort = _rows?.SortDescriptions.ToList();
        _rows = new ListCollectionView(_app.Rows) { Filter = o => o is ContactRow r && _filter.Matches(r.Contact, r.Outreach, DateOnly.FromDateTime(DateTime.Today)) };
        foreach (var s in sort ?? []) _rows.SortDescriptions.Add(s);
        Table.ItemsSource = _rows;
        foreach (var s in sort ?? [])
            if (Table.Columns.FirstOrDefault(c => c.SortMemberPath == s.PropertyName) is DataGridColumn c) c.SortDirection = s.Direction;
        IsEnabled = _app.Game is not null;
        UpdateCount();
    }

    /// <summary>Finishes an edit in progress: the table can't be filtered or reloaded during one.</summary>
    void EndEdit() { Table.CommitEdit(DataGridEditingUnit.Row, true); }

    // ------------------------------------------------------------------ filters and saved views

    void ShowFilter(ListFilter filter)
    {
        _loading = true;
        _filter = filter;
        SearchBox.Text = filter.Search;
        DueToggle.IsChecked = filter.DueOnly;
        (StatusFilter.Selected, TypeFilter.Selected, CountryFilter.Selected) = (filter.Statuses, filter.Types, filter.Countries);
        (LanguageFilter.Selected, AudienceFilter.Selected, CoverabilityFilter.Selected) = (filter.Languages, filter.Audience, filter.Coverability);
        PriorityFilter.Selected = filter.Priority;
        _loading = false;
        ApplyFilter();
    }

    void ApplyFilter()
    {
        if (_loading || _rows is null) return;
        EndEdit();
        _rows.Refresh();
        UpdateCount();
    }

    void UpdateCount()
    {
        int shown = _rows.Count, all = _app.Rows.Count;
        CountText.Text = shown == all ? AppState.Plural(all, "contact") : $"{shown:N0} of {AppState.Plural(all, "contact")}";
        EmptyHint.Visibility = shown == 0 && _app.Game is not null ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = all == 0 ? "No contacts yet. Import your sheet, add one by hand, or use Find." : "No contact matches these filters.";
        bool filtered = !Same(_filter, new());
        var view = CurrentView;
        ClearButton.Visibility = filtered ? Visibility.Visible : Visibility.Collapsed;
        SaveViewButton.Visibility = filtered && (view is null || !Same(_filter, view.Filter)) ? Visibility.Visible : Visibility.Collapsed;
        UpdateViewButton.Visibility = view is not null && !Same(_filter, view.Filter) ? Visibility.Visible : Visibility.Collapsed;
    }

    static bool Same(ListFilter a, ListFilter b) => a.Search == b.Search && a.DueOnly == b.DueOnly && a.Types.SetEquals(b.Types) && a.Countries.SetEquals(b.Countries)
        && a.Languages.SetEquals(b.Languages) && a.Audience.SetEquals(b.Audience) && a.Coverability.SetEquals(b.Coverability) && a.Priority.SetEquals(b.Priority) && a.Statuses.SetEquals(b.Statuses);

    SavedView? CurrentView => (ViewTabs.SelectedItem as ListBoxItem)?.Tag as SavedView;

    void LoadViews(long? select)
    {
        ViewTabs.Items.Clear();
        ViewTabs.Items.Add(new ListBoxItem { Content = "List", IsSelected = select is null });
        foreach (var v in _app.Db.Views())
        {
            var rename = new MenuItem { Header = "_Rename…" };
            rename.Click += (_, _) =>
            {
                if (PromptWindow.Ask(Owner, "Rename tab", "Name", v.Name) is string name) { v.Name = name; _app.Db.Save(v); LoadViews(v.Id); }
            };
            var delete = new MenuItem { Header = "_Delete tab" };
            delete.Click += (_, _) =>
            {
                if (MessageBox.Show(Owner, $"Delete the tab \"{v.Name}\"? Only the saved filters go, no contacts.", "Delete tab", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
                _app.Db.DeleteView(v.Id);
                LoadViews(null);
            };
            ViewTabs.Items.Add(new ListBoxItem { Content = v.Name, Tag = v, IsSelected = v.Id == select, ContextMenu = new ContextMenu { Items = { rename, delete } } });
        }
    }

    public void OpenView(string name)
    {
        if (ViewTabs.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Content is string s && s == name) is ListBoxItem item) item.IsSelected = true;
    }

    void ViewTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count > 0) ShowFilter(CurrentView?.Filter.Clone() ?? new());
    }

    void SaveView_Click(object sender, RoutedEventArgs e)
    {
        if (PromptWindow.Ask(Owner, "Save filters as a tab", "Name of the tab", "") is not string name) return;
        var view = new SavedView { Name = name, Filter = _filter.Clone() };
        _app.Db.Save(view);
        LoadViews(view.Id);
    }

    void UpdateView_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentView is not SavedView view) return;
        view.Filter = _filter.Clone();
        _app.Db.Save(view);
        UpdateCount();
    }

    void Search_TextChanged(object sender, TextChangedEventArgs e) { if (_loading) return; _filter.Search = SearchBox.Text; ApplyFilter(); }
    void Due_Click(object sender, RoutedEventArgs e) { _filter.DueOnly = DueToggle.IsChecked == true; ApplyFilter(); }
    void Clear_Click(object sender, RoutedEventArgs e) => ShowFilter(new());

    // ------------------------------------------------------------------ rows

    void Editor_Loaded(object sender, RoutedEventArgs e) { if (sender is TextBox box) { box.Focus(); box.SelectAll(); } }
    void Link_Click(object sender, RoutedEventArgs e) => AppState.OpenWeb((sender as Hyperlink)?.Tag as string);
    void OpenMedia_Click(object sender, RoutedEventArgs e) { foreach (var r in Selected.Take(10)) AppState.OpenWeb(r.PrimaryMedia); }

    void CopyEmail_Click(object sender, RoutedEventArgs e)
    {
        var emails = Selected.Select(r => r.Email).Where(m => m.Length > 0).ToList();
        if (emails.Count > 0) AppState.Copy(string.Join(", ", emails));
        _app.Status = emails.Count > 0 ? $"Copied {string.Join(", ", emails)}" : "No email address to copy.";
    }

    void Table_ContextMenuOpening(object sender, ContextMenuEventArgs e) { if (Table.SelectedItems.Count == 0) e.Handled = true; }
    void WriteEmail_Click(object sender, RoutedEventArgs e) { if (Selected.FirstOrDefault() is ContactRow r) WriteEmail?.Invoke(r); }
    void Keys_Click(object sender, RoutedEventArgs e) { if (Selected.FirstOrDefault() is ContactRow r) ShowKeys(r); }
    void KeysCell_Click(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is ContactRow r) ShowKeys(r); }

    void ShowKeys(ContactRow row)
    {
        EndEdit();
        new ContactKeysWindow(_app, row) { Owner = Owner }.ShowDialog();
    }

    void Add_Click(object sender, RoutedEventArgs e)
    {
        EndEdit();
        if (PromptWindow.Ask(Owner, "Add contact", "Name", "") is not string name) return;
        if (ContactCsv.Find(_app.Rows.Select(r => r.Contact).ToList(), "", name, "") is Contact known)
        {
            if (MessageBox.Show(Owner, $"\"{known.Name}\" is already in the list. Add another contact with this name?", "Add contact", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        }
        var contact = new Contact { Name = name };
        _app.Db.Save(contact);
        if (_rows.Count != _app.Rows.Count) ShowFilter(new()); // a new contact would be hidden by the filters
        _app.Reload();
        var row = _app.Rows.First(r => r.Contact.Id == contact.Id);
        Table.SelectedItem = row;
        Table.ScrollIntoView(row);
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        var rows = Selected;
        if (rows.Count == 0) return;
        var who = rows.Count == 1 ? $"\"{rows[0].Name}\"" : AppState.Plural(rows.Count, "contact");
        if (MessageBox.Show(Owner, $"Delete {who}? This removes them for every game, with their statuses and notes.", "Delete contacts", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        EndEdit();
        var kept = new List<string>();
        foreach (var r in rows)
        {
            try { _app.Db.DeleteContact(r.Contact.Id); }
            catch (InvalidOperationException ex) { kept.Add($"{r.Name}: {ex.Message}"); }
        }
        _app.Reload();
        if (kept.Count > 0) MessageBox.Show(Owner, "Not deleted:\n\n" + string.Join("\n", kept), "Delete contacts", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        EndEdit();
        var rows = Selected.Count > 0 ? Selected : _rows.Cast<ContactRow>().ToList();
        rows = rows.Where(r => Links.TypeOf(r.PrimaryMedia) is ContactType.YouTube or ContactType.Twitch).ToList();
        if (rows.Count == 0) { _app.Status = "None of these contacts has a YouTube or Twitch link."; return; }
        if (_app.Settings.YouTubeApiKey.Length == 0 && _app.Settings.TwitchClientSecret.Length == 0) { _app.Status = "Add a YouTube API key or a Twitch app in Settings first."; return; }
        RefreshButton.IsEnabled = false;
        try { await _app.RefreshStatsAsync(rows, default); }
        finally { RefreshButton.IsEnabled = true; }
    }

    // ------------------------------------------------------------------ import and export

    void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import your sheet", Filter = "CSV files|*.csv|All files|*.*" };
        if (dialog.ShowDialog(Owner) != true) return;
        EndEdit();
        CsvImportResult r;
        try { r = ContactCsv.Import(_app.Db, _app.Game!.Id, File.ReadAllText(dialog.FileName), DateTime.Now); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Owner, ex.Message, "Import", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _app.Reload();
        _app.Status = $"Imported: {r.Added} added, {r.Updated} updated, {r.Unchanged} unchanged" + (r.KeysAssigned > 0 ? $", {AppState.Plural(r.KeysAssigned, "Steam key")} assigned." : ".");
        if (r.Warnings.Count > 0) TextWindow.Show(Owner, "Import: please check", $"{_app.Status}\n\nThese cells need a look:\n\n" + string.Join("\n", r.Warnings));
    }

    void Export_Click(object sender, RoutedEventArgs e)
    {
        EndEdit();
        var dialog = new SaveFileDialog { Title = "Export the rows shown", Filter = "CSV files|*.csv", FileName = $"{_app.Game!.Name} contacts {DateTime.Today:yyyy-MM-dd}.csv" };
        foreach (var ch in Path.GetInvalidFileNameChars()) dialog.FileName = dialog.FileName.Replace(ch, '-');
        if (dialog.ShowDialog(Owner) != true) return;
        // With a byte order mark, so Excel reads Japanese and other scripts correctly.
        File.WriteAllText(dialog.FileName, ContactCsv.Export(_app.Db, _app.Game.Id, _rows.Cast<ContactRow>().Select(r => r.Contact)), new UTF8Encoding(true));
        _app.Status = $"Exported {AppState.Plural(_rows.Count, "contact")} to {dialog.FileName}";
    }
}
