using System.Text;
using BizAccounts.Data;
using BizAccounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Services;

/// <summary>A headline number shown above a report (on screen, in the PDF, print and CSV).</summary>
/// <param name="Tone">"Good", "Bad" or "None": colours the value.</param>
public record ReportFigure(string Label, string Value, string? Note = null, string Tone = "None");

/// <summary>A rendered report: letterhead, key figures, column headers, formatted rows, an optional totals row and notes.
/// UI-independent: the grid, PDF, print and CSV all draw from it.</summary>
public class ReportTable
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    /// <summary>One line saying what the report shows (from the catalogue).</summary>
    public string Description { get; set; } = "";
    public string Group { get; set; } = "";
    public string BusinessName { get; set; } = "";
    /// <summary>Address, phone and email of the business, for the letterhead.</summary>
    public List<string> BusinessDetails { get; } = new();
    public DateTime GeneratedAt { get; set; } = DateTime.Now;
    public List<ReportFigure> Summary { get; } = new();
    /// <summary>Rows to emphasise, such as opening balances and sub-totals (indexes into <see cref="Rows"/>).</summary>
    public HashSet<int> HighlightRows { get; } = new();
    public List<string> Columns { get; } = new();
    /// <summary>Indexes of columns holding amounts (right-aligned).</summary>
    public HashSet<int> NumericColumns { get; } = new();
    public List<string[]> Rows { get; } = new();
    public string[]? Totals { get; set; }
    public List<string> Notes { get; } = new();

    public ReportTable Col(string name, bool numeric = false)
    {
        if (numeric) NumericColumns.Add(Columns.Count);
        Columns.Add(name);
        return this;
    }

    public void Add(params object?[] cells) => Rows.Add(cells.Select(Cell).ToArray());
    /// <summary>Adds an emphasised row (opening balance, sub-total).</summary>
    public void AddHighlight(params object?[] cells) { HighlightRows.Add(Rows.Count); Add(cells); }
    public void Total(params object?[] cells) => Totals = cells.Select(Cell).ToArray();

    public ReportTable Fig(string label, long amount, string? note = null, string tone = "None")
    {
        Summary.Add(new ReportFigure(label, Money.Format(amount), note, tone));
        return this;
    }

    public ReportTable Fig(string label, string value, string? note = null, string tone = "None")
    {
        Summary.Add(new ReportFigure(label, value, note, tone));
        return this;
    }

    /// <summary>Report file name without extension, e.g. "Daily Sales Report 2026-12-01 to 2026-12-25".</summary>
    public string FileName(DateOnly from, DateOnly to)
    {
        var name = Title.Split('(')[0].Trim();
        foreach (var c in Path.GetInvalidFileNameChars().Append('&')) name = name.Replace(c, '-');
        return from == to ? $"{name} {from:yyyy-MM-dd}" : $"{name} {from:yyyy-MM-dd} to {to:yyyy-MM-dd}";
    }

    private static string Cell(object? o) => o switch
    {
        null => "",
        long l => Money.Format(l, withSymbol: false),
        DateOnly d => d.ToString("d"),
        _ => o.ToString() ?? ""
    };

    public string ToCsv()
    {
        static string Esc(string s) => s.Contains(',') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(BusinessName)) sb.AppendLine(Esc(BusinessName));
        sb.AppendLine(Esc(Title));
        if (!string.IsNullOrEmpty(Subtitle)) sb.AppendLine(Esc(Subtitle));
        if (Summary.Count > 0)
        {
            foreach (var f in Summary) sb.AppendLine(Esc(f.Label) + "," + Esc(f.Value) + (f.Note != null ? "," + Esc(f.Note) : ""));
            sb.AppendLine();
        }
        sb.AppendLine(string.Join(",", Columns.Select(Esc)));
        foreach (var r in Rows) sb.AppendLine(string.Join(",", r.Select(Esc)));
        if (Totals != null) sb.AppendLine(string.Join(",", Totals.Select(Esc)));
        foreach (var n in Notes) sb.AppendLine(Esc(n));
        return sb.ToString();
    }
}

public enum ReportKind
{
    DailySales,
    ExpenseDetail,
    ExpenseByCategory,
    DailyMoneyOut,
    AccountLedger,
    Drawings,
    CreditorOutstanding,
    SupplierStatement,
    ContraRegister,
    CashReconciliation,
    IncomeExpenseSummary,
    SavingsSummary,
    SavingsStatement,
    SpecialRegister,
    CustomerBalances
}

public class ReportRequest
{
    public ReportKind Kind { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public int? AccountId { get; set; }
    public int? SupplierId { get; set; }
    public bool ByAccountingPeriod { get; set; }
}

/// <summary>Reports from SRS section 7 and 16.8.</summary>
public class ReportService(Db db, BalanceService balances, DashboardService dashboard, ClosingService closing)
{
    public static string Label(ReportKind k) => k switch
    {
        ReportKind.DailySales => "Daily Sales Report",
        ReportKind.ExpenseDetail => "Expense & Expenditure Report",
        ReportKind.ExpenseByCategory => "Expenses by Category",
        ReportKind.DailyMoneyOut => "Daily Money Out",
        ReportKind.AccountLedger => "Cashbook / Bankbook / Account Ledger",
        ReportKind.Drawings => "Drawings Report",
        ReportKind.CreditorOutstanding => "Creditor Outstanding",
        ReportKind.SupplierStatement => "Supplier Ledger / Statement",
        ReportKind.ContraRegister => "Contra Register",
        ReportKind.CashReconciliation => "Cash Reconciliation",
        ReportKind.IncomeExpenseSummary => "Income & Expense Summary",
        ReportKind.SavingsSummary => "Savings Summary",
        ReportKind.SavingsStatement => "Savings Statement (saved & spent)",
        ReportKind.SpecialRegister => "Special Register",
        ReportKind.CustomerBalances => "Customer Balances (Receivables)",
        _ => k.ToString()
    };

