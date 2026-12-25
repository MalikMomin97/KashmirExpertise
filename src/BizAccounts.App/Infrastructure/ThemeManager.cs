using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace BizAccounts.App.Infrastructure;

/// <summary>The app has one light palette (Themes/Palette.xaml). This only matches each window's native
/// title bar to it, so the caption blends with the white top bar on Windows 11.</summary>
public static class ThemeManager
{
    /// <summary>Call from a window's constructor.</summary>
    public static void Attach(Window w) => w.SourceInitialized += (_, _) => StyleTitleBar(w);

    private static void StyleTitleBar(Window w)
    {
        var handle = new WindowInteropHelper(w).Handle;
        if (handle == IntPtr.Zero) return;
        var light = 0;
        DwmSetWindowAttribute(handle, 20, ref light, sizeof(int));   // light caption buttons
        var c = ((SolidColorBrush)Application.Current.FindResource("SidebarBg")).Color;
        var colour = c.R | c.G << 8 | c.B << 16;
        DwmSetWindowAttribute(handle, 35, ref colour, sizeof(int));  // caption colour; ignored before Windows 11
        var text = ((SolidColorBrush)Application.Current.FindResource("Text")).Color;
        var textColour = text.R | text.G << 8 | text.B << 16;
        DwmSetWindowAttribute(handle, 36, ref textColour, sizeof(int)); // caption text colour; Windows 11
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
