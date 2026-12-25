using System.ComponentModel;
using BizAccounts.Domain;
using BizAccounts.Services;
using ModelContextProtocol.Server;

namespace BizAccounts.Mcp;

/// <summary>Daily closing: count the cash, close the day, reopen it.</summary>
[McpServerToolType]
public sealed class DayTools(Books b)
{
    private MoneyAccount Cash(string? name) => string.IsNullOrWhiteSpace(name)
        ? b.Master.GetAccounts(activeOnly: true).FirstOrDefault(a => a.AccountType == AccountType.Cash)
          ?? throw new ToolError("There is no active cash account.")
        : b.Account(name);

    [McpServerTool(Name = "get_day_summary", Title = "Day's cash summary", ReadOnly = true), Description(
        "Cash movement for one day: opening cash, cash in, cash out, transfers, expected closing cash, other accounts, and whether the day is closed.")]
    public string GetDaySummary(
        [Description("Day. Default: today")] string? date = null,
        [Description("Cash account. Default: the main cash account")] string? cash_account = null) => Books.Run(() =>
    {
        var acc = Cash(cash_account);
        var s = b.Closing.GetSummary(b.Date(date), acc.Id);
        return new
        {
            date = Books.Iso(s.Date), cash_account = acc.Name, closed = s.IsClosed,
            opening_cash = Books.R(s.OpeningCash), cash_in = Books.R(s.CashReceipts), cash_out = Books.R(s.CashPayments),
            transfers_in = Books.R(s.ContraIn), transfers_out = Books.R(s.ContraOut), expected_closing_cash = Books.R(s.ExpectedClosingCash),
            counted_cash = s.Closing?.PhysicalCash is { } pc ? Books.R(pc) : (decimal?)null,
            difference = s.Closing is { } c ? Books.R(c.Difference) : (decimal?)null,
            closing_notes = s.Closing?.Notes,
            other_accounts = s.OtherAccounts.Select(a => Books.Plain(a))
        };
    });

    [McpServerTool(Name = "close_day", Title = "Close the day"), Description(
        "Close a day after counting the cash. A closed day cannot get new, changed or deleted entries until reopened. " +
        "If the counted cash differs from the expected cash, a note is required and (by default) a cash adjustment entry is made.")]
    public string CloseDay(
        [Description("Day. Default: today")] string? date = null,
        [Description("Cash actually counted, in rupees. Leave out to close without a count.")] decimal? counted_cash = null,
        [Description("Note (required if there is a difference)")] string? notes = null,
        [Description("Post a cash adjustment for any difference (default true)")] bool post_adjustment = true,
        [Description("Cash account. Default: the main cash account")] string? cash_account = null) => Books.Run(() =>
    {
        var acc = Cash(cash_account);
        var day = b.Date(date);
        var r = b.Closing.CloseDay(day, acc.Id, counted_cash is { } c ? Books.Paise(c, "Counted cash") : null, notes, post_adjustment);
        if (r.HasErrors) return new { status = "rejected", saved = false, errors = r.Errors };
        var s = b.Closing.GetSummary(day, acc.Id);
        return new
        {
            status = "closed", saved = true, message = $"{Books.Iso(day)} is closed.",
            expected_cash = Books.R(s.Closing!.ExpectedCash), counted_cash = s.Closing.PhysicalCash is { } pc ? Books.R(pc) : (decimal?)null,
            difference = Books.R(s.Closing.Difference)
        };
    });

    [McpServerTool(Name = "reopen_day", Title = "Reopen a closed day"), Description("Reopen a closed day so its entries can be added or changed. A reason is recorded.")]
    public string ReopenDay(
        [Description("Day to reopen")] string date,
        [Description("Why it is reopened")] string reason) => Books.Run(() =>
    {
        var day = b.Date(date);
        var r = b.Closing.Reopen(day, reason);
        return r.HasErrors ? new { status = "rejected", saved = false, errors = r.Errors }
                           : new { status = "reopened", saved = true, message = $"{Books.Iso(day)} is open again." } as object;
    });
}

/// <summary>Accounts, payment methods, categories, suppliers, business profile and rules.</summary>
[McpServerToolType]
public sealed class SetupTools(Books b)
{
    private static T? Find<T>(IEnumerable<T> all, Func<T, string> name, string key) where T : class =>
        all.FirstOrDefault(x => string.Equals(name(x), key.Trim(), StringComparison.OrdinalIgnoreCase));

