using BizAccounts.Data;
using BizAccounts.Domain;

namespace BizAccounts.Services;

public class SettingsService(Db db)
{
    public string? Get(string key)
    {
        using var ctx = db.Create();
        return ctx.AppSettings.Find(key)?.Value;
    }

    public void Set(string key, string? value)
    {
        using var ctx = db.Create();
        var s = ctx.AppSettings.Find(key);
        if (s == null) ctx.AppSettings.Add(new AppSetting { Key = key, Value = value });
        else s.Value = value;
        ctx.SaveChanges();
    }

    internal static T GetEnum<T>(AppDbContext ctx, string key, T fallback) where T : struct, Enum =>
        Enum.TryParse<T>(ctx.AppSettings.Find(key)?.Value, out var v) ? v : fallback;

    internal static int GetInt(AppDbContext ctx, string key, int fallback) =>
        int.TryParse(ctx.AppSettings.Find(key)?.Value, out var v) ? v : fallback;

    public NegativeBalancePolicy NegativeBalancePolicy
    {
        get => Enum.TryParse<NegativeBalancePolicy>(Get("NegativeBalancePolicy"), out var v) ? v : NegativeBalancePolicy.Warn;
        set => Set("NegativeBalancePolicy", value.ToString());
    }

    public OverpaymentPolicy OverpaymentPolicy
    {
        get => Enum.TryParse<OverpaymentPolicy>(Get("OverpaymentPolicy"), out var v) ? v : OverpaymentPolicy.Warn;
        set => Set("OverpaymentPolicy", value.ToString());
    }

    public int BackdateWarnDays
    {
        get => int.TryParse(Get("BackdateWarnDays"), out var v) ? v : 7;
        set => Set("BackdateWarnDays", value.ToString());
    }

    public bool AutoBackupOnExit
    {
        get => Get("AutoBackupOnExit") != "false";
        set => Set("AutoBackupOnExit", value ? "true" : "false");
    }

    public int BackupRetention
    {
        get => int.TryParse(Get("BackupRetention"), out var v) && v > 0 ? v : 14;
        set => Set("BackupRetention", value.ToString());
    }

    /// <summary>Back up once a day in the early morning (Windows scheduled task). On unless turned off.</summary>
    public bool DailyBackupEnabled
    {
        get => Get("DailyBackupEnabled") != "false";
        set => Set("DailyBackupEnabled", value ? "true" : "false");
    }

    /// <summary>Look for a new version on GitHub when the app opens (installed copies only). On unless turned off.</summary>
    public bool AutoUpdateCheck
    {
        get => Get("AutoUpdateCheck") != "false";
        set => Set("AutoUpdateCheck", value ? "true" : "false");
    }

    public string? ExternalBackupFolder
    {
        get => Get("ExternalBackupFolder");
        set => Set("ExternalBackupFolder", value);
    }
}
