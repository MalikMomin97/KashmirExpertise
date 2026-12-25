using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BizAccounts.Domain;

namespace BizAccounts.App.Infrastructure;

/// <summary>App-styled message, confirm and prompt dialogs, plus file pickers, so view models stay testable and consistent.</summary>
public static class Dialogs
{
    private static Window? Owner => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                                    ?? Application.Current?.MainWindow;

    public static void Info(string message, string title = AppInfo.Name) =>
        Show(message, title, "\uE946", "Info", "InfoSoft", "OK", null);

    public static void Error(string message, string title = "Please check") =>
        Show(message, title, "\uE7BA", "Bad", "BadSoft", "OK", null);

    public static bool Confirm(string message, string title = "Please confirm") =>
        Show(message, title, "\uE9CE", "AccentText", "AccentSoft", "Yes", "No");

    /// <summary>For actions that replace or cancel data: red button that names the action.</summary>
    public static bool ConfirmDanger(string message, string title, string accept) =>
        Show(message, title, "\uE7BA", "Bad", "BadSoft", accept, "Cancel", danger: true);

    /// <summary>Simple single-line text prompt. Returns null when cancelled.</summary>
    public static string? Prompt(string message, string title, string initial = "", string? danger = null)
    {
        var box = new TextBox { Text = initial, Margin = new Thickness(0, 10, 0, 0) };
        var ok = danger == null
            ? Show(message, title, "\uE70F", "AccentText", "AccentSoft", "OK", "Cancel", box)
            : Show(message, title, "\uE7BA", "Bad", "BadSoft", danger, "Cancel", box, danger: true);
        return ok ? box.Text : null;
    }

    private static object Res(string key) => Application.Current.FindResource(key);

    /// <summary>Themed modal dialog. Enter accepts; Esc or closing the window declines.</summary>
    private static bool Show(string message, string title, string icon, string iconBrush, string iconBack,
        string accept, string? decline, TextBox? input = null, bool danger = false)
    {
        var badge = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = (Brush)Res(iconBack),
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 16, 0),
            Child = new TextBlock
            {
                Text = icon, Style = (Style)Res("Icon"), FontSize = 18, Foreground = (Brush)Res(iconBrush),
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, Style = (Style)Res("H2"), FontSize = 17, Margin = new Thickness(0, 0, 0, 6) });
        text.Children.Add(new ScrollViewer
        {
            MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Res("Muted"), LineHeight = 20 }
        });
        if (input != null) text.Children.Add(input);

        var body = new DockPanel { Margin = new Thickness(24, 22, 24, 20) };
        DockPanel.SetDock(badge, Dock.Left);
        body.Children.Add(badge);
        body.Children.Add(text);

        var ok = new Button { Content = accept, Style = (Style)Res(danger ? "DangerSolid" : "Primary"), IsDefault = true, IsCancel = decline == null, MinWidth = 92, Margin = new Thickness(0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (decline != null) buttons.Children.Add(new Button { Content = decline, IsCancel = true, MinWidth = 92 });
        buttons.Children.Add(ok);
        var footer = new Border { Background = (Brush)Res("PageBg"), Padding = new Thickness(24, 14, 24, 14), Child = buttons };

        var root = new StackPanel();
        root.Children.Add(body);
        root.Children.Add(footer);
        var owner = Owner is { IsLoaded: true } o ? o : null;
        var w = new Window
        {
            Title = title, Content = root, Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            Background = (Brush)Res("CardBg"), FontFamily = (FontFamily)Res("UiFont"), FontSize = 13, Foreground = (Brush)Res("Text"),
            UseLayoutRounding = true, ShowInTaskbar = owner == null, Owner = owner,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        ThemeManager.Attach(w);
        ok.Click += (_, _) => w.DialogResult = true;
        w.Loaded += (_, _) =>
        {
            if (input == null) { ok.Focus(); return; }
            input.Focus();
            input.SelectAll();
        };
        return w.ShowDialog() == true;
    }

    public static string? PickFolder(string title, string? initial = null)
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (initial != null && Directory.Exists(initial)) d.InitialDirectory = initial;
        return d.ShowDialog(Owner) == true ? d.FolderName : null;
    }

    public static string? OpenFile(string title, string filter, string? initialDir = null)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter };
        if (initialDir != null && Directory.Exists(initialDir)) d.InitialDirectory = initialDir;
        return d.ShowDialog(Owner) == true ? d.FileName : null;
    }

    public static string? SaveFile(string title, string filter, string fileName)
    {
        var d = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = fileName };
        return d.ShowDialog(Owner) == true ? d.FileName : null;
    }
}
