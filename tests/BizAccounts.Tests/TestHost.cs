using BizAccounts.Data;
using BizAccounts.Domain;
using BizAccounts.Services;
using Microsoft.Data.Sqlite;

namespace BizAccounts.Tests;

public class FixedClock(DateOnly today) : IClock
{
    public DateOnly Today { get; set; } = today;
    public DateTime Now => Today.ToDateTime(new TimeOnly(12, 0));
}

/// <summary>A fresh SQLite database file per test, with all services wired.</summary>
public sealed class TestHost : IDisposable
{
    public static readonly DateOnly Day = new(2026, 10, 15);

    public string Folder { get; }
    public Db Db { get; }
    public FixedClock Clock { get; } = new(Day);
    public SettingsService Settings { get; }
    public MasterDataService Master { get; }
    public PostingService Posting { get; }
    public BalanceService Balances { get; }
    public QueryService Query { get; }
    public ClosingService Closing { get; }
    public DashboardService Dashboard { get; }
    public ReportService Reports { get; }
    public BackupService Backup { get; }

    public MoneyAccount Cash { get; }
    public MoneyAccount Bank { get; }
    public MoneyAccount Savings { get; }
    public int CashMethod { get; }
    public int BankMethod { get; }
    public int UpiMethod { get; }
    public int CreditMethod { get; }

    public TestHost()
    {
        Folder = Path.Combine(Path.GetTempPath(), "bizacc_tests", Guid.NewGuid().ToString("N"), "Data");
        Db = new Db(Path.Combine(Folder, "business.db"));
        DbInitializer.Initialize(Db, Day.AddDays(-30));
        Settings = new SettingsService(Db);
        Master = new MasterDataService(Db, Clock);
        Posting = new PostingService(Db, Clock);
        Balances = new BalanceService(Db, Clock);
        Query = new QueryService(Db);
        Closing = new ClosingService(Db, Clock, Posting);
        Dashboard = new DashboardService(Db, Balances);
        Reports = new ReportService(Db, Balances, Dashboard, Closing);
        Backup = new BackupService(Db, Clock, Settings);

        var accounts = Master.GetAccounts();
        Cash = accounts.Single(a => a.AccountType == AccountType.Cash);
        Bank = accounts.Single(a => a.AccountType == AccountType.Bank);
        Savings = accounts.Single(a => a.AccountType == AccountType.Savings);
        var methods = Master.GetPaymentMethods();
        CashMethod = methods.Single(m => m.Name == "Cash").Id;
        BankMethod = methods.Single(m => m.Name == "Bank Transfer").Id;
        UpiMethod = methods.Single(m => m.Name == "Google Pay / UPI").Id;
        CreditMethod = methods.Single(m => m.Name == "Credit").Id;
    }

    public int Cat(string name) => Master.GetCategories().Single(c => c.Name == name).Id;

    public static List<PaymentPart> Pay(int method, long amount) => [new PaymentPart { PaymentMethodId = method, Amount = amount }];

    /// <summary>Posts and asserts success (confirming any warnings).</summary>
    public Txn Post(TxnDraft d)
    {
        if (d.Date == default) d.Date = Day;
        var r = Posting.Post(d, confirmWarnings: true);
        Assert.False(r.HasErrors, string.Join("; ", r.Errors));
        Assert.True(r.Saved);
        return r.Txn!;
    }

    public long Bal(MoneyAccount a) => Balances.GetAccountBalance(a.Id);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path.GetDirectoryName(Folder)!, true); } catch { }
    }
}