    /// <summary>The reports in the order and groups the Reports page lists them, with a one-line description each.</summary>
    public static readonly IReadOnlyList<(ReportKind Kind, string Group, string Description)> Catalogue =
    [
        (ReportKind.IncomeExpenseSummary, "Overview", "Net sales, operating expenses and the business result for the period."),
        (ReportKind.DailySales, "Sales & customers", "Sales for each day, split into cash, bank / UPI and credit, less returns."),
        (ReportKind.CustomerBalances, "Sales & customers", "What each customer still owes from credit sales, as of today."),
        (ReportKind.ExpenseDetail, "Expenses", "Every expense, expenditure and credit purchase with its category, payee and how it was paid."),
        (ReportKind.ExpenseByCategory, "Expenses", "Spending added up by category, largest first."),
        (ReportKind.DailyMoneyOut, "Expenses", "All money paid out each day, split by kind."),
        (ReportKind.Drawings, "Expenses", "Money and goods the owner took for personal use. Not a business expense."),
        (ReportKind.AccountLedger, "Cash & bank", "Every movement in one account with a running balance (cashbook / bankbook)."),
        (ReportKind.ContraRegister, "Cash & bank", "Money moved between your own accounts, including into savings."),
        (ReportKind.CashReconciliation, "Cash & bank", "Daily closings: the cash the books expected against the cash counted."),
        (ReportKind.CreditorOutstanding, "Suppliers", "What you owe each supplier, and how much of it is overdue."),
        (ReportKind.SupplierStatement, "Suppliers", "Bills, payments and credit notes with one supplier, with a running balance."),
        (ReportKind.SavingsStatement, "Savings", "What was saved, spent from savings and moved back, with a running balance."),
        (ReportKind.SavingsSummary, "Savings", "Opening, collected, used and closing balance of each savings account."),
        (ReportKind.SpecialRegister, "Other", "Special entries: loans, advances, carriage, items and memos."),
    ];

    public static string GroupOf(ReportKind k) => Catalogue.First(c => c.Kind == k).Group;
    public static string Describe(ReportKind k) => Catalogue.First(c => c.Kind == k).Description;

    public static bool NeedsAccount(ReportKind k) => k == ReportKind.AccountLedger;
    public static bool NeedsSupplier(ReportKind k) => k == ReportKind.SupplierStatement;
    public static bool SupportsPeriodBasis(ReportKind k) => k is ReportKind.ExpenseByCategory or ReportKind.IncomeExpenseSummary;

    public ReportTable Run(ReportRequest r)
    {
        var t = r.Kind switch
        {
            ReportKind.DailySales => DailySales(r),
            ReportKind.ExpenseDetail => ExpenseDetail(r),
            ReportKind.ExpenseByCategory => ExpenseByCategory(r),
            ReportKind.DailyMoneyOut => DailyMoneyOut(r),
            ReportKind.AccountLedger => AccountLedger(r),
            ReportKind.Drawings => Drawings(r),
            ReportKind.CreditorOutstanding => CreditorOutstanding(r),
            ReportKind.SupplierStatement => SupplierStatement(r),
            ReportKind.ContraRegister => ContraRegister(r),
            ReportKind.CashReconciliation => CashReconciliation(r),
            ReportKind.IncomeExpenseSummary => IncomeExpense(r),
            ReportKind.SavingsSummary => Savings(r),
            ReportKind.SavingsStatement => SavingsStatement(r),
            ReportKind.SpecialRegister => SpecialRegister(r),
            ReportKind.CustomerBalances => Customers(),
            _ => throw new ArgumentOutOfRangeException()
        };
        t.Title = Label(r.Kind);
        t.Group = GroupOf(r.Kind);
        t.Description = Describe(r.Kind);
        if (string.IsNullOrEmpty(t.Subtitle))
            t.Subtitle = r.Kind is ReportKind.CustomerBalances ? "As of today" : $"{r.From:d} to {r.To:d}";
        using var ctx = db.Create();
        var p = ctx.BusinessProfiles.AsNoTracking().FirstOrDefault();
        t.BusinessName = p?.BusinessName ?? "";
        foreach (var line in new[] { p?.Address, Join(" · ", p?.Phone, p?.Email) })
            if (!string.IsNullOrWhiteSpace(line)) t.BusinessDetails.Add(line.Trim());
        t.GeneratedAt = DateTime.Now;
        return t;
    }

