using System.Diagnostics;
using System.IO;
using System.Net.Http;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Velopack;
using Velopack.Sources;

namespace BizAccounts.App.Infrastructure;

/// <summary>Finds, downloads and applies new versions published as GitHub releases (Velopack). Only an installed copy
/// (from KashmirExpertise-Setup.exe) can update itself; a copy run from a loose exe or from the build folder says so
/// and does nothing. The internet is used for this check only.</summary>
public sealed partial class AppUpdater : ObservableObject
{
    public const string RepoUrl = "https://github.com/MalikMomin97/KashmirExpertise";
    public const string ReleasesUrl = RepoUrl + "/releases";
    /// <summary>Points the updater at a release folder or web address instead of GitHub (for testing a release).</summary>
    public const string FeedVariable = "KE_UPDATE_FEED";
    public const string McpProcessName = "KashmirExpertise.Mcp";

    private readonly UpdateManager? _manager;
    private readonly BackupService _backup;
    private VelopackAsset? _ready;
    private Task? _running;

    public AppUpdater(BackupService backup)
    {
        _backup = backup;
        try
        {
            var feed = Environment.GetEnvironmentVariable(FeedVariable);
            IUpdateSource source = string.IsNullOrWhiteSpace(feed) ? new GithubSource(RepoUrl, null, false)
                : feed.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? new SimpleWebSource(feed)
                : new SimpleFileSource(new DirectoryInfo(feed));
            UsesTestFeed = !string.IsNullOrWhiteSpace(feed);
            var m = new UpdateManager(source);
            if (m.IsInstalled)
            {
                _manager = m;
                _ready = m.UpdatePendingRestart;
                if (_ready != null) ReadyVersion = _ready.Version.ToString();
            }
        }
        catch (Exception ex) { Log.Error(ex); }
        Status = IsInstalled ? null : "Automatic updates work in the installed app (KashmirExpertise-Setup.exe from the releases page).";
    }

    public bool IsInstalled => _manager != null;
    public bool UsesTestFeed { get; }
    public string Version => _manager?.CurrentVersion?.ToString()
                             ?? typeof(AppUpdater).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>Set once a new version is downloaded and waiting for a restart.</summary>
    [ObservableProperty] public partial string? ReadyVersion { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string? Status { get; set; }
    /// <summary>The banner was closed with "Later"; it returns on the next start.</summary>
    [ObservableProperty] public partial bool BannerDismissed { get; set; }

    public bool ShowBanner => ReadyVersion != null && !BannerDismissed;
    partial void OnReadyVersionChanged(string? value) => OnPropertyChanged(nameof(ShowBanner));
    partial void OnBannerDismissedChanged(bool value) => OnPropertyChanged(nameof(ShowBanner));

    /// <summary>Looks for a new version and downloads it. Quiet checks (at start) leave no message when offline.</summary>
    public Task CheckAsync(bool quiet) => _running is { IsCompleted: false } ? _running : _running = Check(quiet);

    private async Task Check(bool quiet)
    {
        if (_manager == null) return;
        if (_ready != null) { Status = $"Version {ReadyVersion} is ready. Restart the app to use it."; return; }
        IsBusy = true;
        try
        {
            if (!quiet) Status = "Checking for updates…";
            var info = await _manager.CheckForUpdatesAsync();
            if (info == null)
            {
                Status = $"You have the latest version ({Version}). Checked {DateTime.Now:h:mm tt}.";
                return;
            }
            var v = info.TargetFullRelease.Version.ToString();
            Status = $"Downloading version {v}…";
            await _manager.DownloadUpdatesAsync(info, p => Status = $"Downloading version {v}… {p}%");
            // A backup now covers the "Later" path, where the update is applied when the app next opens.
            try { _backup.PreUpdateBackup(); } catch (Exception ex) { Log.Error(ex); }
            _ready = info.TargetFullRelease;
            ReadyVersion = v;
            Status = $"Version {v} is ready. Restart the app to use it.";
        }
        catch (Exception ex)
        {
            if (ex is not HttpRequestException and not TaskCanceledException) Log.Error(ex);
            Status = quiet ? null : "Could not check for updates. Is the internet connected? Your books are not affected.";
        }
        finally { IsBusy = false; }
    }

    /// <summary>OpenCode keeps KashmirExpertise.Mcp.exe running; Windows will not replace a running file.</summary>
    public static bool OpenCodeIsConnected()
    {
        var root = AppContext.BaseDirectory;
        foreach (var p in Process.GetProcessesByName(McpProcessName))
        {
            using (p)
            {
                try
                {
                    if (p.MainModule?.FileName is { } f && f.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { return true; }   // can't tell where it runs from: play safe
            }
        }
        return false;
    }

    /// <summary>Backs up the books, then closes the app, applies the update and opens the new version.
    /// Returns false (nothing done) if there is nothing to apply or the user should close OpenCode first.</summary>
    public bool RestartToUpdate()
    {
        if (_manager == null || _ready == null) return false;
        if (OpenCodeIsConnected())
        {
            Dialogs.Info("OpenCode is connected to KashmirExpertise right now, so the update can't replace its files.\n\n" +
                         "Close OpenCode (type /exit or close its window), then click Restart to update again.", "Close OpenCode first");
            return false;
        }
        _backup.PreUpdateBackup();
        _manager.ApplyUpdatesAndRestart(_ready);
        return true;
    }

    /// <summary>Called by Velopack while uninstalling: removes the morning backup task if it belongs to this install.
    /// The books (in the separate data folder) are never touched.</summary>
    public static void OnUninstall()
    {
        try
        {
            var root = Directory.GetParent(AppContext.BaseDirectory.TrimEnd('\\'))?.FullName;
            if (root != null) BackupScheduler.UnregisterIfInside(root);
        }
        catch (Exception ex) { Log.Error(ex); }
    }
}
