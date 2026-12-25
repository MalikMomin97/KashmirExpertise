using System.IO;
using BizAccounts.App.Infrastructure;
using BizAccounts.Services;
using Velopack;

namespace BizAccounts.App;

/// <summary>Entry point. Velopack must run first: during install, update and uninstall it starts the exe with its
/// own arguments, runs the matching hook and exits before any window opens.</summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // A downloaded update is applied when the app next opens, but not from the 6 AM background backup, not when
        // another copy is already open, and not while OpenCode runs the connector (its files would be in use).
        var headless = args.Contains(BackupScheduler.Argument);
        var otherCopyOpen = Mutex.TryOpenExisting(App.SingleInstanceName, out var other);
        other?.Dispose();

        try
        {
            VelopackApp.Build()
                .SetAutoApplyOnStartup(!headless && !otherCopyOpen && !AppUpdater.OpenCodeIsConnected())
                .OnBeforeUninstallFastCallback(_ => AppUpdater.OnUninstall())
                .Run();
        }
        catch (Exception ex) { Log.Error(ex); }   // never stop the books from opening because of the updater

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