    private record Row(int Id, string TxnNo, DateOnly Date, TxnType Type, long Amount, string? Party, string? Description,
        string? Reference, string? Category, Treatment? Treatment, string? Supplier, DrawingType? DrawingType,
        SpecialKind? SpecialKind, string? Item, string? Period, List<LineRow> Lines, string? InvoiceNo = null);
    private record LineRow(int AccountId, string Account, AccountType AccountType, string? Method, long Amount);

    private List<Row> Load(DateOnly from, DateOnly to, params TxnType[] types)
    {
        using var ctx = db.Create();
        var q = ctx.Txns.AsNoTracking().Where(t => t.Status == TxnStatus.Posted && t.Date >= from && t.Date <= to);
        if (types.Length > 0) q = q.Where(t => types.Contains(t.Type));
        return q.OrderBy(t => t.Date).ThenBy(t => t.Id).Select(t => new Row(t.Id, t.TxnNo, t.Date, t.Type, t.Amount, t.Party,
            t.Description, t.Reference, t.Category != null ? t.Category.Name : null,
            t.Category != null ? t.Category.Treatment : null, t.Supplier != null ? t.Supplier.Name : null,
            t.DrawingType, t.SpecialKind, t.Item, t.AccountingPeriod,
            t.Lines.Select(l => new LineRow(l.MoneyAccountId, l.MoneyAccount!.Name, l.MoneyAccount.AccountType,
                l.PaymentMethod != null ? l.PaymentMethod.Name : null, l.Amount)).ToList(), t.InvoiceNo)).ToList();
    }

    /// <summary>"BusinessExpense" → "Business expense".</summary>
    private static string Human<T>(T? value) where T : struct, Enum =>
        value == null ? "" : System.Text.RegularExpressions.Regex.Replace(value.Value.ToString(), "(?<=[a-z])([A-Z])", m => " " + m.Value.ToLowerInvariant());

    private static string Join(string sep, params string?[] parts) => string.Join(sep, parts.Where(x => !string.IsNullOrWhiteSpace(x)));
    private static string Entries(int n) => n == 1 ? "1 entry" : $"{n} entries";

    private static string Accounts(Row r) => string.Join(", ", r.Lines.Select(l => l.Method ?? l.Account).Distinct());

    private ReportTable DailySales(ReportRequest r)
    {
        var t = new ReportTable().Col("Date").Col("Cash", true).Col("Bank / UPI", true).Col("Credit", true)
            .Col("Gross", true).Col("Returns", true).Col("Net Sales", true);
        var rows = Load(r.From, r.To, TxnType.Sale, TxnType.SaleReturn);
        long tc = 0, tb = 0, tcr = 0, tr = 0;
        foreach (var g in rows.GroupBy(x => x.Date))
        {
            var sales = g.Where(x => x.Type == TxnType.Sale).ToList();
            long cash = sales.Sum(s => s.Lines.Where(l => l.AccountType == AccountType.Cash).Sum(l => l.Amount));
            long bank = sales.Sum(s => s.Lines.Where(l => l.AccountType != AccountType.Cash).Sum(l => l.Amount));
            long credit = sales.Sum(s => s.Amount) - cash - bank;
            long ret = g.Where(x => x.Type == TxnType.SaleReturn).Sum(x => x.Amount);
            t.Add(g.Key, cash, bank, credit, cash + bank + credit, ret, cash + bank + credit - ret);
            tc += cash; tb += bank; tcr += credit; tr += ret;
        }
        t.Total("Total", tc, tb, tcr, tc + tb + tcr, tr, tc + tb + tcr - tr);
        var net = tc + tb + tcr - tr;
        var days = rows.Select(x => x.Date).Distinct().Count();
        t.Fig("Net sales", net, tr > 0 ? $"{Money.Format(tc + tb + tcr)} sold, {Money.Format(tr)} returned" : null)
         .Fig("Cash", tc).Fig("Bank / UPI", tb).Fig("On credit", tcr, tcr > 0 ? "not received yet" : null)
         .Fig("Average per day", days == 0 ? 0 : net / days, days == 1 ? "1 day with sales" : $"{days} days with sales");
        return t;
    }

    private ReportTable ExpenseDetail(ReportRequest r)
    {
        var t = new ReportTable().Col("Date").Col("No.").Col("Type").Col("Category").Col("Treatment").Col("Payee / Supplier")
            .Col("Paid From").Col("Period").Col("Description").Col("Amount", true);
        var rows = Load(r.From, r.To, TxnType.Expense, TxnType.Expenditure, TxnType.CreditPurchase);
        foreach (var x in rows)
            t.Add(x.Date, x.TxnNo, TxnTypeInfo.Label(x.Type), x.Category, x.Type == TxnType.Expense ? "Operating" : Human(x.Treatment),
                x.Supplier ?? x.Party, x.Type == TxnType.CreditPurchase ? "On credit" : Accounts(x), x.Period, x.Description, x.Amount);
        t.Total("Total", "", "", "", "", "", "", "", "", rows.Sum(x => x.Amount));
        var operating = rows.Where(x => x.Type == TxnType.Expense || x.Treatment == Treatment.BusinessExpense).Sum(x => x.Amount);
        var top = rows.GroupBy(x => x.Category ?? "(uncategorised)").OrderByDescending(g => g.Sum(x => x.Amount)).FirstOrDefault();
        t.Fig("Total", rows.Sum(x => x.Amount), Entries(rows.Count))
         .Fig("Business expenses", operating, "count against the result")
         .Fig("Bought on credit", rows.Where(x => x.Type == TxnType.CreditPurchase).Sum(x => x.Amount), "owed to suppliers");
        if (top != null) t.Fig("Largest category", top.Key, Money.Format(top.Sum(x => x.Amount)));
        return t;
    }

