using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BizAccounts.Data;

/// <summary>Creates short-lived contexts against the local SQLite file.</summary>
public class Db
{
    public string DbPath { get; }
    public string ConnectionString { get; }

    public Db(string dbPath)
    {
        DbPath = dbPath;
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            ForeignKeys = true,      // SRS 8.1: enforce foreign keys on every connection
            DefaultTimeout = 10,     // wait on a busy/locked database rather than failing at once
            Pooling = true
        }.ToString();
    }

    public AppDbContext Create()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(ConnectionString)
            .Options;
        return new AppDbContext(options);
    }

    private static string Root => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Default location: %LOCALAPPDATA%\KashmirExpertise (Data\business.db, Backups, Logs), or the
    /// %LOCALAPPDATA%\BizAccounts folder of earlier versions until <see cref="MoveLegacyFolder"/> has renamed it.
    /// Never moves anything itself, so background work (morning backup, logging) is always safe.</summary>
    public static string DefaultDataFolder => ResolveDataFolder(Root);

    public static string ResolveDataFolder(string root)
    {
        var current = Path.Combine(root, "KashmirExpertise");
        var legacy = Path.Combine(root, "BizAccounts");
        return !Directory.Exists(current) && Directory.Exists(legacy) ? legacy : current;
    }

    /// <summary>Renames the old BizAccounts folder to KashmirExpertise. Call only from the app's normal start,
    /// after the single-instance lock is held, so no copy of the app (old or new) has the books open.
    /// If the rename fails, the old folder simply stays in use.</summary>
    public static void MoveLegacyFolder(string? root = null)
    {
        root ??= Root;
        var current = Path.Combine(root, "KashmirExpertise");
        var legacy = Path.Combine(root, "BizAccounts");
        if (Directory.Exists(current) || !Directory.Exists(legacy)) return;
        try { Directory.Move(legacy, current); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Used only by `dotnet ef` tooling to build migrations.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite("Data Source=design.db").Options);
}
