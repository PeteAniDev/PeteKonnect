using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PeteKonnect.Core;

namespace PeteKonnect.Controls;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

/// <summary>Visible when there is text (or, with Invert, when there isn't).</summary>
public sealed class TextToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value is string { Length: > 0 }) ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>The sheet's chip colors for a rating or status. Parameter "fg" gives the text color.</summary>
public sealed class PillBrushConverter : IValueConverter
{
    static readonly Dictionary<string, (Brush Back, Brush Text)> Colors = new()
    {
        ["High"] = Pair("#D4EDBC", "#11734B"), ["Medium"] = Pair("#FFE5A0", "#473821"), ["Low"] = Pair("#FFC8AA", "#753800"),
        [Labels.Of(ContactStatus.HaventContacted)] = Pair("#E6E6E6", "#3D3D3D"), [Labels.Of(ContactStatus.ReadyToContact)] = Pair("#E6CFF2", "#5A3286"),
        [Labels.Of(ContactStatus.Contacted)] = Pair("#FFE5A0", "#473821"), [Labels.Of(ContactStatus.Reminder)] = Pair("#FFC8AA", "#753800"),
        [Labels.Of(ContactStatus.ExtraReminder)] = Pair("#FFCFC9", "#B10202"), [Labels.Of(ContactStatus.Replied)] = Pair("#BFE1F6", "#0A53A8"),
        [Labels.Of(ContactStatus.Covered)] = Pair("#D4EDBC", "#11734B"), [""] = Pair("#00FFFFFF", "#959DA5"),
    };
    static readonly (Brush Back, Brush Text) Plain = Pair("#EEF1F4", "#24292E");

    static (Brush, Brush) Pair(string back, string text) => (Make(back), Make(text));
    static Brush Make(string color) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); b.Freeze(); return b; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var pair = Colors.GetValueOrDefault(value as string ?? "", Plain);
        return parameter as string == "fg" ? pair.Text : pair.Back;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>A button that opens a list of check boxes. Nothing ticked means "any".</summary>
public sealed class FilterDropdown : ContentControl
{
    readonly ToggleButton _button = new() { Padding = new Thickness(9, 4, 9, 4) };
    readonly StackPanel _items = new() { Margin = new Thickness(4) };
    HashSet<string> _selected = new();

    public string Caption { get; set; } = "";
    /// <summary>Asked each time the list opens.</summary>
    public Func<IEnumerable<string>> Options { get; set; } = () => [];
    /// <summary>Checked = shown, used for choosing columns: the button doesn't light up.</summary>
    public bool IsPlainList { get; set; }
    public event Action? Changed;

    public HashSet<string> Selected { get => _selected; set { _selected = value; UpdateText(); } }

    public FilterDropdown()
    {
        Focusable = false;
        _button.SetResourceReference(StyleProperty, "DefaultButton");
        var box = new Border { Child = new ScrollViewer { Content = _items, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, MinWidth = 150 };
        box.SetResourceReference(StyleProperty, "PopupBorder");
        var popup = new Popup { Child = box, PlacementTarget = _button, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        popup.SetBinding(Popup.IsOpenProperty, new Binding("IsChecked") { Source = _button, Mode = BindingMode.TwoWay });
        popup.Opened += (_, _) => { _button.IsHitTestVisible = false; Fill(); };
        popup.Closed += (_, _) => _button.IsHitTestVisible = true;
        var grid = new Grid();
        grid.Children.Add(_button);
        grid.Children.Add(popup);
        Content = grid;
        Loaded += (_, _) => UpdateText();
    }

    void Fill()
    {
        _items.Children.Clear();
        // A ticked value that no row has any more stays in the list, so it can be unticked.
        foreach (var option in Options().Concat(IsPlainList ? [] : _selected).Distinct().ToList())
        {
            var check = new CheckBox { Content = new TextBlock { Text = option }, IsChecked = _selected.Contains(option), Margin = new Thickness(6, 5, 14, 5) };
            check.Click += (_, _) =>
            {
                if (check.IsChecked == true) _selected.Add(option); else _selected.Remove(option);
                UpdateText();
                Changed?.Invoke();
            };
            _items.Children.Add(check);
        }
        if (_items.Children.Count == 0) _items.Children.Add(new TextBlock { Text = "Nothing to choose yet", Margin = new Thickness(6), Opacity = 0.6 });
    }

    void UpdateText()
    {
        bool active = !IsPlainList && _selected.Count > 0;
        var value = !active ? "" : _selected.Count == 1 ? $": {_selected.First()}" : $": {_selected.Count}";
        _button.Content = new TextBlock { Text = Caption + value + "  ▾" };
        _button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        _button.SetResourceReference(Control.ForegroundProperty, active ? "AccentBrush" : "TextBrush");
    }
}

/// <summary>The app icon: an envelope on the sheet's green. Drawn in code, so the window and the .ico (<c>--export-icon</c>) match.</summary>
public static class AppIcon
{
    public static BitmapSource Render(int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 256.0, size / 256.0));
            bool small = size <= 32;
            double inset = small ? 0 : 8, line = small ? 24 : 15;
            var back = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#4C9A78"), (Color)ColorConverter.ConvertFromString("#2B5A47"), new Point(0, 0), new Point(1, 1));
            dc.DrawRoundedRectangle(back, null, new Rect(inset, inset, 256 - 2 * inset, 256 - 2 * inset), 58, 58);
            var pen = new Pen(Brushes.White, line) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawRoundedRectangle(null, pen, new Rect(50, 78, 156, 112), 14, 14);
            dc.DrawGeometry(null, pen, Geometry.Parse("M56,88 L128,142 L200,88"));
            dc.DrawEllipse((Brush)new BrushConverter().ConvertFromString("#FFE5A0")!, new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2F634E")), small ? 14 : 10), new Point(200, 74), small ? 38 : 30, small ? 38 : 30);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Writes a Windows .ico with PNG images from 16 to 256 px.</summary>
    public static void SaveIco(string path)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        var images = sizes.Select(size =>
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(Render(size)));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            return ms.ToArray();
        }).ToList();
        using var w = new BinaryWriter(File.Create(path));
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            byte side = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
            w.Write(side); w.Write(side); w.Write((short)0); w.Write((short)1); w.Write((short)32);
            w.Write(images[i].Length); w.Write(offset);
            offset += images[i].Length;
        }
        foreach (var image in images) w.Write(image);
    }
}