    private ReportTable ExpenseByCategory(ReportRequest r)
    {
        var t = new ReportTable().Col("Category").Col("Type").Col("Treatment").Col("Entries", true).Col("Amount", true);
        List<Row> rows;
        if (r.ByAccountingPeriod)
        {
            // Load a wider window, then keep rows whose period (or date month) falls within the range.
            var fromP = r.From.ToString("yyyy-MM");
            var toP = r.To.ToString("yyyy-MM");
            rows = Load(r.From.AddYears(-1), r.To.AddYears(1), TxnType.Expense, TxnType.Expenditure, TxnType.CreditPurchase)
                .Where(x => x.Period != null
                    ? string.CompareOrdinal(x.Period, fromP) >= 0 && string.CompareOrdinal(x.Period, toP) <= 0
                    : x.Date >= r.From && x.Date <= r.To).ToList();
            t.Subtitle = $"Basis: accounting period {fromP} to {toP}";
        }
        else
        {
            rows = Load(r.From, r.To, TxnType.Expense, TxnType.Expenditure, TxnType.CreditPurchase);
            t.Subtitle = $"Basis: transaction date {r.From:d} to {r.To:d}";
        }
        foreach (var g in rows.GroupBy(x => (x.Category ?? "(uncategorised)", x.Type)).OrderByDescending(g => g.Sum(x => x.Amount)))
            t.Add(g.Key.Item1, TxnTypeInfo.Label(g.Key.Type), g.First().Type == TxnType.Expense ? "Operating" : Human(g.First().Treatment),
                g.Count().ToString(), g.Sum(x => x.Amount));
        t.Total("Total", "", "", rows.Count.ToString(), rows.Sum(x => x.Amount));
        var total = rows.Sum(x => x.Amount);
        var cats = rows.GroupBy(x => x.Category ?? "(uncategorised)").Select(g => (g.Key, Sum: g.Sum(x => x.Amount))).OrderByDescending(c => c.Sum).ToList();
        t.Fig("Total spent", total, Entries(rows.Count)).Fig("Categories", cats.Count.ToString());
        if (cats.Count > 0)
            t.Fig("Largest", cats[0].Key, $"{Money.Format(cats[0].Sum)} · {(total == 0 ? 0 : cats[0].Sum * 100.0 / total):0}% of the total");
        return t;
    }

    private ReportTable DailyMoneyOut(ReportRequest r)
    {
        var t = new ReportTable().Col("Date").Col("Expense", true).Col("Expenditure", true).Col("Drawing", true)
            .Col("Saving", true).Col("Creditor Pmt", true).Col("Contra", true).Col("Other Pmt", true).Col("Total Paid Out", true);
        var types = new[] { TxnType.Expense, TxnType.Expenditure, TxnType.Drawing, TxnType.Saving, TxnType.CreditorPayment, TxnType.Contra, TxnType.Payment };
        var rows = Load(r.From, r.To, types).Where(x => x.Type != TxnType.Drawing || x.DrawingType != DrawingType.Goods).ToList();
        long S(IEnumerable<Row> rs, TxnType ty) => rs.Where(x => x.Type == ty).Sum(x => x.Amount);
        foreach (var g in rows.GroupBy(x => x.Date))
            t.Add(g.Key, S(g, TxnType.Expense), S(g, TxnType.Expenditure), S(g, TxnType.Drawing), S(g, TxnType.Saving),
                S(g, TxnType.CreditorPayment), S(g, TxnType.Contra), S(g, TxnType.Payment),
                g.Where(x => x.Type != TxnType.Contra).Sum(x => x.Amount));
        t.Total("Total", S(rows, TxnType.Expense), S(rows, TxnType.Expenditure), S(rows, TxnType.Drawing), S(rows, TxnType.Saving),
            S(rows, TxnType.CreditorPayment), S(rows, TxnType.Contra), S(rows, TxnType.Payment), rows.Where(x => x.Type != TxnType.Contra).Sum(x => x.Amount));
        t.Notes.Add("Total Paid Out excludes contra transfers (money moved between your own accounts).");
        var paid = rows.Where(x => x.Type != TxnType.Contra).Sum(x => x.Amount);
        t.Fig("Total paid out", paid, "excludes contra")
         .Fig("Expenses", S(rows, TxnType.Expense) + S(rows, TxnType.Expenditure))
         .Fig("Drawings", S(rows, TxnType.Drawing), "personal")
         .Fig("Saved", S(rows, TxnType.Saving), "set aside")
         .Fig("Paid to suppliers", S(rows, TxnType.CreditorPayment));
        return t;
    }

