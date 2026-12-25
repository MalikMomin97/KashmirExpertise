using System.Diagnostics;
using System.Security;
using System.Text;
using BizAccounts.Domain;

namespace BizAccounts.Services;

/// <summary>Registers a Windows scheduled task that starts the app with <see cref="Argument"/> every morning,
/// so the books are backed up even when the app is closed. The task runs as the signed-in user (no admin rights
/// needed). If the computer is off or nobody is signed in at that time, Windows runs it as soon as it can.</summary>
public static class BackupScheduler
{
    public const string DefaultTaskName = AppInfo.Name + " Daily Backup";
    public const string Argument = "--daily-backup";
    public static readonly TimeOnly At = new(6, 0);

    public static string BuildTaskXml(string exePath, TimeOnly at)
    {
        static string X(string s) => SecurityElement.Escape(s);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>{X(AppInfo.Owner)}</Author>
                <Description>{X($"Backs up the {AppInfo.Name} books every morning. Turn it off in {AppInfo.Name}: Settings, Backup and restore.")}</Description>
              </RegistrationInfo>
              <Triggers>
                <CalendarTrigger>
                  <StartBoundary>2026-01-01T{at:HH\:mm}:00</StartBoundary>
                  <Enabled>true</Enabled>
                  <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
                </CalendarTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT15M</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{X(exePath)}</Command>
                  <Arguments>{Argument}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    /// <summary>Creates or updates the task (safe to call on every start, so it follows the exe if it is moved).</summary>
    public static void Register(string exePath, string taskName = DefaultTaskName)
    {
        var xml = Path.Combine(Path.GetTempPath(), $"{AppInfo.Name}-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(xml, BuildTaskXml(exePath, At), Encoding.Unicode);
            Run("/Create", "/TN", taskName, "/XML", xml, "/F");
        }
        finally
        {
            try { File.Delete(xml); } catch { /* temp file */ }
        }
    }

    public static void Unregister(string taskName = DefaultTaskName)
    {
        if (IsRegistered(taskName)) Run("/Delete", "/TN", taskName, "/F");
    }

    public static bool IsRegistered(string taskName = DefaultTaskName) => Exec("/Query", "/TN", taskName) == 0;

    /// <summary>The exe the task starts, or null when there is no task.</summary>
    public static string? RegisteredExe(string taskName = DefaultTaskName)
    {
        if (Exec(out var xml, "/Query", "/TN", taskName, "/XML") != 0) return null;
        var m = System.Text.RegularExpressions.Regex.Match(xml, "<Command>(.*?)</Command>", System.Text.RegularExpressions.RegexOptions.Singleline);
        return m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value.Trim()) : null;
    }

    /// <summary>Removes the task only if it starts an exe inside <paramref name="folder"/>, so uninstalling one copy
    /// of the app never switches off the morning backup of another copy.</summary>
    public static bool UnregisterIfInside(string folder, string taskName = DefaultTaskName)
    {
        var exe = RegisteredExe(taskName);
        if (exe == null) return false;
        var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        if (!Path.GetFullPath(exe).StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;
        Run("/Delete", "/TN", taskName, "/F");
        return true;
    }

    private static void Run(params string[] args)
    {
        if (Exec(args) != 0) throw new BusinessRuleException("Windows could not set up the morning backup task.");
    }

    private static int Exec(params string[] args) => Exec(out _, args);

    private static int Exec(out string output, params string[] args)
    {
        var psi = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        output = p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit(30_000);
        return p.HasExited ? p.ExitCode : -1;
    }
}
