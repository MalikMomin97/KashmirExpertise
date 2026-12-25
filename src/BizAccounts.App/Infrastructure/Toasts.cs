using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;

namespace BizAccounts.App.Infrastructure;

/// <summary>A class, not a record: two toasts with the same text must stay distinct.</summary>
public sealed class Toast(string message)
{
    public string Message { get; } = message;
}

/// <summary>Short confirmations shown over the main window. Problems use <see cref="Dialogs"/>, never a toast.</summary>
public static class Toasts
{
    public static ObservableCollection<Toast> Items { get; } = new();

    public static void Show(string message)
    {
        if (Application.Current == null) return;
        var toast = new Toast(message);
        while (Items.Count >= 3) Items.RemoveAt(0);
        Items.Add(toast);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        timer.Tick += (_, _) => { timer.Stop(); Items.Remove(toast); };
        timer.Start();
    }
}