    private ReportTable AccountLedger(ReportRequest r)
    {
        if (r.AccountId == null) throw new BusinessRuleException("Select an account.");
        using var ctx = db.Create();
        var acc = ctx.MoneyAccounts.AsNoTracking().First(a => a.Id == r.AccountId);
        var t = new ReportTable().Col("Date").Col("No.").Col("Type").Col("Particulars").Col("Receipts", true)
            .Col("Payments", true).Col("Balance", true);
        t.Subtitle = $"{acc.Name} ({acc.AccountType}) — {r.From:d} to {r.To:d}";
        var opening = BalanceService.AccountBalance(ctx, acc.Id, r.From.AddDays(-1));
        if (acc.OpeningDate >= r.From && acc.OpeningDate <= r.To) opening += acc.OpeningBalance;
        t.AddHighlight(r.From, "", "Opening balance", acc.OpeningDate >= r.From && acc.OpeningDate <= r.To ? $"incl. opening entered {acc.OpeningDate:d}" : "", "", "", opening);
        var bal = opening;
        long rin = 0, rout = 0;
        foreach (var x in Load(r.From, r.To).Where(x => x.Lines.Any(l => l.AccountId == acc.Id)))
        {
            var amt = x.Lines.Where(l => l.AccountId == acc.Id).Sum(l => l.Amount);
            bal += amt;
            if (amt > 0) rin += amt; else rout -= amt;
            var other = TxnTypeInfo.IsTransfer(x.Type)
                ? (amt > 0 ? "From " : "To ") + string.Join(", ", x.Lines.Where(l => l.AccountId != acc.Id).Select(l => l.Account))
                : string.Join(" · ", new[] { x.Category, x.Supplier ?? x.Party, x.Description }.Where(s => !string.IsNullOrEmpty(s)));
            t.Add(x.Date, x.TxnNo, TxnTypeInfo.Label(x.Type), other, amt > 0 ? amt : null, amt < 0 ? -amt : null, bal);
        }
        t.Total("Closing", "", "", "", rin, rout, bal);
        t.Fig("Opening", opening).Fig("Money in", rin).Fig("Money out", rout)
         .Fig("Closing", bal, bal == opening ? "no change" : (bal > opening ? "up " : "down ") + Money.Format(Math.Abs(bal - opening)), bal < 0 ? "Bad" : "None");
        return t;
    }

    private ReportTable Drawings(ReportRequest r)
    {
        var t = new ReportTable().Col("Date").Col("No.").Col("Drawing Type").Col("Category").Col("Account").Col("Description").Col("Amount", true);
        var rows = Load(r.From, r.To, TxnType.Drawing);
        foreach (var x in rows)
            t.Add(x.Date, x.TxnNo, Human(x.DrawingType), x.Category, x.DrawingType == DrawingType.Goods ? "Goods / stock" : Accounts(x), x.Description, x.Amount);
        t.Total("Total", "", "", "", "", "", rows.Sum(x => x.Amount));
        t.Notes.Add("Drawings are owner withdrawals and are not included in business operating expenses.");
        t.Fig("Total drawings", rows.Sum(x => x.Amount), Entries(rows.Count))
         .Fig("Cash / bank", rows.Where(x => x.DrawingType != DrawingType.Goods).Sum(x => x.Amount))
         .Fig("Goods / stock", rows.Where(x => x.DrawingType == DrawingType.Goods).Sum(x => x.Amount));
        return t;
    }

    private ReportTable CreditorOutstanding(ReportRequest r)
    {
        var t = new ReportTable().Col("Supplier").Col("Opening", true).Col("Credit Purchases", true).Col("Payments", true)
            .Col("Credit Notes", true).Col("Closing Due", true).Col("Overdue", true);
        var list = balances.GetSupplierBalances(r.From, r.To);
        foreach (var s in list) t.Add(s.Name, s.Opening, s.Purchases, s.Payments, s.CreditNotes, s.Outstanding, s.Overdue);
        t.Total("Total", list.Sum(s => s.Opening), list.Sum(s => s.Purchases), list.Sum(s => s.Payments),
            list.Sum(s => s.CreditNotes), list.Sum(s => s.Outstanding), list.Sum(s => s.Overdue));
        var overdue = list.Sum(s => s.Overdue);
        var top = list.OrderByDescending(s => s.Outstanding).FirstOrDefault(s => s.Outstanding > 0);
        t.Fig("You owe", list.Sum(s => s.Outstanding), $"{list.Count(s => s.Outstanding > 0)} supplier(s)")
         .Fig("Overdue", overdue, overdue > 0 ? "past the due date" : "nothing overdue", overdue > 0 ? "Bad" : "Good")
         .Fig("Bought on credit", list.Sum(s => s.Purchases), "this period")
         .Fig("Paid", list.Sum(s => s.Payments), "this period");
        if (top != null) t.Fig("Largest balance", top.Name, Money.Format(top.Outstanding));
        return t;
    }

