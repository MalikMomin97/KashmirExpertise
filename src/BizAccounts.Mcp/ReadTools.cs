using System.ComponentModel;
using BizAccounts.Domain;
using BizAccounts.Services;
using ModelContextProtocol.Server;

namespace BizAccounts.Mcp;

/// <summary>Looking things up. None of these change the books.</summary>
[McpServerToolType]
public sealed class ReadTools(Books b)
{
    private const string TotalsNote =
        "business_result = net sales minus operating expenses (savings, drawings, transfers and supplier payments are not expenses). " +
        "workbook_profit reproduces the owner's old spreadsheet (it subtracts savings and drawings too) and is for comparison only.";

    [McpServerTool(Name = "get_overview", Title = "Business overview", ReadOnly = true), Description(
        "Start here: today's date, whether today is closed, today's and this month's sales and expenses, account balances, " +
        "what suppliers are owed and what customers owe.")]
    public string GetOverview() => Books.Run(() =>
    {
        var today = b.Clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var month = b.Dashboard.Get(monthStart, today);
        var profile = b.Master.GetProfile();
        return new
        {
            business = profile.BusinessName,
            app = AppInfo.Name,
            today = Books.Iso(today),
            weekday = today.DayOfWeek.ToString(),
            currency = profile.CurrencyCode,
            today_is_closed = b.Closing.GetClosings(today, today).Any(c => c.IsClosed),
            today_totals = Totals(b.Dashboard.GetTotals(today, today)),
            this_month = new { from = Books.Iso(monthStart), to = Books.Iso(today), totals = Totals(month.Totals) },
            accounts = month.Balances.Select(a => new { name = a.Name, type = a.Type.ToString(), balance = Books.R(a.Balance) }),
            savings = new
            {
                balance = Books.R(month.SavingsBalance),
                saved_this_month = Books.R(month.Totals.Savings),
                spent_from_savings_this_month = Books.R(month.Totals.SpentFromSavings)
            },
            owed_to_suppliers = Books.R(month.CreditorOutstanding),
            overdue_to_suppliers = Books.R(month.CreditorOverdue),
            owed_by_customers = Books.R(month.CustomerReceivable),
            note = TotalsNote
        };
    });

