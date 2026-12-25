using System.Text.Json;
using BizAccounts.Data;
using BizAccounts.Domain;
using BizAccounts.Mcp;
using BizAccounts.Services;
using static BizAccounts.Tests.TestHost;

namespace BizAccounts.Tests;

/// <summary>Putting money aside, spending straight from savings, and seeing both.</summary>
public class SavingsTests : IDisposable
{
    private readonly TestHost h = new();
    public void Dispose() => h.Dispose();

    private int SavingsMethod => h.Master.GetPaymentMethods().Single(m => m.Name == "Savings").Id;

    /// <summary>5000 cash sale, 1000 put into savings, 400 repairs paid from savings, 100 moved back to cash.</summary>
    private void Story()
    {
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 5000_00, Date = Day, Payments = Pay(h.CashMethod, 5000_00) });
        h.Post(new TxnDraft { Type = TxnType.Saving, Amount = 1000_00, Date = Day, FromAccountId = h.Cash.Id, ToAccountId = h.Savings.Id });
        h.Post(new TxnDraft { Type = TxnType.Expense, Amount = 400_00, Date = Day, CategoryId = h.Cat("Repairs"), Payments = Pay(SavingsMethod, 400_00), Description = "Shutter" });
        h.Post(new TxnDraft { Type = TxnType.Contra, Amount = 100_00, Date = Day, FromAccountId = h.Savings.Id, ToAccountId = h.Cash.Id, Reference = "W1" });
    }

    [Fact]
    public void New_books_have_a_savings_payment_method()
    {
        var m = h.Master.GetPaymentMethods().Single(x => x.Name == "Savings");
        Assert.Equal(h.Savings.Id, m.MoneyAccountId);
        Assert.True(m.IsActive);
    }

    [Fact]
    public void Older_books_get_the_method_once_and_a_switched_off_one_is_not_re_added()
    {
        using (var ctx = h.Db.Create())
        {
            ctx.PaymentMethods.RemoveRange(ctx.PaymentMethods.Where(x => x.Name == "Savings"));
            ctx.AppSettings.RemoveRange(ctx.AppSettings.Where(x => x.Key == "SavingsMethodsAdded"));
            ctx.SaveChanges();
        }
        DbInitializer.Initialize(h.Db, Day);                       // an older database opened by the new version
        var m = h.Master.GetPaymentMethods().Single(x => x.Name == "Savings");

        m.IsActive = false;
        h.Master.SavePaymentMethod(m);
        DbInitializer.Initialize(h.Db, Day);
        Assert.Single(h.Master.GetPaymentMethods(), x => x.MoneyAccountId == h.Savings.Id);
        Assert.False(h.Master.GetPaymentMethods().Single(x => x.Name == "Savings").IsActive);
    }

    [Fact]
    public void Spending_from_savings_lowers_savings_not_cash()
    {
        Story();
        Assert.Equal(1000_00 - 400_00 - 100_00, h.Bal(h.Savings));
        Assert.Equal(5000_00 - 1000_00 + 100_00, h.Bal(h.Cash));
    }

    [Fact]
    public void Totals_count_savings_spending_once()
    {
        Story();
        var t = h.Dashboard.GetTotals(Day, Day);
        Assert.Equal(400_00, t.OperatingExpenses);                  // the repair is a business expense, once
        Assert.Equal(5000_00 - 400_00, t.BusinessResult);           // saving and the withdrawal are not expenses
        Assert.Equal(1000_00, t.Savings);
        Assert.Equal(400_00, t.SpentFromSavings);                   // moving 100 back to cash is not spending
        Assert.Equal(400_00, t.WorkbookPaidFromSavings);
        Assert.Equal(1000_00, t.WorkbookTotalOutflow);              // saving 1000 + expense 400 - 400 already counted
        Assert.Equal(4000_00, t.WorkbookProfit);
        Assert.Equal(600_00 - 100_00, h.Dashboard.Get(Day, Day).SavingsBalance);
    }

    [Fact]
    public void Statement_lists_saved_spent_and_withdrawn_with_running_balance()
    {
        Story();
        var r = h.Reports.Run(new ReportRequest { Kind = ReportKind.SavingsStatement, From = Day, To = Day });
        Assert.Equal(["Date", "No.", "What", "Category", "Details", "Saved", "Spent", "Withdrawn", "Balance"], r.Columns);
        Assert.Equal(4, r.Rows.Count);                              // opening + 3 movements
        Assert.StartsWith("Saved from Cash in Hand", r.Rows[1][2]);
        Assert.Equal("Spent: Expense", r.Rows[2][2]);
        Assert.Equal("Repairs", r.Rows[2][3]);
        Assert.Equal("Shutter", r.Rows[2][4]);
        Assert.Equal(Money.Format(400_00, false), r.Rows[2][6]);
        Assert.Equal(Money.Format(600_00, false), r.Rows[2][8]);
        Assert.StartsWith("Withdrawn to Cash in Hand", r.Rows[3][2]);
        Assert.Equal(Money.Format(500_00, false), r.Totals![^1]);
        Assert.Contains(r.Notes, n => n.Contains("Repairs"));
    }

    [Fact]
    public void Spending_more_than_saved_warns()
    {
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 5000_00, Date = Day, Payments = Pay(h.CashMethod, 5000_00) });
        h.Post(new TxnDraft { Type = TxnType.Saving, Amount = 300_00, Date = Day, FromAccountId = h.Cash.Id, ToAccountId = h.Savings.Id });
        var r = h.Posting.Post(new TxnDraft { Type = TxnType.Expense, Amount = 400_00, Date = Day, CategoryId = h.Cat("Repairs"), Payments = Pay(SavingsMethod, 400_00) });
        Assert.True(r.NeedsConfirmation);
        Assert.Contains(r.Warnings, w => w.Contains("Savings Pool") && w.Contains("negative"));
    }

    [Fact]
    public void Agent_can_pay_from_savings_and_report_it()
    {
        var b = new Books(h.Db, h.Clock, h.Settings, h.Master, h.Posting, h.Balances, h.Query, h.Closing, h.Dashboard, h.Reports, h.Backup);
        var entries = new EntryTools(b);
        var read = new ReadTools(b);
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 5000_00, Date = Day, Payments = Pay(h.CashMethod, 5000_00) });
        Assert.Contains("\"saved\"", entries.AddSaving(1000, "cash", "savings pool"));
        Assert.Contains("\"saved\"", entries.AddExpense(400, "repairs", method: "savings"));

        var s = JsonDocument.Parse(read.GetSavings(from: "2026-10-01")).RootElement;
        Assert.Equal(600m, s.GetProperty("in_savings_now").GetDecimal());
        Assert.Equal(1000m, s.GetProperty("saved").GetDecimal());
        Assert.Equal(400m, s.GetProperty("spent_from_savings").GetDecimal());
        var o = JsonDocument.Parse(read.GetOverview()).RootElement.GetProperty("savings");
        Assert.Equal(600m, o.GetProperty("balance").GetDecimal());
    }
}