    private ReportTable SupplierStatement(ReportRequest r)
    {
        if (r.SupplierId == null) throw new BusinessRuleException("Select a supplier.");
        using var ctx = db.Create();
        var s = ctx.Suppliers.AsNoTracking().First(x => x.Id == r.SupplierId);
        var t = new ReportTable().Col("Date").Col("No.").Col("Type").Col("Invoice / Ref").Col("Due Date").Col("Description")
            .Col("Credit (owed)", true).Col("Debit (paid)", true).Col("Balance", true);
        t.Subtitle = $"{s.Name} — {r.From:d} to {r.To:d}";
        var opening = BalanceService.SupplierOutstanding(ctx, s.Id, r.From.AddDays(-1));
        if (s.OpeningDate >= r.From && s.OpeningDate <= r.To) opening += s.OpeningBalance;
        t.AddHighlight(r.From, "", "Opening balance", "", "", "", "", "", opening);
        var bal = opening;
        long cr = 0, dr = 0;
        var dueDates = ctx.Txns.AsNoTracking().Where(x => x.SupplierId == s.Id).ToDictionary(x => x.Id, x => x.DueDate);
        foreach (var x in Load(r.From, r.To, TxnType.CreditPurchase, TxnType.CreditorPayment, TxnType.SupplierCreditNote)
                     .Where(x => x.Supplier == s.Name))
        {
            var plus = x.Type == TxnType.CreditPurchase;
            bal += plus ? x.Amount : -x.Amount;
            if (plus) cr += x.Amount; else dr += x.Amount;
            var due = dueDates.GetValueOrDefault(x.Id);
            t.Add(x.Date, x.TxnNo, TxnTypeInfo.Label(x.Type), x.InvoiceNo ?? x.Reference, due, x.Description,
                plus ? x.Amount : null, plus ? null : x.Amount, bal);
        }
        t.Total("Closing", "", "", "", "", "", cr, dr, bal);
        t.Fig("Opening", opening).Fig("Bills", cr, "bought on credit").Fig("Paid / credited", dr)
         .Fig("Balance due", bal, bal > 0 ? "you owe" : bal < 0 ? "paid in advance" : "settled", bal > 0 ? "Bad" : "Good");
        return t;
    }

    private ReportTable ContraRegister(ReportRequest r)
    {
        var t = new ReportTable().Col("Date").Col("No.").Col("Type").Col("From Account").Col("To Account").Col("Reference").Col("Amount", true);
        var rows = Load(r.From, r.To, TxnType.Contra, TxnType.Saving);
        foreach (var x in rows)
            t.Add(x.Date, x.TxnNo, TxnTypeInfo.Label(x.Type), x.Lines.FirstOrDefault(l => l.Amount < 0)?.Account,
                x.Lines.FirstOrDefault(l => l.Amount > 0)?.Account, x.Reference, x.Amount);
        t.Total("Total", "", "", "", "", "", rows.Sum(x => x.Amount));
        t.Notes.Add("Contra entries move money between your own accounts and do not affect income or expense.");
        t.Fig("Total moved", rows.Sum(x => x.Amount), Entries(rows.Count))
         .Fig("Between accounts", rows.Where(x => x.Type == TxnType.Contra).Sum(x => x.Amount))
         .Fig("Into savings", rows.Where(x => x.Type == TxnType.Saving).Sum(x => x.Amount));
        return t;
    }

    private ReportTable CashReconciliation(ReportRequest r)
    {
        var t = new ReportTable().Col("Date").Col("Status").Col("Expected Cash", true).Col("Physical Cash", true)
            .Col("Difference", true).Col("Note");
        var list = closing.GetClosings(r.From, r.To);
        foreach (var c in list)
            t.Add(c.ClosingDate, c.IsClosed ? "Closed" : "Reopened", c.ExpectedCash, c.PhysicalCash, c.Difference, c.Notes);
        t.Total("Total", "", "", "", list.Sum(c => c.Difference), "");
        var off = list.Count(c => c.Difference != 0);
        var diff = list.Sum(c => c.Difference);
        t.Fig("Days closed", list.Count(c => c.IsClosed).ToString())
         .Fig("Days not matching", off.ToString(), off == 0 ? "all counts matched" : "cash differed from the books", off == 0 ? "Good" : "Bad")
         .Fig("Net difference", diff, diff > 0 ? "more cash than expected" : diff < 0 ? "less cash than expected" : null, diff == 0 ? "None" : "Bad");
        return t;
    }

