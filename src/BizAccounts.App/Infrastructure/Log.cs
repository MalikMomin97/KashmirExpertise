using System.IO;
using BizAccounts.Data;

namespace BizAccounts.App.Infrastructure;

/// <summary>Local error log. Records exception types and stack traces only — no transaction data (SRS 11.1).</summary>
public static class Log
{
    private static string Folder => Path.Combine(Db.DefaultDataFolder, "Logs");

    public static void Error(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.AppendAllText(Path.Combine(Folder, $"errors_{DateTime.Now:yyyyMM}.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex.GetType().FullName}{Environment.NewLine}{ex.StackTrace}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* logging must never crash the app */ }
    }
}
