using BizAccounts.Data;
using Microsoft.Data.Sqlite;
using BizAccounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Services;

public record BackupInfo(string Path, DateTime CreatedAt, long SizeBytes);

/// <summary>Manual / automatic backup, validation and restore (NFR-011..NFR-015).</summary>
public class BackupService(Db db, IClock clock, SettingsService settings)
{
    /// <summary>Sibling of the Data folder, e.g. %LOCALAPPDATA%\BizAccounts\Backups.</summary>
    public string BackupFolder =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(db.DbPath))!, "..", "Backups"));

    /// <summary>Creates a consistent copy using SQLite's online backup API, then verifies it.
    /// Throws if the backup could not be created or verified — it is never reported as successful otherwise.</summary>
    public string CreateBackup(string? folder = null, string prefix = "manual")
    {
        folder ??= BackupFolder;
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"{prefix}_business_{clock.Now:yyyyMMdd_HHmmss}.db");
        for (int i = 1; File.Exists(file); i++)
            file = Path.Combine(folder, $"{prefix}_business_{clock.Now:yyyyMMdd_HHmmss}_{i}.db");

        using (var src = new SqliteConnection(db.ConnectionString))
        using (var dst = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            src.Open();
            dst.Open();
            src.BackupDatabase(dst);
            // The live file uses WAL; make the copy a single self-contained file that is safe to move or copy.
            using var cmd = dst.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=DELETE;";
            cmd.ExecuteNonQuery();
        }

        var error = Validate(file, expectTxnCount: CountTxns(db.ConnectionString));
        if (error != null)
        {
            TryDelete(file);
            throw new BusinessRuleException("Backup verification failed: " + error);
        }
        return file;
    }

    /// <summary>Backup on exit / schedule, pruning old automatic backups to the retention count (NFR-012).</summary>
    public string AutoBackup()
    {
        var file = CreateBackup(BackupFolder, "auto");
        var keep = settings.BackupRetention;
        foreach (var old in Directory.GetFiles(BackupFolder, "auto_business_*.db")
                     .OrderByDescending(f => f).Skip(keep))
            TryDelete(old);

        var external = settings.ExternalBackupFolder;
        if (!string.IsNullOrWhiteSpace(external) && Directory.Exists(external))
        {
            try { CreateBackup(external, "auto"); } catch { /* external drive optional; local backup already verified */ }
        }
        return file;
    }

    /// <summary>Taken just before an app update is applied; the last five are kept.</summary>
    public string PreUpdateBackup()
    {
        var file = CreateBackup(BackupFolder, "preupdate");
        foreach (var old in Directory.GetFiles(BackupFolder, "preupdate_business_*.db").OrderByDescending(f => f).Skip(5))
            TryDelete(old);
        return file;
    }

    /// <summary>Morning backups to keep (one per day).</summary>
    public const int DailyBackupsKept = 30;

    public bool HasDailyBackupToday() =>
        Directory.Exists(BackupFolder) &&
        Directory.GetFiles(BackupFolder, $"daily_business_{clock.Today:yyyyMMdd}_*.db").Length > 0;

    /// <summary>The once-a-day backup (run by the Windows scheduled task in the early morning, or when the app
    /// opens later if that was missed). Returns null if today's is already done. Keeps the newest 30.</summary>
    public string? DailyBackup()
    {
        if (HasDailyBackupToday()) return null;
        var file = CreateBackup(BackupFolder, "daily");
        foreach (var old in Directory.GetFiles(BackupFolder, "daily_business_*.db")
                     .OrderByDescending(f => f).Skip(DailyBackupsKept))
            TryDelete(old);
        return file;
    }

    /// <summary>Erases everything (transactions, suppliers, accounts, categories, settings, history) and starts a
    /// fresh, empty set of books, as on first install. A verified safety backup is made first and its path
    /// returned; backups themselves are not deleted. If anything fails, the original data is put back.</summary>
    public string EraseAllData(DateOnly today)
    {
        var safety = CreateBackup(BackupFolder, "predelete");
        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(db.DbPath);
            TryDelete(db.DbPath + "-wal");
            TryDelete(db.DbPath + "-shm");
            DbInitializer.Initialize(db, today);
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            File.Copy(safety, db.DbPath, overwrite: true);
            TryDelete(db.DbPath + "-wal");
            TryDelete(db.DbPath + "-shm");
            throw;
        }
        return safety;
    }

    public List<BackupInfo> ListBackups()
    {
        if (!Directory.Exists(BackupFolder)) return new();
        return Directory.GetFiles(BackupFolder, "*.db").Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTime)
            .Select(f => new BackupInfo(f.FullName, f.LastWriteTime, f.Length)).ToList();
    }

    /// <summary>Returns null if the file is a healthy database from this application.</summary>
    public static string? Validate(string file, long? expectTxnCount = null)
    {
        try
        {
            using var conn = new SqliteConnection($"Data Source={file};Mode=ReadOnly;Pooling=False");
            conn.Open();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "PRAGMA integrity_check;";
                var res = cmd.ExecuteScalar() as string;
                if (res != "ok") return "integrity check: " + res;
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('Txns','MoneyAccounts','__EFMigrationsHistory');";
                if (Convert.ToInt32(cmd.ExecuteScalar()) != 3) return $"the file is not a {AppInfo.Name} database.";
            }
            if (expectTxnCount != null)
            {
                var n = CountTxns($"Data Source={file};Mode=ReadOnly;Pooling=False");
                if (n != expectTxnCount) return $"transaction count mismatch ({n} vs {expectTxnCount}).";
            }
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static long CountTxns(string connectionString)
    {
        using var conn = new SqliteConnection(connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM Txns;";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>Restores a backup after making a pre-restore backup of the current data (NFR-014).
    /// Returns the path of the pre-restore backup.</summary>
    public string Restore(string backupFile)
    {
        var err = Validate(backupFile);
        if (err != null) throw new BusinessRuleException("This backup cannot be restored: " + err);

        var safety = CreateBackup(BackupFolder, "prerestore");
        SqliteConnection.ClearAllPools();
        try
        {
            File.Copy(backupFile, db.DbPath, overwrite: true);
            TryDelete(db.DbPath + "-wal");
            TryDelete(db.DbPath + "-shm");
            using (var ctx = db.Create()) ctx.Database.Migrate(); // bring an older backup up to the current schema
            var after = Validate(db.DbPath);
            if (after != null) throw new BusinessRuleException("Restored database failed verification: " + after);
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            File.Copy(safety, db.DbPath, overwrite: true); // put the original data back
            throw;
        }
        return safety;
    }

    private static void TryDelete(string f)
    {
        try { if (File.Exists(f)) File.Delete(f); } catch { /* ignore */ }
    }
}