    private ReportTable IncomeExpense(ReportRequest r)
    {
        var p = dashboard.GetTotals(r.From, r.To, r.ByAccountingPeriod);
        var t = new ReportTable().Col("Item").Col("Amount", true);
        t.Subtitle = (r.ByAccountingPeriod ? "Basis: accounting period " : "Basis: transaction date ") + $"{r.From:d} to {r.To:d}";
        t.Add("Gross sales (cash + bank/UPI + credit)", p.GrossSales);
        t.Add("   less Sales returns", p.SalesReturns);
        t.AddHighlight("Net sales / income", p.NetSales);
        t.Add("Operating expenses paid", p.Expenses);
        t.Add("Expenditure treated as business expense", p.ExpenditureOperating);
        t.Add("Credit purchases (business expense)", p.CreditPurchasesOperating);
        t.AddHighlight("Total operating expenses", p.OperatingExpenses);
        t.Total("Net operating result", p.BusinessResult);
        t.Notes.Add($"Excluded from operating result: Drawings {Money.Format(p.Drawings)}, Savings {Money.Format(p.Savings)}, " +
                    $"Contra {Money.Format(p.Contra)}, Creditor payments {Money.Format(p.CreditorPayments)}, " +
                    $"Asset/liability/other expenditure {Money.Format(p.Expenditure - p.ExpenditureOperating)}, Other payments {Money.Format(p.OtherPayments)}.");
        t.Notes.Add($"Workbook-style comparison: Total recorded outflow (Saving + Expense + Drawing + Expenditure) = {Money.Format(p.WorkbookTotalOutflow)}; " +
                    $"Sales minus that = {Money.Format(p.WorkbookProfit)}. This is not accounting profit." +
                    (p.WorkbookPaidFromSavings > 0
                        ? $" Expenses and drawings of {Money.Format(p.WorkbookPaidFromSavings)} paid from savings are left out of it, because that money was already counted when it was saved."
                        : ""));
        if (p.SpentFromSavings > 0)
            t.Notes.Add($"Paid from savings this period: {Money.Format(p.SpentFromSavings)} (included above where it is a business expense).");
        var margin = p.NetSales == 0 ? null : $"{p.BusinessResult * 100.0 / p.NetSales:0.#}% of net sales";
        t.Fig(p.BusinessResult >= 0 ? "Profit" : "Loss", p.BusinessResult, margin, p.BusinessResult >= 0 ? "Good" : "Bad")
         .Fig("Net sales", p.NetSales).Fig("Operating expenses", p.OperatingExpenses)
         .Fig("Drawings", p.Drawings, "not an expense").Fig("Saved", p.Savings, "not an expense");
        return t;
    }