    [McpServerTool(Name = "save_account", Title = "Add or change a money account"), Description(
        "Add a money account (cash drawer, bank account, wallet, savings) or change one found by name. Give only what changes.")]
    public string SaveAccount(
        [Description("Account name (existing to change it, new to add it)")] string name,
        [Description("Rename to")] string? new_name = null,
        [Description("Cash, Bank, Wallet, Savings or Other (required for a new account)")] string? type = null,
        [Description("Opening balance in rupees")] decimal? opening_balance = null,
        [Description("Date of the opening balance. Default for a new account: today. Entries before it are refused.")] string? opening_date = null,
        [Description("Active (false hides it from entry forms)")] bool? active = null,
        [Description("Notes")] string? notes = null) => Books.Run(() =>
    {
        var a = Find(b.Master.GetAccounts(), x => x.Name, name);
        bool isNew = a == null;
        a ??= new MoneyAccount { Name = name.Trim(), OpeningDate = b.Clock.Today, AccountType = Books.ParseEnum<AccountType>(type ?? throw new ToolError("Type is required for a new account."), "account type") };
        if (new_name != null) a.Name = new_name;
        if (!isNew && type != null) a.AccountType = Books.ParseEnum<AccountType>(type, "account type");
        if (opening_balance != null) a.OpeningBalance = Money.FromDecimal(opening_balance.Value);
        if (opening_date != null) a.OpeningDate = b.Date(opening_date);
        if (active != null) a.IsActive = active.Value;
        if (notes != null) a.Notes = Books.Clean(notes);
        var saved = b.Master.SaveAccount(a);
        return new
        {
            status = "saved", saved = true, message = $"{(isNew ? "Added" : "Updated")} account '{saved.Name}'.",
            account = new { name = saved.Name, type = saved.AccountType.ToString(), opening_balance = Books.R(saved.OpeningBalance), opening_date = Books.Iso(saved.OpeningDate), active = saved.IsActive, balance = Books.R(b.Balances.GetAccountBalance(saved.Id)) }
        };
    });

    [McpServerTool(Name = "save_payment_method", Title = "Add or change a payment method"), Description(
        "Add a payment method (e.g. PhonePe, Card) or change one found by name, and choose which money account it pays into. " +
        "account 'credit' makes it an unpaid/credit method.")]
    public string SavePaymentMethod(
        [Description("Method name")] string name,
        [Description("Rename to")] string? new_name = null,
        [Description("Money account it goes to, or 'credit' (required for a new method)")] string? account = null,
        [Description("Active")] bool? active = null,
        [Description("Position in lists (lower first)")] int? sort_order = null) => Books.Run(() =>
    {
        var m = Find(b.Master.GetPaymentMethods(), x => x.Name, name);
        bool isNew = m == null;
        if (isNew && account == null) throw new ToolError("Say which account the new method pays into, or 'credit'.");
        m ??= new PaymentMethod { Name = name.Trim(), SortOrder = 100 };
        m.MoneyAccount = null;
        if (new_name != null) m.Name = new_name;
        if (account != null) m.MoneyAccountId = account.Trim().Equals("credit", StringComparison.OrdinalIgnoreCase) ? null : b.Account(account).Id;
        if (active != null) m.IsActive = active.Value;
        if (sort_order != null) m.SortOrder = sort_order.Value;
        var saved = b.Master.SavePaymentMethod(m);
        return new { status = "saved", saved = true, message = $"{(isNew ? "Added" : "Updated")} payment method '{saved.Name}'." };
    });

