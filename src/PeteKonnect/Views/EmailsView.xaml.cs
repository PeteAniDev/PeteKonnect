using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PeteKonnect.Core;
using PeteKonnect.Services;

namespace PeteKonnect.Views;

public sealed record TemplateItem(EmailTemplate Template)
{
    public string Label => $"{Labels.Of(Template.Kind)}  ·  {Template.Language}";
    public override string ToString() => Label;
}

/// <summary>Writes an email to one contact from a template, and edits the templates.</summary>
public partial class EmailsView : UserControl
{
    const int MaxMailLink = 1900; // Windows cuts longer links off

    readonly AppState _app;
    List<EmailTemplate> _templates = new();
    ContactRow? _row;
    ComposedEmail? _email;
    ContactRow? _emailFor; // whose email is in the boxes
    string _emailKeys = "";
    bool _loading;
    TextBox _lastBox;

    Window Owner => Window.GetWindow(this)!;

    public EmailsView(AppState app)
    {
        _app = app;
        InitializeComponent();
        _lastBox = TemplateBody;
        StatusFilter.Options = () => ContactRow.StatusOptions;
        StatusFilter.Changed += FillContacts;
        foreach (var (field, meaning) in EmailComposer.Fields)
        {
            var b = Ui.Styled(new Button { Content = field, ToolTip = meaning, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(7, 2, 7, 2), Focusable = false }, "DefaultButton");
            b.Click += (_, _) => { _lastBox.SelectedText = field; _lastBox.CaretIndex += field.Length; _lastBox.Focus(); };
            FieldButtons.Children.Add(b);
        }
        IsVisibleChanged += (_, _) => { if (IsVisible) FillContacts(); };
        _app.Reloaded += Load;
        Load();
    }

    void Load()
    {
        IsEnabled = _app.Game is not null;
        LoadTemplates(null);
        FillContacts();
    }

    // ------------------------------------------------------------------ write

