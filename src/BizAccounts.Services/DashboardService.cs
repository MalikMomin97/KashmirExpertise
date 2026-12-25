using BizAccounts.Data;
using BizAccounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Services;

/// <summary>Period totals by classification. Kept separate so savings and drawings never inflate expenses (SRS 16.3).</summary>
public class PeriodTotals
{
    public long CashSales { get; set; }
    public long BankSales { get; set; }     // bank / UPI / wallet
    public long CreditSales { get; set; }
    public long GrossSales => CashSales + BankSales + CreditSales;
    public long SalesReturns { get; set; }
    public long NetSales => GrossSales - SalesReturns;
    public long CustomerReceipts { get; set; }
    public long OtherReceipts { get; set; }

    public long Expenses { get; set; }              // operating expenses paid
    public long CreditPurchases { get; set; }       // expenses/purchases on supplier credit
    public long CreditPurchasesOperating { get; set; }
    public long Expenditure { get; set; }           // all expenditure categories
    public long ExpenditureOperating { get; set; }  // expenditure with BusinessExpense treatment
    public long Drawings { get; set; }
    public long Savings { get; set; }
    public long CreditorPayments { get; set; }
    public long Contra { get; set; }
    public long OtherPayments { get; set; }

    public long CashIn { get; set; }
    public long CashOut { get; set; }

    /// <summary>Sales less classified business expenses; excludes savings, drawings, transfers, creditor payments.</summary>
    public long OperatingExpenses => Expenses + ExpenditureOperating + CreditPurchasesOperating;
    public long BusinessResult => NetSales - OperatingExpenses;

    /// <summary>Money paid straight out of savings accounts (expenses, drawings, payments...). Moving savings back
    /// to cash or bank is a transfer and not included.</summary>
    public long SpentFromSavings { get; set; }
    /// <summary>The part of Expenses, Expenditure and Drawings paid out of savings. The workbook already counted that
    /// money as an outflow when it was saved, so it is not counted a second time.</summary>
    public long WorkbookPaidFromSavings { get; set; }

    /// <summary>Workbook-compatible figures (SRS 16.2): Saving + Expense + Drawing + Expenditure, less what of those
    /// was paid from savings (already counted when saved).</summary>
    public long WorkbookTotalOutflow => Savings + Expenses + Drawings + Expenditure - WorkbookPaidFromSavings;
    public long WorkbookProfit => NetSales - WorkbookTotalOutflow;
}

public enum TrendStep { Day, Week, Month }

/// <summary>One chart interval. Sales and expenses use the same classification as <see cref="PeriodTotals"/>;
/// Funds is the total of all active accounts at the end of the interval.</summary>
public record TrendPoint(DateOnly From, DateOnly To, long Sales, long Expenses, long Funds);

public record CategoryTotal(string Category, long Amount);

public class DashboardData
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public PeriodTotals Totals { get; init; } = new();
    public List<AccountBalance> Balances { get; init; } = new();
    public long CreditorOutstanding { get; init; }
    public long CreditorOverdue { get; init; }
    public List<SupplierBalance> TopCreditors { get; init; } = new();
    public long CustomerReceivable { get; init; }
    public TrendStep Step { get; init; }
    public List<TrendPoint> Trend { get; init; } = new();
    /// <summary>Money now in savings accounts (as of <see cref="To"/>).</summary>
    public long SavingsBalance { get; init; }
    /// <summary>Operating expenses by category, largest first. Adds up to <see cref="PeriodTotals.OperatingExpenses"/>.</summary>
    public List<CategoryTotal> ExpenseCategories { get; init; } = new();
}

public class DashboardService(Db db, BalanceService balances)
{
    public PeriodTotals GetTotals(DateOnly from, DateOnly to, bool byAccountingPeriod = false)
    {
        using var ctx = db.Create();
        var q = ctx.Txns.AsNoTracking().Where(t => t.Status == TxnStatus.Posted);
        if (byAccountingPeriod)
        {
            // FR-131: period basis — use AccountingPeriod when set, otherwise the transaction month.
            var fromP = from.ToString("yyyy-MM");
            var toP = to.ToString("yyyy-MM");
            q = q.Where(t => t.AccountingPeriod != null
                ? string.Compare(t.AccountingPeriod, fromP) >= 0 && string.Compare(t.AccountingPeriod, toP) <= 0
                : t.Date >= from && t.Date <= to);
        }
        else q = q.Where(t => t.Date >= from && t.Date <= to);

        return Summarize(Load(q));
    }

    private record Row(DateOnly Date, TxnType Type, long Amount, string? Category, Treatment? Treatment, List<RowLine> Lines);
    private record RowLine(long Amount, AccountType AccountType);

    private static List<Row> Load(IQueryable<Txn> q) => q.Select(t => new Row(t.Date, t.Type, t.Amount,
        t.Category != null ? t.Category.Name : null,
        t.Category != null ? (Treatment?)t.Category.Treatment : null,
        t.Lines.Select(l => new RowLine(l.Amount, l.MoneyAccount!.AccountType)).ToList())).ToList();

