using BizAccounts.Domain;
using BizAccounts.Services;

namespace BizAccounts.Tests;

/// <summary>The dashboard charts must agree with the totals beside them.</summary>
public class DashboardTrendTests
{
    private static DateOnly Day => TestHost.Day;

    private static Txn Post(TestHost h, TxnType type, long amount, int daysAgo, Action<TxnDraft>? more = null)
    {
        var d = new TxnDraft { Type = type, Amount = amount, Date = Day.AddDays(-daysAgo) };
        d.Payments = [new PaymentPart { PaymentMethodId = h.CashMethod, Amount = amount }];
        more?.Invoke(d);
        var r = h.Posting.Post(d, confirmWarnings: true);
        Assert.False(r.HasErrors, string.Join("; ", r.Errors));
        return r.Txn!;
    }

    private static int Category(TestHost h, string name) => h.Master.GetCategories().First(c => c.Name == name).Id;

    private static void Seed(TestHost h)
    {
        Post(h, TxnType.Sale, 500_00, 20);
        Post(h, TxnType.Sale, 300_00, 3);
        Post(h, TxnType.Expense, 120_00, 3, d => d.CategoryId = Category(h, "Transport"));
        Post(h, TxnType.Drawing, 40_00, 2, d => { d.CategoryId = Category(h, "Household"); d.DrawingType = DrawingType.Cash; });
        var supplier = h.Master.SaveSupplier(new Supplier { Name = "Trend supplier", OpeningDate = Day.AddDays(-30) });
        Post(h, TxnType.CreditPurchase, 200_00, 1, d => { d.Payments = []; d.SupplierId = supplier.Id; d.CategoryId = Category(h, "Purchases"); });
        var wrong = Post(h, TxnType.Expense, 999_00, 1, d => d.CategoryId = Category(h, "Transport"));
        Assert.False(h.Posting.Void(wrong.Id, "test").HasErrors);
    }

    [Theory]
    [InlineData(25, TrendStep.Day)]
    [InlineData(60, TrendStep.Week)]
    [InlineData(200, TrendStep.Month)]
    public void Trend_and_categories_add_up_to_the_totals(int daysBack, TrendStep step)
    {
        using var h = new TestHost();
        Seed(h);
        var d = h.Dashboard.Get(Day.AddDays(-daysBack), Day);

        Assert.Equal(step, d.Step);
        Assert.Equal(800_00, d.Totals.NetSales);
        Assert.Equal(320_00, d.Totals.OperatingExpenses); // credit purchase counts; drawing and voided entry do not
        Assert.Equal(d.Totals.NetSales, d.Trend.Sum(p => p.Sales));
        Assert.Equal(d.Totals.OperatingExpenses, d.Trend.Sum(p => p.Expenses));
        Assert.Equal(d.Totals.OperatingExpenses, d.ExpenseCategories.Sum(c => c.Amount));
        Assert.Equal(d.Balances.Sum(b => b.Balance), d.Trend[^1].Funds);
        Assert.Equal(Day, d.Trend[^1].To);
    }

    [Fact]
    public void One_day_range_shows_two_weeks_of_trend_but_only_that_days_totals()
    {
        using var h = new TestHost();
        Seed(h);
        var d = h.Dashboard.Get(Day, Day);

        Assert.Equal(14, d.Trend.Count);
        Assert.Equal(0, d.Totals.NetSales);
        Assert.Equal(300_00, d.Trend.Sum(p => p.Sales));
        Assert.Empty(d.ExpenseCategories);
        Assert.Equal(h.Balances.GetAccountBalances(Day.AddDays(-5)).Sum(b => b.Balance), d.Trend.Single(p => p.To == Day.AddDays(-5)).Funds);
    }
}