    [McpServerTool(Name = "save_category", Title = "Add or change a category"), Description(
        "Add a category or change one found by name. Kinds: Income, Expense, Expenditure, Drawing, Saving, Receipt, Payment, Special. " +
        "Expenditure categories have a treatment: BusinessExpense (counts in profit), AssetPurchase, LiabilityPayment, Transfer, Other.")]
    public string SaveCategory(
        [Description("Category name")] string name,
        [Description("Kind (required for a new category; also picks between same-named categories)")] string? kind = null,
        [Description("Rename to")] string? new_name = null,
        [Description("Treatment, for Expenditure categories")] string? treatment = null,
        [Description("Active")] bool? active = null) => Books.Run(() =>
    {
        CategoryKind? k = kind == null ? null : Books.ParseEnum<CategoryKind>(kind, "category kind");
        var matches = b.Master.GetCategories().Where(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase) && (k == null || c.Kind == k)).ToList();
        if (matches.Count > 1) throw new ToolError($"There are several categories named '{name}' ({string.Join(", ", matches.Select(c => c.Kind))}). Give the kind.");
        var c = matches.FirstOrDefault();
        bool isNew = c == null;
        c ??= new Category { Name = name.Trim(), Kind = k ?? throw new ToolError("Kind is required for a new category.") };
        if (new_name != null) c.Name = new_name;
        if (treatment != null) c.Treatment = Books.ParseEnum<Treatment>(treatment, "treatment");
        if (active != null) c.IsActive = active.Value;
        var saved = b.Master.SaveCategory(c);
        return new { status = "saved", saved = true, message = $"{(isNew ? "Added" : "Updated")} {saved.Kind} category '{saved.Name}'." };
    });

    [McpServerTool(Name = "save_supplier", Title = "Add or change a supplier"), Description(
        "Add a supplier (needed before credit purchases and payments to them) or change one found by name. Give only what changes.")]
    public string SaveSupplier(
        [Description("Supplier name")] string name,
        [Description("Rename to")] string? new_name = null,
        [Description("Contact person")] string? contact_person = null,
        [Description("Phone")] string? phone = null,
        [Description("Address")] string? address = null,
        [Description("Notes")] string? notes = null,
        [Description("Amount already owed to them at the opening date, in rupees")] decimal? opening_balance = null,
        [Description("Opening date. Default for a new supplier: today")] string? opening_date = null,
        [Description("Active")] bool? active = null) => Books.Run(() =>
    {
        var s = Find(b.Master.GetSuppliers(), x => x.Name, name);
        bool isNew = s == null;
        s ??= new Supplier { Name = name.Trim(), OpeningDate = b.Clock.Today };
        if (new_name != null) s.Name = new_name;
        if (contact_person != null) s.ContactPerson = Books.Clean(contact_person);
        if (phone != null) s.Phone = Books.Clean(phone);
        if (address != null) s.Address = Books.Clean(address);
        if (notes != null) s.Notes = Books.Clean(notes);
        if (opening_balance != null) s.OpeningBalance = Books.Paise(opening_balance.Value, "Opening balance");
        if (opening_date != null) s.OpeningDate = b.Date(opening_date);
        if (active != null) s.IsActive = active.Value;
        var saved = b.Master.SaveSupplier(s);
        return new { status = "saved", saved = true, message = $"{(isNew ? "Added" : "Updated")} supplier '{saved.Name}'.", owed = Books.R(b.Balances.GetSupplierOutstanding(saved.Id)) };
    });

    [McpServerTool(Name = "update_business_profile", Title = "Change business details"), Description(
        "Change the business name, address, phone, email, currency or financial year. Give only what changes.")]
    public string UpdateBusinessProfile(
        string? business_name = null, string? address = null, string? phone = null, string? email = null,
        [Description("e.g. INR")] string? currency_code = null,
        [Description("e.g. ₹")] string? currency_symbol = null,
        [Description("YYYY-MM-DD")] string? financial_year_start = null,
        [Description("YYYY-MM-DD")] string? financial_year_end = null) => Books.Run(() =>
    {
        var p = b.Master.GetProfile();
        if (business_name != null) p.BusinessName = business_name;
        if (address != null) p.Address = Books.Clean(address);
        if (phone != null) p.Phone = Books.Clean(phone);
        if (email != null) p.Email = Books.Clean(email);
        if (currency_code != null) p.CurrencyCode = currency_code;
        if (currency_symbol != null) p.CurrencySymbol = currency_symbol;
        if (financial_year_start != null) p.FinancialYearStart = b.Date(financial_year_start);
        if (financial_year_end != null) p.FinancialYearEnd = b.Date(financial_year_end);
        b.Master.SaveProfile(p);
        return new { status = "saved", saved = true, message = "Business profile updated. The app shows it after switching pages or restarting." };
    });

    [McpServerTool(Name = "update_settings", Title = "Change rules and backup settings"), Description(
        "Change the app's rules: negative balance (Allow, Warn, Block), supplier overpayment (Warn, Block), backdating warning days, " +
        "and backup settings. Give only what changes.")]
    public string UpdateSettings(
        [Description("Allow, Warn or Block when an account would go below zero")] string? negative_balance_policy = null,
        [Description("Warn or Block when paying a supplier more than owed")] string? overpayment_policy = null,
        [Description("Warn when an entry is dated more than this many days back")] int? backdate_warn_days = null,
        [Description("Back up every morning at 6:00")] bool? morning_backup = null,
        [Description("Back up when the app closes")] bool? auto_backup_on_exit = null,
        [Description("How many automatic backups to keep")] int? backup_retention = null,
        [Description("Extra folder (e.g. USB drive) for automatic backup copies; empty string to stop")] string? external_backup_folder = null) => Books.Run(() =>
    {
        if (backdate_warn_days is < 0) throw new ToolError("Backdate warning days cannot be negative.");
        if (backup_retention is < 1) throw new ToolError("Keep at least 1 backup.");
        var s = b.Settings;
        if (negative_balance_policy != null) s.NegativeBalancePolicy = Books.ParseEnum<NegativeBalancePolicy>(negative_balance_policy, "policy");
        if (overpayment_policy != null) s.OverpaymentPolicy = Books.ParseEnum<OverpaymentPolicy>(overpayment_policy, "policy");
        if (backdate_warn_days != null) s.BackdateWarnDays = backdate_warn_days.Value;
        if (morning_backup != null) s.DailyBackupEnabled = morning_backup.Value;
        if (auto_backup_on_exit != null) s.AutoBackupOnExit = auto_backup_on_exit.Value;
        if (backup_retention != null) s.BackupRetention = backup_retention.Value;
        if (external_backup_folder != null) s.ExternalBackupFolder = Books.Clean(external_backup_folder);
        return new
        {
            status = "saved", saved = true, message = "Settings saved.",
            settings = new
            {
                negative_balance_policy = s.NegativeBalancePolicy.ToString(), overpayment_policy = s.OverpaymentPolicy.ToString(),
                backdate_warn_days = s.BackdateWarnDays, morning_backup = s.DailyBackupEnabled, auto_backup_on_exit = s.AutoBackupOnExit,
                backup_retention = s.BackupRetention, external_backup_folder = s.ExternalBackupFolder
            }
        };
    });
}