    [McpServerTool(Name = "get_setup", Title = "Accounts, methods, categories, suppliers, settings", ReadOnly = true), Description(
        "Lists the exact names to use: money accounts (with balances), payment methods (and which account each pays into; " +
        "'credit' means unpaid), categories by kind, suppliers (with what is owed), business profile and settings.")]
    public string GetSetup([Description("Also list inactive items")] bool include_inactive = false) => Books.Run(() =>
    {
        var p = b.Master.GetProfile();
        var owed = b.Balances.GetSupplierBalances(includeInactive: true).ToDictionary(s => s.SupplierId, s => s.Outstanding);
        return new
        {
            business_profile = new
            {
                business_name = p.BusinessName, address = p.Address, phone = p.Phone, email = p.Email,
                currency_code = p.CurrencyCode, currency_symbol = p.CurrencySymbol,
                financial_year_start = Books.Iso(p.FinancialYearStart), financial_year_end = Books.Iso(p.FinancialYearEnd)
            },
            accounts = b.Master.GetAccounts().Where(a => include_inactive || a.IsActive).Select(a => new
            {
                name = a.Name, type = a.AccountType.ToString(), balance = Books.R(b.Balances.GetAccountBalance(a.Id)),
                opening_balance = Books.R(a.OpeningBalance), opening_date = Books.Iso(a.OpeningDate), active = a.IsActive, notes = a.Notes
            }),
            payment_methods = b.Master.GetPaymentMethods().Where(m => include_inactive || m.IsActive).Select(m => new
            {
                name = m.Name, account = m.MoneyAccount?.Name ?? "credit (unpaid)", active = m.IsActive
            }),
            categories = b.Master.GetCategories().Where(c => include_inactive || c.IsActive).GroupBy(c => c.Kind)
                .ToDictionary(g => g.Key.ToString(), g => g.Select(c => c.Kind is CategoryKind.Expenditure
                    ? $"{c.Name} ({c.Treatment}){(c.IsActive ? "" : " [inactive]")}"
                    : c.Name + (c.IsActive ? "" : " [inactive]"))),
            suppliers = b.Master.GetSuppliers().Where(s => include_inactive || s.IsActive).Select(s => new
            {
                name = s.Name, owed = Books.R(owed.GetValueOrDefault(s.Id)), contact_person = s.ContactPerson, phone = s.Phone, active = s.IsActive
            }),
            settings = new
            {
                negative_balance_policy = b.Settings.NegativeBalancePolicy.ToString(),
                overpayment_policy = b.Settings.OverpaymentPolicy.ToString(),
                backdate_warn_days = b.Settings.BackdateWarnDays,
                morning_backup = b.Settings.DailyBackupEnabled,
                auto_backup_on_exit = b.Settings.AutoBackupOnExit,
                backup_retention = b.Settings.BackupRetention,
                external_backup_folder = b.Settings.ExternalBackupFolder
            },
            entry_types = Enum.GetValues<TxnType>().Select(t => $"{TxnTypeInfo.Label(t)} ({TxnTypeInfo.Prefix(t)})"),
            reports = Enum.GetValues<ReportKind>().Select(k => $"{k}: {ReportService.Label(k)}"),
            data_folder = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(b.Db.DbPath)))
        };
    });

    [McpServerTool(Name = "search_entries", Title = "Find entries", ReadOnly = true), Description(
        "Find saved entries by date range, type, text (matches number, party, note, reference, invoice), category, account, supplier or amount. " +
        "Newest first. Leave everything out to list the latest entries.")]
    public string SearchEntries(
        [Description("From date (inclusive)")] string? from = null,
        [Description("To date (inclusive)")] string? to = null,
        [Description("Entry type(s), comma separated, e.g. 'Sale' or 'Expense, Expenditure' or prefixes like SAL")] string? type = null,
        [Description("Text to look for")] string? text = null,
        [Description("Category name")] string? category = null,
        [Description("Money account name")] string? account = null,
        [Description("Supplier name")] string? supplier = null,
        [Description("Minimum amount in rupees")] decimal? min_amount = null,
        [Description("Maximum amount in rupees")] decimal? max_amount = null,
        [Description("Include voided entries")] bool include_voided = false,
        [Description("Most rows to return (default 50, max 500)")] int limit = 50) => Books.Run(() =>
    {
        var f = new TxnFilter
        {
            From = b.OptDate(from), To = b.OptDate(to), Text = Books.Clean(text), IncludeVoided = include_voided,
            Types = string.IsNullOrWhiteSpace(type) ? null : type.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Books.ParseType).ToList(),
            CategoryId = string.IsNullOrWhiteSpace(category) ? null : Books.Pick(b.Master.GetCategories(), c => c.Name, category, "category").Id,
            AccountId = string.IsNullOrWhiteSpace(account) ? null : Books.Pick(b.Master.GetAccounts(), a => a.Name, account, "account").Id,
            SupplierId = string.IsNullOrWhiteSpace(supplier) ? null : Books.Pick(b.Master.GetSuppliers(), s => s.Name, supplier, "supplier").Id,
            MinAmount = min_amount is { } mn ? Books.Paise(mn) : null,
            MaxAmount = max_amount is { } mx ? Books.Paise(mx) : null,
            Limit = 5000
        };
        var rows = b.Query.Search(f);
        var shown = rows.Take(Math.Clamp(limit, 1, 500)).ToList();
        return new
        {
            found = rows.Count,
            shown = shown.Count,
            total_amount = Books.R(rows.Where(r => r.Status == TxnStatus.Posted).Sum(r => r.Amount)),
            entries = shown.Select(r => new
            {
                txn_no = r.TxnNo, date = Books.Iso(r.Date), type = TxnTypeInfo.Label(r.Type), amount = Books.R(r.Amount),
                status = r.Status == TxnStatus.Voided ? "Voided" : null, category = r.Category, supplier = r.Supplier, party = r.Party,
                description = r.Description, reference = r.Reference, accounts = r.Accounts
            })
        };
    });

    [McpServerTool(Name = "get_savings", Title = "Savings: balance, saved and spent", ReadOnly = true), Description(
        "How much is in savings, what was saved, and what was spent straight from savings (by category, with each entry) " +
        "for a date range, with a running balance.")]
    public string GetSavings(
        [Description("From date. Default: first day of this month")] string? from = null,
        [Description("To date. Default: today")] string? to = null,
        [Description("Most entries to list (default 100)")] int max_rows = 100) => Books.Run(() =>
    {
        var today = b.Clock.Today;
        var f = b.Date(from, new DateOnly(today.Year, today.Month, 1));
        var t = b.Date(to);
        if (t < f) throw new ToolError("'to' is before 'from'.");
        var table = b.Reports.Run(new ReportRequest { Kind = ReportKind.SavingsStatement, From = f, To = t });
        var totals = b.Dashboard.GetTotals(f, t);
        return new
        {
            from = Books.Iso(f), to = Books.Iso(t),
            in_savings_now = Books.R(b.Balances.GetAccountBalances(t).Where(a => a.Type == AccountType.Savings).Sum(a => a.Balance)),
            saved = Books.R(totals.Savings),
            spent_from_savings = Books.R(totals.SpentFromSavings),
            columns = table.Columns,
            entries = table.Rows.Take(Math.Clamp(max_rows, 1, 5000)),
            totals = table.Totals,
            notes = table.Notes
        };
    });

    [McpServerTool(Name = "get_entry", Title = "Show one entry", ReadOnly = true), Description(
        "Full details of one entry: money lines, items, credit part, and its change history.")]
    public string GetEntry([Description("Entry number, e.g. EXP-000004")] string txn_no) =>
        Books.Run(() => b.Entry(b.FindRow(txn_no).Id, history: true));

    [McpServerTool(Name = "get_totals", Title = "Totals for a period", ReadOnly = true), Description(
        "Sales, returns, receipts, expenses, drawings, savings, supplier payments and the business result for a date range " +
        "(e.g. a day, a month or the year).")]
    public string GetTotals(
        [Description("From date (inclusive)")] string from,
        [Description("To date (inclusive). Default: today")] string? to = null,
        [Description("Group by accounting period (YYYY-MM) instead of the entry date")] bool by_accounting_period = false) => Books.Run(() =>
    {
        var f = b.Date(from);
        var t = b.Date(to);
        if (t < f) throw new ToolError("'to' is before 'from'.");
        return new { from = Books.Iso(f), to = Books.Iso(t), totals = Totals(b.Dashboard.GetTotals(f, t, by_accounting_period)), note = TotalsNote };
    });

    [McpServerTool(Name = "get_balances", Title = "Balances", ReadOnly = true), Description(
        "Balances of money accounts (optionally as of a date), what each supplier is owed, what each customer owes, and loan balances.")]
    public string GetBalances([Description("Account balances as of this date. Default: today")] string? as_of = null) => Books.Run(() => new
    {
        as_of = Books.Iso(b.Date(as_of)),
        accounts = b.Balances.GetAccountBalances(b.Date(as_of)).Select(a => new { name = a.Name, type = a.Type.ToString(), balance = Books.R(a.Balance) }),
        suppliers = b.Balances.GetSupplierBalances().Where(s => s.Outstanding != 0 || s.Purchases != 0)
            .Select(s => Books.Plain(s, nameof(SupplierBalance.Opening), nameof(SupplierBalance.Purchases), nameof(SupplierBalance.Payments),
                nameof(SupplierBalance.CreditNotes), nameof(SupplierBalance.Outstanding), nameof(SupplierBalance.Overdue))),
        customers_owe = b.Balances.GetCustomerBalances().Where(c => c.Balance != 0).Select(c => new { customer = c.Party, owes = Books.R(c.Balance) }),
        loans = b.Balances.GetLoanBalances().Where(c => c.Balance != 0).Select(c => new { party = c.Party, balance = Books.R(c.Balance) }),
        loans_note = "Loan balance: positive = they owe the business; negative = the business owes them."
    });

    [McpServerTool(Name = "run_report", Title = "Run a report", ReadOnly = true), Description(
        "Run one of the app's reports as a table: DailySales, ExpenseDetail, ExpenseByCategory, DailyMoneyOut, AccountLedger (needs account), " +
        "Drawings, CreditorOutstanding, SupplierStatement (needs supplier), ContraRegister, CashReconciliation, IncomeExpenseSummary, " +
        "SavingsSummary, SavingsStatement, SpecialRegister, CustomerBalances. Returns its key figures (summary) and rows. " +
        "Optionally save it as a PDF (letterhead, key figures, table, page numbers) and/or a CSV file.")]
    public string RunReport(
        [Description("Report name, e.g. DailySales or 'Income & Expense Summary'")] string report,
        [Description("From date. Default: first day of this month")] string? from = null,
        [Description("To date. Default: today")] string? to = null,
        [Description("Account name, for AccountLedger")] string? account = null,
        [Description("Supplier name, for SupplierStatement")] string? supplier = null,
        [Description("Use accounting periods (ExpenseByCategory, IncomeExpenseSummary)")] bool by_accounting_period = false,
        [Description("Full path of a .pdf file to save the report to (optional), e.g. C:\\Users\\me\\Desktop\\sales.pdf")] string? save_pdf_to = null,
        [Description("Full path of a .csv file to save the report to (optional)")] string? save_csv_to = null,
        [Description("Most rows to return in the answer (default 200)")] int max_rows = 200) => Books.Run(() =>
    {
        var kind = Enum.GetValues<ReportKind>().FirstOrDefault(k => string.Equals(ReportService.Label(k), report.Trim(), StringComparison.OrdinalIgnoreCase), (ReportKind)(-1));
        if ((int)kind == -1) kind = Books.ParseEnum<ReportKind>(report, "report");
        var today = b.Clock.Today;
        var req = new ReportRequest
        {
            Kind = kind, From = b.Date(from, new DateOnly(today.Year, today.Month, 1)), To = b.Date(to), ByAccountingPeriod = by_accounting_period,
            AccountId = ReportService.NeedsAccount(kind) ? Books.Pick(b.Master.GetAccounts(), a => a.Name, account, "account").Id : null,
            SupplierId = ReportService.NeedsSupplier(kind) ? Books.Pick(b.Master.GetSuppliers(), s => s.Name, supplier, "supplier").Id : null
        };
        var table = b.Reports.Run(req);
        string? saved = null, savedPdf = null;
        if (!string.IsNullOrWhiteSpace(save_csv_to))
        {
            saved = Path.GetFullPath(save_csv_to.Trim());
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            File.WriteAllText(saved, table.ToCsv(), new System.Text.UTF8Encoding(true));
        }
        if (!string.IsNullOrWhiteSpace(save_pdf_to))
        {
            savedPdf = Path.GetFullPath(save_pdf_to.Trim());
            if (!savedPdf.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) savedPdf += ".pdf";
            ReportPdf.Save(table, savedPdf);
        }
        return new
        {
            title = table.Title, group = table.Group, description = table.Description, subtitle = table.Subtitle,
            summary = table.Summary.Select(f => new { f.Label, f.Value, f.Note }),
            columns = table.Columns,
            row_count = table.Rows.Count, rows = table.Rows.Take(Math.Clamp(max_rows, 1, 5000)), totals = table.Totals,
            notes = table.Notes.Count > 0 ? table.Notes : null, saved_pdf = savedPdf, saved_csv = saved
        };
    });

    [McpServerTool(Name = "get_audit_log", Title = "Change history", ReadOnly = true), Description(
        "Who changed what and when (entries posted, edited, voided; days closed; settings changed). Changes made through these tools show '(AI agent)'.")]
    public string GetAuditLog(
        [Description("From date. Default: 7 days ago")] string? from = null,
        [Description("To date. Default: today")] string? to = null,
        [Description("Most rows (default 100)")] int limit = 100) => Books.Run(() =>
    {
        var rows = b.Query.GetAuditLog(b.Date(from, b.Clock.Today.AddDays(-7)), b.Date(to));
        return new
        {
            found = rows.Count,
            changes = rows.Take(Math.Clamp(limit, 1, 1000)).Select(a => new
            {
                at = a.ChangedAt.ToString("yyyy-MM-dd HH:mm"), action = a.Action, by = a.User, before = a.OldValue, after = a.NewValue
            })
        };
    });

    public static Dictionary<string, object?> Totals(PeriodTotals t) => Books.Plain(t);
}
