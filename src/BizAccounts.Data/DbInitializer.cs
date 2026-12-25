using BizAccounts.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Data;

public static class DbInitializer
{
    /// <summary>Checks the file is a readable SQLite database. Returns null when healthy, otherwise an error.
    /// Never modifies or overwrites the file (NFR-015).</summary>
    public static string? CheckHealth(string dbPath)
    {
        if (!File.Exists(dbPath)) return null;
        try
        {
            using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly;Pooling=False");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check;";
            var result = cmd.ExecuteScalar() as string;
            return result == "ok" ? null : $"Database integrity check failed: {result}";
        }
        catch (Exception ex)
        {
            return $"The database file could not be opened: {ex.Message}";
        }
    }

    /// <summary>Applies schema migrations and seeds defaults on first run.</summary>
    public static void Initialize(Db db, DateOnly today)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(db.DbPath))!);
        using var ctx = db.Create();
        ctx.Database.Migrate();
        Seed(ctx, today);
        EnsureSavingsMethods(ctx);
    }

    /// <summary>Gives each savings account a payment method (e.g. "Savings") so expenses can be paid straight out of
    /// savings. Runs once per database, also for books made by older versions; if the user later switches the method
    /// off or renames it, it is not added again.</summary>
    public static void EnsureSavingsMethods(AppDbContext ctx)
    {
        const string flag = "SavingsMethodsAdded";
        if (ctx.AppSettings.Any(s => s.Key == flag)) return;
        var savings = ctx.MoneyAccounts.Where(a => a.AccountType == AccountType.Savings && a.IsActive).OrderBy(a => a.Id).ToList();
        var names = ctx.PaymentMethods.Select(m => m.Name).AsEnumerable().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var a in savings)
        {
            if (ctx.PaymentMethods.Any(m => m.MoneyAccountId == a.Id)) continue;
            var name = names.Contains("Savings") ? $"Savings ({a.Name})" : "Savings";
            for (int i = 2; names.Contains(name); i++) name = $"Savings ({a.Name}) {i}";
            names.Add(name);
            ctx.PaymentMethods.Add(new PaymentMethod { Name = name, MoneyAccountId = a.Id, SortOrder = 4 });
        }
        ctx.AppSettings.Add(new AppSetting { Key = flag, Value = "true" });
        ctx.SaveChanges();
    }

    public static void Seed(AppDbContext ctx, DateOnly today)
    {
        if (ctx.BusinessProfiles.Any()) return;

        // Indian financial year (April–March) as the default; editable in Settings.
        var fyStart = today.Month >= 4 ? new DateOnly(today.Year, 4, 1) : new DateOnly(today.Year - 1, 4, 1);
        ctx.BusinessProfiles.Add(new BusinessProfile
        {
            BusinessName = "My Business",
            FinancialYearStart = fyStart,
            FinancialYearEnd = fyStart.AddYears(1).AddDays(-1)
        });

        var cash = new MoneyAccount { Name = "Cash in Hand", AccountType = AccountType.Cash, OpeningDate = today };
        var bank = new MoneyAccount { Name = "Bank Account", AccountType = AccountType.Bank, OpeningDate = today };
        var savings = new MoneyAccount { Name = "Savings Pool", AccountType = AccountType.Savings, OpeningDate = today };
        ctx.MoneyAccounts.AddRange(cash, bank, savings);
        ctx.SaveChanges();

        ctx.PaymentMethods.AddRange(
            new PaymentMethod { Name = "Cash", MoneyAccountId = cash.Id, SortOrder = 1 },
            new PaymentMethod { Name = "Bank Transfer", MoneyAccountId = bank.Id, SortOrder = 2 },
            new PaymentMethod { Name = "Google Pay / UPI", MoneyAccountId = bank.Id, SortOrder = 3 },
            new PaymentMethod { Name = "Credit", MoneyAccountId = null, SortOrder = 9 });

        void Cat(CategoryKind k, Treatment t, params string[] names)
        {
            foreach (var n in names) ctx.Categories.Add(new Category { Name = n, Kind = k, Treatment = t });
        }
        Cat(CategoryKind.Income, Treatment.BusinessExpense, "Sales", "Service Income");
        Cat(CategoryKind.Expense, Treatment.BusinessExpense,
            "Rent", "Electricity", "Wages", "Transport", "Repairs", "Office Expenses", "Purchases", "Miscellaneous");
        Cat(CategoryKind.Expenditure, Treatment.AssetPurchase, "Equipment / Asset");
        Cat(CategoryKind.Expenditure, Treatment.LiabilityPayment, "Loan / Installment Payment");
        Cat(CategoryKind.Expenditure, Treatment.Other, "Other Expenditure");
        Cat(CategoryKind.Drawing, Treatment.Other, "Personal Use", "Household", "Family");
        Cat(CategoryKind.Saving, Treatment.Transfer, "Daily Saving");
        Cat(CategoryKind.Receipt, Treatment.Other, "Capital Introduced", "Loan Received", "Other Receipt");
        Cat(CategoryKind.Payment, Treatment.Other, "Other Payment");
        Cat(CategoryKind.Special, Treatment.Other, "Items / Materials", "Carriage", "Loan / Advance", "Installment", "Note");

        ctx.AppSettings.AddRange(
            new AppSetting { Key = "NegativeBalancePolicy", Value = nameof(NegativeBalancePolicy.Warn) },
            new AppSetting { Key = "OverpaymentPolicy", Value = nameof(OverpaymentPolicy.Warn) },
            new AppSetting { Key = "BackdateWarnDays", Value = "7" },
            new AppSetting { Key = "AutoBackupOnExit", Value = "true" },
            new AppSetting { Key = "BackupRetention", Value = "14" });

        ctx.SaveChanges();
    }
}