/// <summary>Backups, restore and starting again.</summary>
[McpServerToolType]
public sealed class BackupTools(Books b)
{
    private static void RequireAppClosed(string what)
    {
        if (Books.AppIsOpen())
            throw new ToolError($"Close the {AppInfo.Name} app first, then ask again. {what} replaces the whole database, which is not safe while the app has it open.");
    }

    [McpServerTool(Name = "backup_now", Title = "Make a backup"), Description("Make a verified backup copy of the books now, in the backups folder or a folder you name (e.g. a USB drive).")]
    public string BackupNow([Description("Folder to save it in (optional)")] string? folder = null) => Books.Run(() =>
    {
        var file = b.Backup.CreateBackup(string.IsNullOrWhiteSpace(folder) ? null : folder.Trim());
        return new { status = "saved", saved = true, message = "Backup created and verified.", file };
    });

    [McpServerTool(Name = "list_backups", Title = "List backups", ReadOnly = true), Description(
        "List backups, newest first: daily_ (6:00 morning), auto_ (on closing the app), manual_, predelete_ / prerestore_ (safety copies).")]
    public string ListBackups([Description("Most to list (default 20)")] int limit = 20) => Books.Run(() => new
    {
        folder = b.Backup.BackupFolder,
        backups = b.Backup.ListBackups().Take(Math.Clamp(limit, 1, 500)).Select(x => new
        {
            file = x.Path, name = Path.GetFileName(x.Path), created = x.CreatedAt.ToString("yyyy-MM-dd HH:mm"), size_kb = x.SizeBytes / 1024
        })
    });

    [McpServerTool(Name = "restore_backup", Title = "Restore a backup", Destructive = true), Description(
        "Replace ALL current data with a backup. A safety copy of the current data is made first. Only when the user explicitly asks. " +
        "The app must be closed.")]
    public string RestoreBackup([Description("Full path of the backup file (from list_backups)")] string file) => Books.Run(() =>
    {
        RequireAppClosed("Restoring");
        var path = Path.GetFullPath(file.Trim());
        if (!File.Exists(path)) throw new ToolError($"No backup file at {path}.");
        var safety = b.Backup.Restore(path);
        return new { status = "restored", saved = true, message = "Backup restored and verified.", previous_data_saved_as = safety };
    });

    [McpServerTool(Name = "delete_all_data", Title = "Delete all data", Destructive = true), Description(
        "Erase EVERYTHING (all entries, suppliers, accounts, categories, settings) and start with empty books, as on first install. " +
        "A safety backup is made first and existing backups are kept. Only when the user explicitly asks for it; warn them first and " +
        "have them type DELETE. The app must be closed.")]
    public string DeleteAllData([Description("Must be exactly DELETE, typed by the user to confirm")] string confirm_text) => Books.Run(() =>
    {
        if (confirm_text?.Trim() != "DELETE") throw new ToolError("Nothing was deleted. The user must confirm by typing DELETE exactly.");
        RequireAppClosed("Deleting all data");
        var safety = b.Backup.EraseAllData(b.Clock.Today);
        return new { status = "deleted", saved = true, message = "All data deleted. The books are empty.", deleted_data_saved_as = safety };
    });
}