    /// <summary>Every movement in and out of the savings accounts with a running balance: what was saved, what was
    /// spent straight from savings (and on what), and what was moved back to cash or bank.</summary>
    private ReportTable SavingsStatement(ReportRequest r)
    {
        using var ctx = db.Create();
        var accounts = ctx.MoneyAccounts.AsNoTracking().Where(a => a.AccountType == AccountType.Savings).OrderBy(a => a.Name).ToList();
        var ids = accounts.Select(a => a.Id).ToHashSet();
        bool many = accounts.Count > 1;
        var t = new ReportTable().Col("Date").Col("No.");
        if (many) t.Col("Savings Account");
        t.Col("What").Col("Category").Col("Details").Col("Saved", true).Col("Spent", true).Col("Withdrawn", true).Col("Balance", true);
        void Row(params object?[] cells) => t.Add(many ? cells : cells.Where((_, i) => i != 2).ToArray());

        long opening = 0;
        foreach (var a in accounts)
        {
            opening += BalanceService.AccountBalance(ctx, a.Id, r.From.AddDays(-1));
            if (a.OpeningDate >= r.From && a.OpeningDate <= r.To) opening += a.OpeningBalance;
        }
        t.HighlightRows.Add(0);
        Row(r.From, "", "", "Opening balance", "", "", null, null, null, opening);

        long bal = opening, saved = 0, spent = 0, withdrawn = 0;
        var byCategory = new Dictionary<string, long>();
        foreach (var x in Load(r.From, r.To))
            foreach (var g in x.Lines.Where(l => ids.Contains(l.AccountId)).GroupBy(l => l.Account))
            {
                var amt = g.Sum(l => l.Amount);
                if (amt == 0) continue;
                bal += amt;
                bool transfer = TxnTypeInfo.IsTransfer(x.Type);
                var others = string.Join(", ", x.Lines.Where(l => !ids.Contains(l.AccountId)).Select(l => l.Account).Distinct());
                string what;
                if (amt > 0)
                {
                    saved += amt;
                    what = x.Type == TxnType.Saving ? "Saved" + (others.Length > 0 ? $" from {others}" : "")
                         : transfer ? $"Moved in from {others}" : $"Received ({TxnTypeInfo.Label(x.Type)})";
                }
                else if (transfer)
                {
                    withdrawn -= amt;
                    what = $"Withdrawn to {others}";
                }
                else
                {
                    spent -= amt;
                    what = $"Spent: {TxnTypeInfo.Label(x.Type)}";
                    var key = x.Category ?? TxnTypeInfo.Label(x.Type);
                    byCategory[key] = byCategory.GetValueOrDefault(key) - amt;
                }
                var details = string.Join(" · ", new[] { x.Supplier ?? x.Party, x.Description }.Where(s => !string.IsNullOrEmpty(s)));
                Row(x.Date, x.TxnNo, g.Key, what, x.Category, details,
                    amt > 0 ? amt : null, amt < 0 && !transfer ? -amt : null, amt < 0 && transfer ? -amt : null, bal);
            }

        t.Totals = (many ? new[] { "Closing", "", "", "", "", "" } : new[] { "Closing", "", "", "", "" })
            .Concat(new[] { saved, spent, withdrawn, bal }.Select(v => Money.Format(v, withSymbol: false))).ToArray();
        t.Notes.Add($"In savings on {r.To:d}: {Money.Format(bal)}. This period: saved {Money.Format(saved)}, spent from savings " +
                    $"{Money.Format(spent)}, moved back to cash/bank {Money.Format(withdrawn)}.");
        if (byCategory.Count > 0)
            t.Notes.Add("Spent from savings by category: " +
                        string.Join(", ", byCategory.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {Money.Format(c.Value)}")) + ".");
        t.Notes.Add("To pay an expense from savings, choose the Savings payment method on the expense. " +
                    "Putting money into savings is not an expense; spending it is counted once, when it is spent.");
        t.Fig("In savings now", bal, $"on {r.To:d MMM yyyy}", bal < 0 ? "Bad" : "None").Fig("Opening", opening)
         .Fig("Saved", saved).Fig("Spent from savings", spent).Fig("Moved back", withdrawn, "to cash / bank");
        return t;
    }

    private ReportTable Savings(ReportRequest r)
    {
        using var ctx = db.Create();
        var accounts = ctx.MoneyAccounts.AsNoTracking().Where(a => a.AccountType == AccountType.Savings).ToList();
        var t = new ReportTable().Col("Savings Account").Col("Opening", true).Col("Collected", true).Col("Used (payments)", true)
            .Col("Transferred Out", true).Col("Closing", true);
        var rows = Load(r.From, r.To);
        long sumOpen = 0, sumIn = 0, sumUsed = 0, sumOut = 0;
        foreach (var a in accounts)
        {
            var opening = BalanceService.AccountBalance(ctx, a.Id, r.From.AddDays(-1));
            if (a.OpeningDate >= r.From && a.OpeningDate <= r.To) opening += a.OpeningBalance;
            var mine = rows.SelectMany(x => x.Lines.Where(l => l.AccountId == a.Id).Select(l => (x.Type, l.Amount))).ToList();
            long collected = mine.Where(m => m.Amount > 0).Sum(m => m.Amount);
            long used = mine.Where(m => m.Amount < 0 && !TxnTypeInfo.IsTransfer(m.Type)).Sum(m => -m.Amount);
            long transferred = mine.Where(m => m.Amount < 0 && TxnTypeInfo.IsTransfer(m.Type)).Sum(m => -m.Amount);
            t.Add(a.Name, opening, collected, used, transferred, opening + collected - used - transferred);
            sumOpen += opening; sumIn += collected; sumUsed += used; sumOut += transferred;
        }
        var closingAll = sumOpen + sumIn - sumUsed - sumOut;
        if (accounts.Count > 1) t.Total("Total", sumOpen, sumIn, sumUsed, sumOut, closingAll);
        t.Fig("Closing balance", closingAll).Fig("Collected", sumIn).Fig("Used", sumUsed, "spent from savings").Fig("Transferred out", sumOut);
        t.Notes.Add("Monthly settlement: run this report for the month being settled. Collected − Used − Transferred Out = remaining balance.");
        t.Notes.Add("Savings contributions are transfers into the savings pool, not expenses.");
        return t;
    }

    private ReportTable SpecialRegister(ReportRequest r)
    {
        var t = new ReportTable().Col("Date").Col("No.").Col("Particular").Col("Classification").Col("Item").Col("Party")
            .Col("Account").Col("Description").Col("Amount", true);
        var rows = Load(r.From, r.To, TxnType.SpecialEntry);
        foreach (var x in rows)
            t.Add(x.Date, x.TxnNo, x.Category, Human(x.SpecialKind), x.Item, x.Party,
                x.Lines.Count == 0 ? "Memo (no money)" : (x.Lines[0].Amount > 0 ? "In: " : "Out: ") + Accounts(x), x.Description, x.Amount);
        t.Total("Total", "", "", "", "", "", "", "", rows.Sum(x => x.Amount));
        var loans = balances.GetLoanBalances();
        t.Fig("Entries", rows.Count.ToString())
         .Fig("Money in", rows.Where(x => x.Lines.Count > 0 && x.Lines[0].Amount > 0).Sum(x => x.Amount))
         .Fig("Money out", rows.Where(x => x.Lines.Count > 0 && x.Lines[0].Amount < 0).Sum(x => x.Amount))
         .Fig("Owed to the business", loans.Where(l => l.Balance > 0).Sum(l => l.Balance), "loans / advances, now")
         .Fig("Business owes", loans.Where(l => l.Balance < 0).Sum(l => -l.Balance), "loans received, now");
        foreach (var lb in loans)
            t.Notes.Add(lb.Balance > 0 ? $"Loan/advance: {lb.Party} owes the business {Money.Format(lb.Balance)}"
                                       : $"Loan/advance: business owes {lb.Party} {Money.Format(-lb.Balance)}");
        return t;
    }

    private ReportTable Customers()
    {
        var t = new ReportTable().Col("Customer").Col("Balance Receivable", true);
        var list = balances.GetCustomerBalances();
        foreach (var c in list) t.Add(c.Party, c.Balance);
        t.Total("Total", list.Sum(c => c.Balance));
        var owing = list.Where(c => c.Balance > 0).ToList();
        t.Fig("Customers owe you", owing.Sum(c => c.Balance), owing.Count == 1 ? "1 customer" : $"{owing.Count} customers");
        if (owing.Count > 0)
        {
            var top = owing.OrderByDescending(c => c.Balance).First();
            t.Fig("Largest balance", top.Party, Money.Format(top.Balance));
        }
        var advance = list.Where(c => c.Balance < 0).Sum(c => -c.Balance);
        if (advance > 0) t.Fig("Paid in advance", advance, "you owe these customers");
        return t;
    }
}
