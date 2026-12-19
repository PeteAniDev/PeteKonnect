using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PeteKonnect.Controls;
using PeteKonnect.Services;

namespace PeteKonnect;

public partial class App : Application
{
    StartupOptions _options = new();
    Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _options = StartupOptions.Parse(e.Args);
        if (_options.ExportIcon is string icon) { AppIcon.SaveIco(icon); Shutdown(); return; }
        DispatcherUnhandledException += OnUnhandledException;

        KeepWheelFromChangingValues();

        bool snapshot = _options.Snapshot is not null;
        if (!snapshot)
        {
            // Two windows on one database would show each other's old data.
            var name = "PeteKonnect-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(_options.DataFolder.ToUpperInvariant())))[..16];
            _single = new Mutex(true, name, out bool first);
            if (!first) { MessageBox.Show("PeteKonnect is already open.", "PeteKonnect"); Shutdown(); return; }
        }
        try
        {
            var app = new AppState(_options.DataFolder, persistSettings: !snapshot);
            if (!snapshot) app.Db.Backup(Path.Combine(_options.DataFolder, "backups"), DateTime.Now);
            MainWindow = new MainWindow(app, _options);
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            if (snapshot) { File.WriteAllText(_options.Snapshot + ".error.txt", ex.ToString()); Shutdown(1); return; }
            MessageBox.Show($"PeteKonnect couldn't start: {ex.Message}\n\nYour data and its backups are in {_options.DataFolder}.", "PeteKonnect", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>Scrolling over a closed drop-down scrolls the page. By default it would change the value without asking.</summary>
    static void KeepWheelFromChangingValues() =>
        EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler((s, wheel) =>
        {
            if (s is not ComboBox { IsDropDownOpen: false } box || VisualTreeHelper.GetParent(box) is not UIElement parent) return;
            wheel.Handled = true;
            parent.RaiseEvent(new MouseWheelEventArgs(wheel.MouseDevice, wheel.Timestamp, wheel.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = box });
        }));

    void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (_options.Snapshot is not null) { File.WriteAllText(_options.Snapshot + ".error.txt", e.Exception.ToString()); Shutdown(1); return; }
        MessageBox.Show(e.Exception.Message, "PeteKonnect", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
