using System.Collections.ObjectModel;
using BizAccounts.App.Controls;
using BizAccounts.App.Views;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

public record Tile(string Label, long Amount, string? Note = null)
{
    public string Value => Money.Format(Amount);
}

/// <summary>Headline figure. Tone (Good, Bad or None) colours the comparison line.</summary>
public record Kpi(string Label, string Value, string Note, string Tone = "None", string? Tip = null, bool IsHero = false);

public enum DashboardRange { Today, Month, Quarter, Year, Custom }

/// <summary>Financial overview for a date range (FR-090..FR-094, SRS 16.8).</summary>
public partial class DashboardViewModel(DashboardService dashboard, QueryService query, PostingService posting,
    MasterDataService master, IClock clock, ReportsViewModel reports) : ViewModelBase
{
    private bool _settingRange;

    public ObservableCollection<Kpi> Kpis { get; } = new();
    public ObservableCollection<Tile> SalesTiles { get; } = new();
    public ObservableCollection<Tile> OutTiles { get; } = new();
    public ObservableCollection<AccountBalance> Balances { get; } = new();
    public ObservableCollection<SupplierBalance> TopCreditors { get; } = new();
    public ObservableCollection<TxnRow> Recent { get; } = new();

    [ObservableProperty] public partial DateTime From { get; set; } = DateTime.Today;
    [ObservableProperty] public partial DateTime To { get; set; } = DateTime.Today;
    [ObservableProperty] public partial DashboardRange Range { get; set; } = DashboardRange.Month;
    [ObservableProperty] public partial IReadOnlyList<ChartPoint>? Trend { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ChartPoint>? Funds { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ChartSlice>? Expenses { get; set; }
    [ObservableProperty] public partial string? ExpenseTotal { get; set; }
    [ObservableProperty] public partial string? TrendCaption { get; set; }
    [ObservableProperty] public partial string? TrendSummary { get; set; }
    [ObservableProperty] public partial string? FundsSummary { get; set; }
    [ObservableProperty] public partial bool UseLakhs { get; set; }
    [ObservableProperty] public partial bool ShowTable { get; set; }
    [ObservableProperty] public partial TxnRow? SelectedTxn { get; set; }
    [ObservableProperty] public partial Tile? WorkbookProfit { get; set; }
    [ObservableProperty] public partial string? SavingsNow { get; set; }
    [ObservableProperty] public partial string? SavingsActivity { get; set; }

    /// <summary>Selects the Savings Statement for the dashboard's dates; the view then opens the Reports page.</summary>
    [RelayCommand]
    private void ShowSavings()
    {
        reports.From = From;
        reports.To = To;
        reports.Kind = reports.Kinds.First(k => k.Value == ReportKind.SavingsStatement);
    }

    public override bool CanReload => true;

    public override void OnActivated()
    {
        if (Range != DashboardRange.Custom) ApplyRange(Range); // keeps "this month" right after midnight
        Refresh();
    }

    partial void OnFromChanged(DateTime value) => CustomDates(fromMoved: true);
    partial void OnToChanged(DateTime value) => CustomDates(fromMoved: false);

    /// <summary>The user picked a date: switch to a custom range and keep From on or before To.</summary>
    private void CustomDates(bool fromMoved)
    {
        if (_settingRange) return;
        if (From > To)
        {
            _settingRange = true;
            if (fromMoved) To = From; else From = To;
            _settingRange = false;
        }
        Range = DashboardRange.Custom;
        Refresh();
    }

    partial void OnRangeChanged(DashboardRange value)
    {
        if (_settingRange || value == DashboardRange.Custom) return;
        ApplyRange(value);
        Refresh();
    }

    private void ApplyRange(DashboardRange range)
    {
        var today = clock.Today;
        // Quarters and years follow the financial year from Settings.
        var fy = master.GetProfile().FinancialYearStart;
        var year = fy.AddYears(today.Year - fy.Year);
        if (year > today) year = year.AddYears(-1);
        var quarter = year;
        while (quarter.AddMonths(3) <= today) quarter = quarter.AddMonths(3);

        _settingRange = true;
        From = DT(range switch
        {
            DashboardRange.Month => new DateOnly(today.Year, today.Month, 1),
            DashboardRange.Quarter => quarter,
            DashboardRange.Year => year,
            _ => today
        });
        To = DT(today);
        Range = range;
        _settingRange = false;
    }

    /// <summary>The same stretch of the previous month, quarter or year, or the days just before a custom range.</summary>
    private (DateOnly From, DateOnly To) Previous(DateOnly from, DateOnly to) => Range switch
    {
        DashboardRange.Month => (from.AddMonths(-1), to.AddMonths(-1)),
        DashboardRange.Quarter => (from.AddMonths(-3), to.AddMonths(-3)),
        DashboardRange.Year => (from.AddYears(-1), to.AddYears(-1)),
        _ => (from.AddDays(from.DayNumber - to.DayNumber - 1), from.AddDays(-1))
    };

    private static Kpi Compare(string label, long now, long before, string period, bool upIsGood, string tip, bool hero = false)
    {
        if (before == 0) return new Kpi(label, Money.Format(now), $"Nothing in {period} to compare", "None", tip, hero);
        var change = (now - before) / (double)Math.Abs(before);
        if (now == before) return new Kpi(label, Money.Format(now), $"Same as {period}", "None", tip, hero);
        var size = Math.Abs(change) >= 10 ? "over 10 times" : Math.Abs(change).ToString("P0");
        return new Kpi(label, Money.Format(now), $"{(change > 0 ? "▲" : "▼")} {size} vs {period}", change > 0 == upIsGood ? "Good" : "Bad",
            $"{tip}\n{period}: {Money.Format(before)}", hero);
    }

    [RelayCommand]
    private void Refresh() => Try(() =>
    {
        DateOnly from = D(From), to = D(To);
        var d = dashboard.Get(from, to);
        var t = d.Totals;
        var (pFrom, pTo) = Previous(from, to);
        var p = dashboard.GetTotals(pFrom, pTo);
        var before = pFrom == pTo ? $"{pFrom:d MMM}" : pFrom.Month == pTo.Month && pFrom.Year == pTo.Year ? $"{pFrom.Day}–{pTo:d MMM}"
            : pFrom.Year == to.Year ? $"{pFrom:d MMM} – {pTo:d MMM}" : $"{pFrom:MMM yyyy} – {pTo:MMM yyyy}";

        Fill(Kpis, [
            Compare("Business result", t.BusinessResult, p.BusinessResult, before, true, "Net sales − operating expenses. Excludes drawings, savings and transfers.", hero: true),
            Compare("Net sales", t.NetSales, p.NetSales, before, true, "All sales, including credit, less returns"),
            Compare("Operating expenses", t.OperatingExpenses, p.OperatingExpenses, before, false, "Expenses, business expenditure and credit purchases"),
            new Kpi("Total funds", Money.Format(d.Balances.Sum(b => b.Balance)), $"Cash, bank and savings on {to:d MMM}"),
            new Kpi("Customers owe you", Money.Format(d.CustomerReceivable), "Unpaid credit sales, as of now"),
            new Kpi("You owe suppliers", Money.Format(d.CreditorOutstanding),
                d.CreditorOverdue > 0 ? $"{Money.Format(d.CreditorOverdue)} overdue" : "Nothing overdue", d.CreditorOverdue > 0 ? "Bad" : "None")
        ]);

        Fill(SalesTiles, [
            new Tile("Cash sales", t.CashSales),
            new Tile("Bank / UPI sales", t.BankSales),
            new Tile("Credit sales", t.CreditSales),
            new Tile("Sales returns", t.SalesReturns),
            new Tile("Customer receipts", t.CustomerReceipts),
            new Tile("Cash received", t.CashIn, "all cash in, incl. contra")
        ]);
        Fill(OutTiles, [
            new Tile("Expenses", t.Expenses),
            new Tile("Expenditure", t.Expenditure, t.ExpenditureOperating != t.Expenditure ? $"{Money.Format(t.ExpenditureOperating)} as business expense" : null),
            new Tile("Drawings", t.Drawings, "personal — not an expense"),
            new Tile("Savings", t.Savings, t.SpentFromSavings > 0 ? $"set aside · {Money.Format(t.SpentFromSavings)} spent from savings" : "set aside — not an expense"),
            new Tile("Creditor payments", t.CreditorPayments),
            new Tile("Cash paid out", t.CashOut, "all cash out, incl. contra")
        ]);
        WorkbookProfit = new Tile("Workbook-style figure", t.WorkbookProfit, "Sales − (Saving + Expense + Drawing + Expenditure)");

        string Label(TrendPoint x) => d.Step switch { TrendStep.Month => $"{x.From:MMM}", _ => $"{x.From:d MMM}" };
        string Title(TrendPoint x) => d.Step switch
        {
            TrendStep.Day => $"{x.From:ddd d MMM yyyy}",
            TrendStep.Week => $"{x.From:d MMM} – {x.To:d MMM yyyy}",
            _ => $"{x.From:MMMM yyyy}"
        };
        UseLakhs = master.GetProfile().CurrencyCode == "INR";
        Trend = d.Trend.Select(x => new ChartPoint(Label(x), Title(x), x.Sales, x.Expenses)).ToList();
        Funds = d.Trend.Select(x => new ChartPoint(Label(x), Title(x), x.Funds)).ToList();
        TrendCaption = d.Step switch { TrendStep.Day => "By day", TrendStep.Week => "By week", _ => "By month" } +
                       (d.Trend[0].From < from ? " · last 14 days" : "");
        TrendSummary = $"Net sales and operating expenses, {TrendCaption.ToLower()}. Use left and right arrow keys to read each point.";
        FundsSummary = $"Total funds, from {Money.Format(d.Trend[0].Funds)} to {Money.Format(d.Trend[^1].Funds)}. Use left and right arrow keys to read each point.";

        var total = Math.Max(1, t.OperatingExpenses);
        var slices = d.ExpenseCategories.Take(5)
            .Select((c, i) => new ChartSlice(c.Category, c.Amount, (c.Amount / (double)total).ToString("P0"), $"Series{i + 1}")).ToList();
        var rest = d.ExpenseCategories.Skip(5).Sum(c => c.Amount);
        if (rest > 0) slices.Add(new ChartSlice($"Other ({d.ExpenseCategories.Count - 5})", rest, (rest / (double)total).ToString("P0"), "SeriesOther"));
        Expenses = slices;
        ExpenseTotal = Money.Format(t.OperatingExpenses);

        Fill(Balances, d.Balances);
        SavingsNow = $"In savings: {Money.Format(d.SavingsBalance)}";
        SavingsActivity = $"This period: saved {Money.Format(t.Savings)}, spent from savings {Money.Format(t.SpentFromSavings)}";
        Fill(TopCreditors, d.TopCreditors);
        Fill(Recent, query.Search(new TxnFilter { From = from, To = to, Limit = 6 }));
    });

    [RelayCommand]
    private void OpenTxn(TxnRow? row)
    {
        if (row != null && TxnDetailWindow.ShowFor(row.Id, query, posting)) Refresh();
    }
}
