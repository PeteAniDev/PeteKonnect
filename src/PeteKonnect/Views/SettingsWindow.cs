using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using PeteKonnect.Core.Find;
using PeteKonnect.Services;

namespace PeteKonnect.Views;

public sealed class SettingsWindow : Window
{
    readonly AppState _app;
    readonly TextBox _name, _days, _twitchId, _highViews, _mediumViews, _highFollowers, _mediumFollowers;
    readonly PasswordBox _youTube, _twitchSecret;
    readonly ComboBox _model;
    readonly TextBlock _youTubeResult = Ui.Hint("", 4), _twitchResult = Ui.Hint("", 4), _message = Ui.Hint("", 10);

    static readonly (string Value, string Label)[] Models = [("sonnet", "Sonnet (recommended)"), ("opus", "Opus (strongest, uses more of your plan)"), ("haiku", "Haiku (fastest)"), ("", "Claude Code's default")];

    public SettingsWindow(AppState app)
    {
        _app = app;
        var s = app.Settings;
        Ui.Styled(this, "Dialog");
        (Title, Width, SizeToContent) = ("Settings", 620, SizeToContent.Height);

        static TextBox Box(string text, double width = double.NaN) => Ui.Styled(new TextBox { Text = text, Width = width, HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left }, "InputBox");
        static PasswordBox Secret(string text) => new() { Password = text, Padding = new Thickness(4, 3, 4, 3), BorderBrush = System.Windows.Media.Brushes.LightGray };
        (_name, _days, _twitchId) = (Box(s.MyName), Box(s.FollowUpDays.ToString(), 60), Box(s.TwitchClientId));
        (_youTube, _twitchSecret) = (Secret(s.YouTubeApiKey), Secret(s.TwitchClientSecret));
        (_highViews, _mediumViews) = (Box(s.Audience.HighViews.ToString("N0"), 90), Box(s.Audience.MediumViews.ToString("N0"), 90));
        (_highFollowers, _mediumFollowers) = (Box(s.Audience.HighFollowers.ToString("N0"), 90), Box(s.Audience.MediumFollowers.ToString("N0"), 90));
        _model = new ComboBox { ItemsSource = Models.Select(m => m.Label).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(Models, m => m.Value == s.AiModel)), Width = 260, HorizontalAlignment = HorizontalAlignment.Left };

        var save = Ui.Button("Save", Save_Click, primary: true);
        var cancel = Ui.Button("Cancel", (_, _) => { });
        cancel.IsCancel = true;

        var twitch = new Grid { ColumnDefinitions = { new(), new() { Width = new GridLength(10) }, new() } };
        Grid.SetColumn(_twitchSecret, 2);
        twitch.Children.Add(_twitchId);
        twitch.Children.Add(_twitchSecret);

        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Children =
            {
                Ui.Label("Your name, for emails", 0), _name,
                Ui.Label("Days until the follow-up date"), Ui.Hint("Set when you mark a first email or reminder as sent. 0 turns it off."), _days,
                Ui.Label("YouTube API key (optional)"), Ui.Hint("Find works without accounts. With them, it can search YouTube and Twitch for real follower and view counts, and the List can update its numbers."),
                Link("Free: create a project, enable \"YouTube Data API v3\", then make an API key under Credentials. ", "Open Google Cloud", "https://console.cloud.google.com/apis/library/youtube.googleapis.com"),
                Row(_youTube, Ui.Button("Check", CheckYouTube_Click)), _youTubeResult,
                Ui.Label("Twitch app (optional): client ID and secret"),
                Link("Free: register an app with any name and the redirect address https://localhost. ", "Open the Twitch console", "https://dev.twitch.tv/console/apps"),
                Row(twitch, Ui.Button("Check", CheckTwitch_Click)), _twitchResult,
                Ui.Label("AI model"), _model,
                Ui.Label("Audience cutoffs"), Ui.Hint("For real numbers from your accounts. YouTube goes by average views of the 10 latest videos, Twitch by followers."),
                Cutoffs("Average views", _highViews, _mediumViews), Cutoffs("Followers", _highFollowers, _mediumFollowers),
                _message, Ui.Buttons(save, cancel),
            },
        };
    }

    static DockPanel Row(UIElement box, Button button) { DockPanel.SetDock(button, Dock.Right); return new DockPanel { Children = { button, box } }; }

    static StackPanel Cutoffs(string label, TextBox high, TextBox medium)
    {
        static TextBlock Text(string t, double width = double.NaN) => new() { Text = t, Width = width, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        high.Margin = new Thickness(0, 0, 16, 0);
        return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { Text(label, 90), Text("High from"), high, Text("Medium from"), medium } };
    }

    static TextBlock Link(string text, string link, string address)
    {
        var hyperlink = new Hyperlink(new Run(link));
        hyperlink.Click += (_, _) => AppState.OpenWeb(address);
        var block = Ui.Hint("");
        block.Inlines.Add(new Run(text));
        block.Inlines.Add(hyperlink);
        return block;
    }

    async void CheckYouTube_Click(object sender, RoutedEventArgs e) => await CheckAsync((Button)sender, _youTubeResult, _youTube.Password.Trim().Length > 0, async http =>
        await new YouTubeClient(http, _youTube.Password.Trim()).ResolveAsync("https://www.youtube.com/@YouTube", default) is not null);

    async void CheckTwitch_Click(object sender, RoutedEventArgs e) => await CheckAsync((Button)sender, _twitchResult, _twitchId.Text.Trim().Length > 0 && _twitchSecret.Password.Trim().Length > 0, async http =>
        await new TwitchClient(http, _twitchId.Text.Trim(), _twitchSecret.Password.Trim()).ResolveAsync("https://www.twitch.tv/twitch", default) is not null);

    static async Task CheckAsync(Button button, TextBlock result, bool filled, Func<System.Net.Http.HttpClient, Task<bool>> check)
    {
        if (!filled) { result.Text = "Fill it in first."; return; }
        button.IsEnabled = false;
        result.Text = "Checking…";
        try { using var http = Web.ApiClient(); result.Text = await check(http) ? "It works." : "It answered, but without the expected data."; }
        catch (FindException ex) { result.Text = ex.Message; }
        catch (FormatException) { result.Text = "This has characters that can't be in a key. Copy it again."; }
        finally { button.IsEnabled = true; }
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        static bool Number(TextBox box, out long n) => long.TryParse(box.Text.Trim(), System.Globalization.NumberStyles.AllowThousands, null, out n) && n >= 0;
        if (!Number(_days, out var days) || days > 365) { _message.Text = "The follow-up days must be a number from 0 to 365."; return; }
        if (!Number(_highViews, out var hv) || !Number(_mediumViews, out var mv) || !Number(_highFollowers, out var hf) || !Number(_mediumFollowers, out var mf) || hv < mv || hf < mf)
        { _message.Text = "The cutoffs must be whole numbers, with High above Medium."; return; }
        var s = _app.Settings;
        (s.MyName, s.FollowUpDays, s.AiModel) = (_name.Text.Trim(), (int)days, Models[_model.SelectedIndex].Value);
        (s.YouTubeApiKey, s.TwitchClientId, s.TwitchClientSecret) = (_youTube.Password.Trim(), _twitchId.Text.Trim(), _twitchSecret.Password.Trim());
        s.Audience = new() { HighViews = hv, MediumViews = mv, HighFollowers = hf, MediumFollowers = mf };
        _app.SaveSettings();
        DialogResult = true;
    }
}