    private static PeriodTotals Summarize(IEnumerable<Row> txns)
    {
        var r = new PeriodTotals();
        foreach (var t in txns)
        {
            switch (t.Type)
            {
                case TxnType.Sale:
                    var cash = t.Lines.Where(l => l.AccountType == AccountType.Cash).Sum(l => l.Amount);
                    var bank = t.Lines.Where(l => l.AccountType != AccountType.Cash).Sum(l => l.Amount);
                    r.CashSales += cash; r.BankSales += bank; r.CreditSales += t.Amount - cash - bank;
                    break;
                case TxnType.SaleReturn: r.SalesReturns += t.Amount; break;
                case TxnType.CustomerReceipt: r.CustomerReceipts += t.Amount; break;
                case TxnType.Receipt: r.OtherReceipts += t.Amount; break;
                case TxnType.Expense: r.Expenses += t.Amount; break;
                case TxnType.Expenditure:
                    r.Expenditure += t.Amount;
                    if (t.Treatment == Treatment.BusinessExpense) r.ExpenditureOperating += t.Amount;
                    break;
                case TxnType.CreditPurchase:
                    r.CreditPurchases += t.Amount;
                    if (t.Treatment is null or Treatment.BusinessExpense) r.CreditPurchasesOperating += t.Amount;
                    break;
                case TxnType.Drawing: r.Drawings += t.Amount; break;
                case TxnType.Saving: r.Savings += t.Amount; break;
                case TxnType.CreditorPayment: r.CreditorPayments += t.Amount; break;
                case TxnType.Contra: r.Contra += t.Amount; break;
                case TxnType.Payment: r.OtherPayments += t.Amount; break;
            }
            if (!TxnTypeInfo.IsTransfer(t.Type))
            {
                var fromSavings = -t.Lines.Where(l => l.AccountType == AccountType.Savings && l.Amount < 0).Sum(l => l.Amount);
                r.SpentFromSavings += fromSavings;
                if (t.Type is TxnType.Expense or TxnType.Expenditure or TxnType.Drawing) r.WorkbookPaidFromSavings += fromSavings;
            }
            foreach (var l in t.Lines.Where(l => l.AccountType == AccountType.Cash))
            {
                if (l.Amount > 0) r.CashIn += l.Amount; else r.CashOut -= l.Amount;
            }
        }
        return r;
    }

    public DashboardData Get(DateOnly from, DateOnly to)
    {
        var suppliers = balances.GetSupplierBalances(to: to);
        var accountBalances = balances.GetAccountBalances(to);
        using var ctx = db.Create();
        // Short ranges still show two weeks, so one day never stands alone on the chart.
        var trendFrom = to.DayNumber - from.DayNumber < 13 ? to.AddDays(-13) : from;
        var rows = Load(ctx.Txns.AsNoTracking().Where(t => t.Status == TxnStatus.Posted && t.Date >= trendFrom && t.Date <= to));
        var inRange = rows.Where(t => t.Date >= from).ToList();
        var days = to.DayNumber - trendFrom.DayNumber + 1;
        var step = days <= 31 ? TrendStep.Day : days <= 92 ? TrendStep.Week : TrendStep.Month;

        return new DashboardData
        {
            From = from,
            To = to,
            Totals = Summarize(inRange),
            Balances = accountBalances,
            SavingsBalance = accountBalances.Where(a => a.Type == AccountType.Savings).Sum(a => a.Balance),
            CreditorOutstanding = suppliers.Sum(s => s.Outstanding),
            CreditorOverdue = suppliers.Sum(s => s.Overdue),
            TopCreditors = suppliers.Where(s => s.Outstanding > 0).OrderByDescending(s => s.Outstanding).Take(5).ToList(),
            CustomerReceivable = balances.GetCustomerBalances().Where(c => c.Balance > 0).Sum(c => c.Balance),
            Step = step,
            Trend = BuildTrend(ctx, rows, trendFrom, to, step),
            ExpenseCategories = inRange
                .GroupBy(t => t.Category ?? "Uncategorised")
                .Select(g => new CategoryTotal(g.Key, Summarize(g).OperatingExpenses))
                .Where(c => c.Amount > 0).OrderByDescending(c => c.Amount).ToList()
        };
    }

    private static List<TrendPoint> BuildTrend(AppDbContext ctx, List<Row> rows, DateOnly from, DateOnly to, TrendStep step)
    {
        var accounts = ctx.MoneyAccounts.AsNoTracking().Where(a => a.IsActive)
            .Select(a => new { a.OpeningDate, a.OpeningBalance }).ToList();
        var moves = ctx.TxnLines.Where(l => l.Txn!.Status == TxnStatus.Posted && l.MoneyAccount!.IsActive && l.Txn.Date <= to)
            .GroupBy(l => l.Txn!.Date).Select(g => new { Date = g.Key, Total = g.Sum(l => l.Amount) }).ToList();

        var points = new List<TrendPoint>();
        for (var start = from; start <= to;)
        {
            var end = step switch
            {
                TrendStep.Day => start,
                TrendStep.Week => start.AddDays(6),
                _ => new DateOnly(start.Year, start.Month, 1).AddMonths(1).AddDays(-1)
            };
            if (end > to) end = to;
            var t = Summarize(rows.Where(x => x.Date >= start && x.Date <= end));
            var funds = accounts.Where(a => a.OpeningDate <= end).Sum(a => a.OpeningBalance) +
                        moves.Where(m => m.Date <= end).Sum(m => m.Total);
            points.Add(new TrendPoint(start, end, t.NetSales, t.OperatingExpenses, funds));
            start = end.AddDays(1);
        }
        return points;
    }
}
