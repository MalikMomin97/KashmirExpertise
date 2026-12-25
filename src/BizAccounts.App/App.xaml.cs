using System.IO;
using System.Windows;
using System.Windows.Threading;
using BizAccounts.App.Infrastructure;
using BizAccounts.App.ViewModels;
using BizAccounts.Data;
using BizAccounts.Domain;
using BizAccounts.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace BizAccounts.App;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;
    /// <summary>True when BIZACCOUNTS_HOME points the app at another folder (tests, a second business).</summary>
    public static bool UsesCustomFolder { get; private set; }
    /// <summary>Old and new versions use the same name, so they exclude each other.</summary>
    public const string SingleInstanceName = @"Local\BizAccounts.SingleInstance";
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        // Started by the Windows scheduled task: back up quietly and exit, without a window.
        // The running app (if open) is not disturbed: SQLite's backup API copies a consistent snapshot.
        if (e.Args.Contains(BackupScheduler.Argument))
        {
            Shutdown(RunDailyBackup());
            return;
        }

        // Single computer / single active user (A-05): prevent two copies writing the same file.
        _single = new Mutex(true, SingleInstanceName, out var first);
        if (!first)
        {
            MessageBox.Show($"{AppInfo.Name} is already running.", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        // BIZACCOUNTS_HOME lets a tester or second business use a separate data folder.
        var custom = Environment.GetEnvironmentVariable("BIZACCOUNTS_HOME") is { Length: > 0 } h ? h : null;
        UsesCustomFolder = custom != null;
        if (custom == null) Db.MoveLegacyFolder();   // safe here: the single-instance lock is held
        var home = custom ?? Db.DefaultDataFolder;
        var dataFolder = Path.Combine(home, "Data");
        Directory.CreateDirectory(dataFolder);
        var dbPath = Path.Combine(dataFolder, "business.db");

        if (!EnsureHealthy(dbPath)) { Shutdown(); return; }

        var db = new Db(dbPath);
        try
        {
            DbInitializer.Initialize(db, DateOnly.FromDateTime(DateTime.Today));
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            MessageBox.Show("The database could not be prepared. Your data has not been changed.\n\n" + ex.Message,
                AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        Services = BuildServices(db);
        Money.Symbol = Services.GetRequiredService<MasterDataService>().GetProfile().CurrencySymbol;

        Controls.Ui.RegisterWheelPassThrough();

        var main = new MainWindow { DataContext = Services.GetRequiredService<MainViewModel>() };
        main.Closing += OnMainClosing;
        MainWindow = main;
        main.Show();

        // Entries made by an AI agent (MCP server) show up without switching pages.
        var watcher = new ChangeWatcher(dbPath, TimeSpan.FromSeconds(2));
        watcher.Changed += () => (main.DataContext as MainViewModel)?.OnBooksChangedElsewhere();

        // A test or second-business folder (BIZACCOUNTS_HOME) never changes the Windows task, which backs up the default books.
        if (custom == null) _ = Task.Run(KeepMorningBackupReady);

        // Updates: installed copies only, and never for a test folder unless a test release feed is set.
        var updater = Services.GetRequiredService<AppUpdater>();
        if (updater.IsInstalled && (custom == null || updater.UsesTestFeed))
        {
            // First check a few seconds after opening, then every 6 hours while the app stays open.
            var next = DateTime.UtcNow.AddSeconds(5);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += (_, _) =>
            {
                timer.Interval = TimeSpan.FromMinutes(1);
                if (DateTime.UtcNow < next) return;
                next = DateTime.UtcNow.AddHours(6);
                if (Services.GetRequiredService<SettingsService>().AutoUpdateCheck) _ = updater.CheckAsync(quiet: true);
            };
            timer.Start();
        }
    }

    /// <summary>Keeps the scheduled task pointing at this exe, and makes today's backup now if the morning one was missed.</summary>
    private static void KeepMorningBackupReady()
    {
        try
        {
            var settings = Services.GetRequiredService<SettingsService>();
            ApplyMorningBackupSetting(settings.DailyBackupEnabled);
            if (settings.DailyBackupEnabled && DateTime.Now.TimeOfDay >= BackupScheduler.At.ToTimeSpan())
                Services.GetRequiredService<BackupService>().DailyBackup();
        }
        catch (Exception ex) { Log.Error(ex); }
    }

    /// <summary>Creates or removes the Windows task for the morning backup.</summary>
    public static void ApplyMorningBackupSetting(bool enabled)
    {
        if (enabled && Environment.ProcessPath is { } exe) BackupScheduler.Register(exe);
        else if (!enabled) BackupScheduler.Unregister();
    }

    /// <summary>Headless run from the scheduled task. Returns the process exit code (0 = done or not needed).</summary>
    private static int RunDailyBackup()
    {
        try
        {
            var home = Environment.GetEnvironmentVariable("BIZACCOUNTS_HOME") is { Length: > 0 } h ? h : Db.DefaultDataFolder;
            var dbPath = Path.Combine(home, "Data", "business.db");
            if (!File.Exists(dbPath) || DbInitializer.CheckHealth(dbPath) != null) return 1;
            var db = new Db(dbPath);
            var settings = new SettingsService(db);
            if (!settings.DailyBackupEnabled) return 0;
            new BackupService(db, new SystemClock(), settings).DailyBackup();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return 2;
        }
        finally { SqliteConnection.ClearAllPools(); }
    }

    private static IServiceProvider BuildServices(Db db)
    {
        var s = new ServiceCollection();
        s.AddSingleton(db);
        s.AddSingleton<IClock, SystemClock>();
        s.AddSingleton<SettingsService>();
        s.AddSingleton<MasterDataService>();
        s.AddSingleton<PostingService>();
        s.AddSingleton<BalanceService>();
        s.AddSingleton<QueryService>();
        s.AddSingleton<ClosingService>();
        s.AddSingleton<DashboardService>();
        s.AddSingleton<ReportService>();
        s.AddSingleton<BackupService>();
        s.AddSingleton<AppUpdater>();

        s.AddSingleton<MainViewModel>();
        s.AddSingleton<DashboardViewModel>();
        s.AddSingleton<SalesViewModel>();
        s.AddSingleton<MoneyOutViewModel>();
        s.AddSingleton<CreditorsViewModel>();
        s.AddSingleton<CashBankViewModel>();
        s.AddSingleton<SpecialRegisterViewModel>();
        s.AddSingleton<ClosingViewModel>();
        s.AddSingleton<TransactionsViewModel>();
        s.AddSingleton<ReportsViewModel>();
        s.AddSingleton<SettingsViewModel>();
        return s.BuildServiceProvider();
    }

    /// <summary>Detects an unreadable/corrupt database and offers recovery without overwriting it (NFR-015).</summary>
    private static bool EnsureHealthy(string dbPath)
    {
        var problem = DbInitializer.CheckHealth(dbPath);
        if (problem == null) return true;

        var answer = MessageBox.Show(
            $"{AppInfo.Name} cannot safely open its database.\n\n" + problem +
            "\n\nThe damaged file will be kept unchanged (renamed aside) so nothing is lost.\n\n" +
            "Yes — restore from a backup file now\nNo — exit without changing anything",
            "Database problem", MessageBoxButton.YesNo, MessageBoxImage.Error);
        if (answer != MessageBoxResult.Yes) return false;

        var backupDir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(dbPath)!, "..", "Backups"));
        var file = Dialogs.OpenFile("Choose a backup to restore", "Database backup (*.db)|*.db", backupDir);
        if (file == null) return false;
        var err = BackupService.Validate(file);
        if (err != null)
        {
            MessageBox.Show("That backup cannot be used: " + err, "Restore", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        SqliteConnection.ClearAllPools();
        var aside = dbPath + $".damaged_{DateTime.Now:yyyyMMdd_HHmmss}";
        File.Move(dbPath, aside);
        File.Copy(file, dbPath);
        MessageBox.Show($"Backup restored.\nThe damaged file was kept as:\n{aside}", "Restore",
            MessageBoxButton.OK, MessageBoxImage.Information);
        return DbInitializer.CheckHealth(dbPath) == null;
    }

    private void OnMainClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var settings = Services.GetRequiredService<SettingsService>();
        if (!settings.AutoBackupOnExit) return;
        try
        {
            Services.GetRequiredService<BackupService>().AutoBackup();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            var exit = MessageBox.Show("The automatic backup on exit FAILED:\n" + ex.Message + "\n\nExit anyway?",
                "Backup failed", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (exit != MessageBoxResult.Yes) e.Cancel = true;
        }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception);
        var msg = e.Exception is SqliteException { SqliteErrorCode: 5 or 6 }
            ? "The database is busy. Please try again in a moment."
            : "An unexpected error occurred. Nothing was saved for the last action.\n\n" + e.Exception.Message;
        MessageBox.Show(msg, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SqliteConnection.ClearAllPools();
        _single?.Dispose();
        base.OnExit(e);
    }
}
