using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace PeteKonnect.Services;

/// <summary><c>--embed=HWND</c>: the main window opens inside another program's window, as a tab of PeteKToolkit.</summary>
public static class Embedding
{
    const int Style = -16, Child = 0x40000000, ClipSiblings = 0x04000000;
    const int Frame = unchecked((int)0x80000000) | 0x00CF0000; // popup, caption, sizing border, system menu, minimize and maximize

    [StructLayout(LayoutKind.Sequential)] struct Area { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(nint window, int index, int value);
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetParent(nint window, nint parent);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint window, out Area area);
    [DllImport("user32.dll")] static extern bool MoveWindow(nint window, int x, int y, int width, int height, bool repaint);
    [DllImport("user32.dll")] static extern bool EnableWindow(nint window, bool enable);

    /// <summary>The window to open in, or 0. One argument with "=", so that older builds ignore it.</summary>
    public static nint ParentFrom(string[] args) =>
        args.FirstOrDefault(a => a.StartsWith("--embed=", StringComparison.Ordinal)) is string arg && long.TryParse(arg["--embed=".Length..], out var window) ? (nint)window : 0;

    /// <summary>Call this before the window is shown, instead of placing it.</summary>
    public static void Attach(Window window, nint parent)
    {
        WindowChrome.SetWindowChrome(window, null);
        (window.WindowStyle, window.ResizeMode, window.ShowActivated) = (WindowStyle.None, ResizeMode.NoResize, false);
        (window.MinWidth, window.MinHeight) = (0, 0);
        nint handle = 0;
        window.SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(window).Handle;
            SetWindowLongW(handle, Style, GetWindowLongW(handle, Style) & ~Frame | Child | ClipSiblings);
            // The tab is gone already: don't stay behind as a window without a frame.
            if (SetParent(handle, parent) == 0) { Application.Current.Shutdown(); return; }
            GetClientRect(parent, out var area);
            MoveWindow(handle, 0, 0, area.Right, area.Bottom, true);
        };
        window.Loaded += (_, _) => HideCaptionButtons(window);
        // WPF only blocks top-level windows while a dialog is open.
        ComponentDispatcher.EnterThreadModal += (_, _) => EnableWindow(handle, false);
        ComponentDispatcher.LeaveThreadModal += (_, _) => EnableWindow(handle, true);
    }

    /// <summary>Minimize, maximize and close belong to the window around it.</summary>
    static void HideCaptionButtons(Window window)
    {
        object[] styles = [window.FindResource("CaptionButton"), window.FindResource("CloseCaptionButton")];
        void Walk(DependencyObject at)
        {
            if (at is Button button && styles.Contains(button.Style)) { button.Visibility = Visibility.Collapsed; return; }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Walk(VisualTreeHelper.GetChild(at, i));
        }
        Walk(window);
    }
}