    void FillContacts()
    {
        var keep = _row?.Contact.Id;
        var search = SearchBox.Text.Trim();
        var rows = _app.Rows.Where(r => (StatusFilter.Selected.Count == 0 || StatusFilter.Selected.Contains(r.Status))
            && (r.Name + " " + r.Email).Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _loading = true;
        ContactList.ItemsSource = rows;
        ContactList.SelectedItem = rows.FirstOrDefault(r => r.Contact.Id == keep);
        _loading = false;
        ShowContact(ContactList.SelectedItem as ContactRow);
    }

    public void WriteTo(ContactRow row)
    {
        Tabs.SelectedIndex = 0;
        StatusFilter.Selected = new();
        SearchBox.Text = "";
        _row = row;
        FillContacts();
        ContactList.ScrollIntoView(row);
    }

    public void ShowTemplates() { Tabs.SelectedIndex = 1; TemplateList.SelectedIndex = 0; }

    void ShowContact(ContactRow? row)
    {
        _row = row;
        Editor.Visibility = row is null ? Visibility.Collapsed : Visibility.Visible;
        PickText.Visibility = row is null ? Visibility.Visible : Visibility.Collapsed;
        if (row is null) { _email = null; return; }
        if (row == _emailFor && _email is not null)
        {
            // Back at the same contact: an edited text stays, an untouched one is written again with the latest details.
            if (!Edited) { Compose(); return; }
            ToBox.Text = row.Email;
            if (KeyIds(row) != _emailKeys) ShowWarnings(["This contact's Steam keys changed after this email was written. Press Undo my edits to write it again."]);
            return;
        }
        var kind = EmailComposer.NextKind(row.Outreach.Status);
        var template = EmailComposer.Pick(_templates, kind, row.Language) ?? _templates.FirstOrDefault();
        _loading = true;
        TemplateBox.ItemsSource = _templates.Select(t => new TemplateItem(t)).ToList();
        TemplateBox.SelectedItem = TemplateBox.Items.Cast<TemplateItem>().FirstOrDefault(i => i.Template == template);
        _loading = false;
        SentText.Text = "";
        Compose();
    }

    void Compose()
    {
        if (_row is null) return;
        (_emailFor, _emailKeys) = (_row, KeyIds(_row));
        KeysText.Text = _row.Keys.Count == 0 ? "none assigned" : $"{_row.Keys.Count} assigned";
        ToBox.Text = _row.Email;
        if ((TemplateBox.SelectedItem as TemplateItem)?.Template is not EmailTemplate t)
        {
            _email = null;
            (SubjectBox.Text, BodyBox.Text) = ("", "");
            ShowWarnings(["This game has no templates. Add one under Templates."]);
            return;
        }
        _email = EmailComposer.Compose(t, _app.Game!, _row.Contact, _row.Keys, _app.Settings.MyName);
        (SubjectBox.Text, BodyBox.Text) = (_email.Subject, _email.Body);
        ShowWarnings(_email.Warnings);
    }

    void ShowWarnings(List<string> warnings)
    {
        WarningBox.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WarningText.Text = string.Join("\n", warnings);
    }

    static string KeyIds(ContactRow row) => string.Join(",", row.Keys.Select(k => k.Id));

    bool Edited => _email is not null && (SubjectBox.Text != _email.Subject || BodyBox.Text.ReplaceLineEndings() != _email.Body.ReplaceLineEndings());

    void Search_TextChanged(object sender, TextChangedEventArgs e) { if (!_loading) FillContacts(); }
    void ContactList_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) ShowContact(ContactList.SelectedItem as ContactRow); }
    void TemplateBox_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) { SentText.Text = ""; Compose(); } }
    void Reset_Click(object sender, RoutedEventArgs e) => Compose();

    void Keys_Click(object sender, RoutedEventArgs e)
    {
        if (_row is null) return;
        bool edited = Edited;
        var before = KeyIds(_row);
        new ContactKeysWindow(_app, _row) { Owner = Owner }.ShowDialog();
        if (before == KeyIds(_row)) return;
        if (edited && MessageBox.Show(Owner, "The keys changed. Write the email again from the template? Your edits to this email would be lost.", "Steam keys", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        { KeysText.Text = $"{_row.Keys.Count} assigned"; return; }
        Compose();
    }

    void CopyTo_Click(object sender, RoutedEventArgs e) => CopyText(ToBox.Text, "address");
    void CopySubject_Click(object sender, RoutedEventArgs e) => CopyText(SubjectBox.Text, "subject");
    void CopyBody_Click(object sender, RoutedEventArgs e) => CopyText(BodyBox.Text, "text");

    void CopyText(string text, string what)
    {
        if (text.Length == 0) { _app.Status = $"There's no {what} to copy."; return; }
        AppState.Copy(text);
        _app.Status = $"Copied the {what}.";
    }

    void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_row is null || !Emails.IsValid(ToBox.Text)) { _app.Status = "This contact has no valid email address."; return; }
        var link = EmailComposer.MailTo(ToBox.Text.Trim(), SubjectBox.Text, BodyBox.Text);
        if (link.Length > MaxMailLink)
        {
            AppState.Copy(BodyBox.Text);
            link = EmailComposer.MailTo(ToBox.Text.Trim(), SubjectBox.Text, null);
            _app.Status = "This email is too long to hand over in one go: its text was copied, paste it into the new email.";
        }
        else _app.Status = "Opened in your mail app. When it's sent, press Mark as sent.";
        try { Process.Start(new ProcessStartInfo(link) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { _app.Status = "Windows has no mail app set up. Use the Copy buttons instead."; }
    }

    void Sent_Click(object sender, RoutedEventArgs e)
    {
        if (_row is null || (TemplateBox.SelectedItem as TemplateItem)?.Template is not EmailTemplate t) return;
        // The text as it is now decides which keys went out, not the template.
        var keys = _row.Keys.Where(k => BodyBox.Text.Contains(k.Key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (WarningBox.Visibility == Visibility.Visible && !Edited
            && MessageBox.Show(Owner, "This email still has a problem:\n\n" + WarningText.Text + "\n\nMark it as sent anyway?", "Mark as sent", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _app.Db.MarkSent(_row.Outreach, t.Kind, keys, DateTime.Now, _app.Settings.FollowUpDays);
        _row.ReloadKeys();
        SentText.Text = $"Marked as sent. Status: {_row.Status}" + (_row.FollowUp.Length > 0 ? $", follow up on {_row.FollowUp}." : ".");
    }

    // ------------------------------------------------------------------ templates

    void LoadTemplates(long? select)
    {
        _templates = _app.Game is null ? new() : _app.Db.Templates(_app.Game.Id).OrderBy(t => t.Language != "English").ThenBy(t => t.Language).ThenBy(t => t.Kind).ToList();
        var items = _templates.Select(t => new TemplateItem(t)).ToList();
        TemplateList.ItemsSource = items;
        TemplateList.SelectedItem = items.FirstOrDefault(i => i.Template.Id == select) ?? items.FirstOrDefault();
        TemplateEditor.Visibility = TemplateList.SelectedItem is null ? Visibility.Collapsed : Visibility.Visible;
        _email = null; // written again from the new templates
    }

    EmailTemplate? CurrentTemplate => (TemplateList.SelectedItem as TemplateItem)?.Template;
    EmailTemplate? _editing;

    bool TemplateChanged => _editing is not null && (TemplateSubject.Text != _editing.Subject || TemplateBody.Text.ReplaceLineEndings("\n") != _editing.Body.ReplaceLineEndings("\n"));

    /// <summary>Asks about unsaved template edits. False = stay here.</summary>
    public bool KeepOrSaveTemplate()
    {
        if (!TemplateChanged) return true;
        var answer = MessageBox.Show(Owner, "Save your changes to this template?", "Templates", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes) StoreTemplate();
        else if (answer == MessageBoxResult.No) ShowTemplate(_editing);
        return answer != MessageBoxResult.Cancel;
    }

    void StoreTemplate()
    {
        (_editing!.Subject, _editing.Body) = (TemplateSubject.Text, TemplateBody.Text.ReplaceLineEndings("\n"));
        _app.Db.Save(_editing);
        _email = null;
        Template_TextChanged(this, null);
    }

    void ShowTemplate(EmailTemplate? t)
    {
        _editing = null;
        TemplateEditor.Visibility = t is null ? Visibility.Collapsed : Visibility.Visible;
        if (t is null) return;
        TemplateTitle.Text = new TemplateItem(t).Label;
        (TemplateSubject.Text, TemplateBody.Text) = (t.Subject, t.Body);
        _editing = t;
        Template_TextChanged(this, null);
    }

    void TemplateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var next = CurrentTemplate;
        if (next != _editing && e.RemovedItems.Count > 0 && IsVisible && !KeepOrSaveTemplate())
        {
            _loading = true;
            TemplateList.SelectedItem = e.RemovedItems[0];
            _loading = false;
            return;
        }
        ShowTemplate(next);
    }

    void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs || !IsLoaded || _loading) return;
        if (Tabs.SelectedIndex == 0)
        {
            if (!KeepOrSaveTemplate()) { _loading = true; Tabs.SelectedIndex = 1; _loading = false; return; }
            FillContacts();
        }
    }

    void Template_TextChanged(object sender, TextChangedEventArgs? e)
    {
        if (TemplateState is null) return;
        SaveTemplateButton.IsEnabled = TemplateChanged;
        TemplateState.Text = TemplateChanged ? "Not saved yet" : "Saved";
    }

    void Template_Focus(object sender, KeyboardFocusChangedEventArgs e) => _lastBox = (TextBox)sender;
    void SaveTemplate_Click(object sender, RoutedEventArgs e) => StoreTemplate();

    void AddLanguage_Click(object sender, RoutedEventArgs e)
    {
        if (!KeepOrSaveTemplate()) return;
        if (PromptWindow.Ask(Owner, "Add a language", "Language, written like in the Language column (such as Japanese)", "") is not string language) return;
        var missing = Enum.GetValues<TemplateKind>().Where(k => !_templates.Any(t => t.Kind == k && t.Language.Equals(language, StringComparison.OrdinalIgnoreCase))).ToList();
        if (missing.Count == 0) { _app.Status = $"{language} already has all three templates."; return; }
        // Starts as a copy of the English text, to be translated.
        var added = missing.Select(k => new EmailTemplate
        {
            GameId = _app.Game!.Id, Kind = k, Language = language, Subject = EmailComposer.Pick(_templates, k, "English")?.Subject ?? "", Body = EmailComposer.Pick(_templates, k, "English")?.Body ?? "",
        }).ToList();
        _app.Db.InTransaction(() => { foreach (var t in added) _app.Db.Save(t); });
        LoadTemplates(added[0].Id);
        _app.Status = $"Added {language} as a copy of the English text. Translate it before you use it.";
    }

    void DeleteTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTemplate is not EmailTemplate t) return;
        if (MessageBox.Show(Owner, $"Delete the template \"{new TemplateItem(t).Label}\"?", "Templates", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        _app.Db.DeleteTemplate(t.Id);
        _editing = null;
        LoadTemplates(null);
    }
}
