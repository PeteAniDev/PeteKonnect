using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PeteKonnect.Controls;

/// <summary>
/// A GitHub Desktop style toolbar button (caption + value) that opens a popup.
/// Lookless: the template lives in Themes/Theme.xaml, so the popup content may contain named elements.
/// </summary>
public class ToolbarDropdown : Control
{
    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(
        nameof(Caption), typeof(string), typeof(ToolbarDropdown), new PropertyMetadata(""));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(ToolbarDropdown), new PropertyMetadata(""));

    public static readonly DependencyProperty IconGlyphProperty = DependencyProperty.Register(
        nameof(IconGlyph), typeof(string), typeof(ToolbarDropdown), new PropertyMetadata(null));

    public static readonly DependencyProperty IconGeometryProperty = DependencyProperty.Register(
        nameof(IconGeometry), typeof(Geometry), typeof(ToolbarDropdown), new PropertyMetadata(null));

    public static readonly DependencyProperty PopupContentProperty = DependencyProperty.Register(
        nameof(PopupContent), typeof(object), typeof(ToolbarDropdown), new PropertyMetadata(null));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(ToolbarDropdown),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty PopupWidthProperty = DependencyProperty.Register(
        nameof(PopupWidth), typeof(double), typeof(ToolbarDropdown), new PropertyMetadata(320.0));

    Popup? _popup;

    public event EventHandler? Opened;

    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? IconGlyph { get => (string?)GetValue(IconGlyphProperty); set => SetValue(IconGlyphProperty, value); }
    public Geometry? IconGeometry { get => (Geometry?)GetValue(IconGeometryProperty); set => SetValue(IconGeometryProperty, value); }
    public object? PopupContent { get => GetValue(PopupContentProperty); set => SetValue(PopupContentProperty, value); }
    public bool IsOpen { get => (bool)GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
    public double PopupWidth { get => (double)GetValue(PopupWidthProperty); set => SetValue(PopupWidthProperty, value); }

    public override void OnApplyTemplate()
    {
        if (_popup is not null) _popup.Opened -= OnPopupOpened;
        base.OnApplyTemplate();
        _popup = GetTemplateChild("PART_Popup") as Popup;
        if (_popup is not null) _popup.Opened += OnPopupOpened;
    }

    void OnPopupOpened(object? sender, EventArgs e) => Opened?.Invoke(this, EventArgs.Empty);
}
