using BizAccounts.Data;
using BizAccounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Services;

/// <summary>One payment portion of a transaction (FR-011, FR-112). The method maps to a money account;
/// a method with no account (Credit) records an unpaid portion.</summary>
public class PaymentPart
{
    public int PaymentMethodId { get; set; }
    public long Amount { get; set; }
}

public class SaleItemDraft
{
    public string Description { get; set; } = "";
    public long QuantityMilli { get; set; } = 1000;
    public long Rate { get; set; }
    public long Discount { get; set; }
    public long LineTotal => QuantityMilli * Rate / 1000 - Discount;
}

/// <summary>Everything the user enters for a new transaction. Which fields apply depends on Type.</summary>
public class TxnDraft
{
    public TxnType Type { get; set; }
    public DateOnly Date { get; set; }
    public string? AccountingPeriod { get; set; }
    public long Amount { get; set; }
    public string? Description { get; set; }
    public string? Reference { get; set; }
    public string? Party { get; set; }
    public int? CategoryId { get; set; }
    public int? SupplierId { get; set; }
    public string? InvoiceNo { get; set; }
    public DateOnly? DueDate { get; set; }
    public DrawingType? DrawingType { get; set; }
    public SpecialKind? SpecialKind { get; set; }
    public string? Item { get; set; }
    public int? OriginalTxnId { get; set; }

    public List<PaymentPart> Payments { get; set; } = new();
    public List<SaleItemDraft> Items { get; set; } = new();

    /// <summary>For Contra / Saving.</summary>
    public int? FromAccountId { get; set; }
    public int? ToAccountId { get; set; }

    /// <summary>For SpecialEntry / CashAdjustment: true when money comes in.</summary>
    public bool MoneyIn { get; set; }
}

public class PostingService(Db db, IClock clock)
{
    /// <summary>Validates and posts a transaction atomically (NFR-003). If warnings are raised and
    /// <paramref name="confirmWarnings"/> is false, nothing is saved and the warnings are returned.</summary>
    public OpResult Post(TxnDraft d, bool confirmWarnings = false) => Save(null, d, confirmWarnings);

    /// <summary>Replaces everything about a posted transaction (amount, date, accounts, items, party…) with the draft,
    /// keeping its id and number (a new number only if the type changes). The same rules as a new entry apply,
    /// with the old version left out of balance and duplicate checks. History records before and after.</summary>
    public OpResult Update(int txnId, TxnDraft d, bool confirmWarnings = false) => Save(txnId, d, confirmWarnings);

    private OpResult Save(int? editId, TxnDraft d, bool confirmWarnings)
    {
        using var ctx = db.Create();
        using var tx = ctx.Database.BeginTransaction();
        var r = new OpResult();

        Txn? old = null;
        object? before = null;
        if (editId != null)
        {
            old = ctx.Txns.Include(x => x.Lines).Include(x => x.Items).FirstOrDefault(x => x.Id == editId);
            if (old == null) return OpResult.Fail("Transaction not found.");
            if (old.Status == TxnStatus.Voided) return OpResult.Fail("A voided transaction cannot be edited.");
            if (old.Type == TxnType.CashAdjustment)
                return OpResult.Fail("A cash adjustment is made by Daily Closing. Delete it and close the day again instead.");
            if (ctx.DailyClosings.Any(c => c.ClosingDate == old.Date && c.IsClosed))
                return OpResult.Fail($"{old.Date:d} is closed. Reopen the day in Daily Closing before editing its transactions.");
            if (ctx.Txns.Any(x => x.OriginalTxnId == old.Id && x.Status == TxnStatus.Posted))
                return OpResult.Fail("This sale has returns linked to it. Delete or void the returns first.");

            // Hide the old version inside this database transaction, so balance, duplicate and
            // overpayment checks see the books as if it was never entered. Rolled back unless saved.
            before = Snapshot(old);
            old.Status = TxnStatus.Voided;
            ctx.SaveChanges();
        }

        Normalize(d);
        var lines = BuildLines(ctx, d, r);
        if (r.HasErrors) return r;

        ValidateCommon(ctx, d, lines, r);
        ValidateByType(ctx, d, lines, r);
        if (r.HasErrors) return r;
        if (r.Warnings.Count > 0 && !confirmWarnings) return r;

        var now = clock.Now;
        var items = d.Items.Select(i => new SaleItem
        {
            Description = i.Description, QuantityMilli = i.QuantityMilli, Rate = i.Rate,
            Discount = i.Discount, LineTotal = i.LineTotal
        }).ToList();

        Txn txn;
        if (old == null)
        {
            txn = new Txn { TxnNo = NextNumber(ctx, d.Type), CreatedAt = now };
            ctx.Txns.Add(txn);
        }
        else
        {
            txn = old;
            ctx.TxnLines.RemoveRange(old.Lines);
            ctx.SaleItems.RemoveRange(old.Items);
            if (TxnTypeInfo.Prefix(old.Type) != TxnTypeInfo.Prefix(d.Type)) txn.TxnNo = NextNumber(ctx, d.Type);
        }
        txn.Date = d.Date;
        txn.AccountingPeriod = d.AccountingPeriod;
        txn.Type = d.Type;
        txn.Status = TxnStatus.Posted;
        txn.Amount = d.Amount;
        txn.Description = d.Description;
        txn.Reference = d.Reference;
        txn.Party = d.Party;
        txn.CategoryId = d.CategoryId;
        txn.SupplierId = d.SupplierId;
        txn.InvoiceNo = d.InvoiceNo;
        txn.DueDate = d.DueDate;
        txn.DrawingType = d.Type == TxnType.Drawing ? d.DrawingType ?? DrawingType.Cash : null;
        txn.SpecialKind = d.Type == TxnType.SpecialEntry ? d.SpecialKind ?? SpecialKind.Memo : null;
        txn.Item = d.Item;
        txn.OriginalTxnId = d.OriginalTxnId;
        txn.UpdatedAt = now;
        txn.Lines = lines;
        txn.Items = items;
        ctx.SaveChanges();
        Audit.Write(ctx, clock, "Txn", txn.Id, old == null ? "Post" : "Edit", before, Snapshot(txn));
        ctx.SaveChanges();
        tx.Commit();

        r.Saved = true;
        r.Txn = txn;
        return r;
    }

    private static void Normalize(TxnDraft d)
    {
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        d.Description = Clean(d.Description);
        d.Reference = Clean(d.Reference);
        d.Party = Clean(d.Party);
        d.InvoiceNo = Clean(d.InvoiceNo);
        d.Item = Clean(d.Item);
        d.AccountingPeriod = Clean(d.AccountingPeriod);
        d.Items = d.Items.Where(i => !string.IsNullOrWhiteSpace(i.Description) || i.Rate != 0).ToList();
        if (d.Items.Count > 0) d.Amount = d.Items.Sum(i => i.LineTotal);
        d.Payments = d.Payments.Where(p => p.Amount != 0).ToList();
    }

    /// <summary>Turns payment parts / transfer accounts into signed money-account lines.</summary>
    private static List<TxnLine> BuildLines(AppDbContext ctx, TxnDraft d, OpResult r)
    {
        var lines = new List<TxnLine>();
        if (TxnTypeInfo.IsTransfer(d.Type))
        {
            if (d.Payments.Count > 0) r.Errors.Add("Transfers use From/To accounts, not payment methods.");
            if (d.FromAccountId == null) r.Errors.Add("Select the source (From) account.");
            if (d.ToAccountId == null) r.Errors.Add("Select the destination (To) account.");
            if (d.FromAccountId != null && d.FromAccountId == d.ToAccountId)
                r.Errors.Add("Source and destination accounts must be different."); // FR-063
            if (r.HasErrors) return lines;
            lines.Add(new TxnLine { MoneyAccountId = d.FromAccountId!.Value, Amount = -d.Amount });
            lines.Add(new TxnLine { MoneyAccountId = d.ToAccountId!.Value, Amount = d.Amount });
            return lines;
        }

        int sign = d.Type switch
        {
            _ when TxnTypeInfo.IsInflow(d.Type) => 1,
            _ when TxnTypeInfo.IsOutflow(d.Type) => -1,
            TxnType.SpecialEntry or TxnType.CashAdjustment => d.MoneyIn ? 1 : -1,
            _ => 0 // CreditPurchase / SupplierCreditNote: no money moves
        };

        if (sign == 0)
        {
            if (d.Payments.Count > 0) r.Errors.Add($"{TxnTypeInfo.Label(d.Type)} does not move money; remove the payment.");
            return lines;
        }

        var methodIds = d.Payments.Select(p => p.PaymentMethodId).Distinct().ToList();
        var methods = ctx.PaymentMethods.AsNoTracking().Where(m => methodIds.Contains(m.Id)).ToDictionary(m => m.Id);
        foreach (var p in d.Payments)
        {
            if (p.Amount < 0) { r.Errors.Add("Payment amounts must be greater than zero."); continue; }
            if (!methods.TryGetValue(p.PaymentMethodId, out var m)) { r.Errors.Add("Unknown payment method."); continue; }
            if (!m.IsActive) r.Errors.Add($"Payment method '{m.Name}' is inactive.");
            if (m.MoneyAccountId == null)
            {
                // Credit portion: only meaningful for sales and sales returns.
                if (d.Type is not (TxnType.Sale or TxnType.SaleReturn))
                    r.Errors.Add(d.Type is TxnType.Expense or TxnType.Expenditure
                        ? "To record an expense on credit, use Creditors → Credit Purchase."
                        : $"'{m.Name}' cannot be used for {TxnTypeInfo.Label(d.Type)}.");
                continue;
            }
            lines.Add(new TxnLine { MoneyAccountId = m.MoneyAccountId.Value, PaymentMethodId = m.Id, Amount = sign * p.Amount });
        }
        return lines;
    }

    private void ValidateCommon(AppDbContext ctx, TxnDraft d, List<TxnLine> lines, OpResult r)
    {
        var today = clock.Today;
        bool memoOnly = d.Type == TxnType.SpecialEntry && lines.Count == 0;

        if (d.Amount < 0 || (d.Amount == 0 && !memoOnly))
            r.Errors.Add("Amount must be greater than zero.");
        if (d.Date == default) r.Errors.Add("Date is required.");
        if (d.Date > today) r.Errors.Add("Transaction date cannot be in the future.");

        if (d.AccountingPeriod != null &&
            !DateOnly.TryParseExact(d.AccountingPeriod + "-01", "yyyy-MM-dd", out _))
            r.Errors.Add("Accounting period must be in the form YYYY-MM.");

        // Payment parts must add up to the total (split payments, FR-112).
        if (!TxnTypeInfo.IsTransfer(d.Type) && d.Payments.Count > 0 && d.Payments.Sum(p => p.Amount) != d.Amount)
            r.Errors.Add($"Payment portions ({Money.Format(d.Payments.Sum(p => p.Amount))}) must equal the total ({Money.Format(d.Amount)}).");

        // Closed day (FR-073).
        if (ctx.DailyClosings.Any(c => c.ClosingDate == d.Date && c.IsClosed))
            r.Errors.Add($"{d.Date:d} has been closed. Reopen the day in Daily Closing before posting to it.");

        // Accounts must be active and the date on/after their opening date.
        var accIds = lines.Select(l => l.MoneyAccountId).Distinct().ToList();
        var accounts = ctx.MoneyAccounts.AsNoTracking().Where(a => accIds.Contains(a.Id)).ToDictionary(a => a.Id);
        foreach (var id in accIds)
        {
            if (!accounts.TryGetValue(id, out var a)) { r.Errors.Add("Unknown money account."); continue; }
            if (!a.IsActive) r.Errors.Add($"Account '{a.Name}' is inactive.");
            if (d.Date < a.OpeningDate) r.Errors.Add($"Date is before the opening date of '{a.Name}' ({a.OpeningDate:d}).");
        }
        if (r.HasErrors) return;

        // Unusual backdating / outside financial year (SRS 12).
        var warnDays = SettingsService.GetInt(ctx, "BackdateWarnDays", 7);
        if (d.Date < today.AddDays(-warnDays)) r.Warnings.Add($"This entry is backdated by {today.DayNumber - d.Date.DayNumber} days.");
        var profile = ctx.BusinessProfiles.AsNoTracking().FirstOrDefault();
        if (profile != null && (d.Date < profile.FinancialYearStart || d.Date > profile.FinancialYearEnd))
            r.Warnings.Add("Date is outside the configured financial year.");

        // Negative balance policy (A-13).
        var policy = SettingsService.GetEnum(ctx, "NegativeBalancePolicy", NegativeBalancePolicy.Warn);
        if (policy != NegativeBalancePolicy.Allow)
        {
            foreach (var g in lines.Where(l => l.Amount < 0).GroupBy(l => l.MoneyAccountId))
            {
                var bal = BalanceService.AccountBalance(ctx, g.Key);
                var after = bal + g.Sum(l => l.Amount);
                if (after < 0)
                {
                    var msg = $"'{accounts[g.Key].Name}' would go negative ({Money.Format(after)}). Available: {Money.Format(bal)}.";
                    if (policy == NegativeBalancePolicy.Block) r.Errors.Add(msg); else r.Warnings.Add(msg);
                }
            }
        }

        // Duplicate warning (FR-083).
        var dupQuery = ctx.Txns.AsNoTracking().Where(t => t.Status == TxnStatus.Posted && t.Type == d.Type &&
                                                          t.Date == d.Date && t.Amount == d.Amount);
        if (d.Reference != null) dupQuery = dupQuery.Where(t => t.Reference == d.Reference || t.Reference == null);
        if (d.Party != null) dupQuery = dupQuery.Where(t => t.Party == d.Party || t.Party == null);
        var dup = dupQuery.Select(t => t.TxnNo).FirstOrDefault();
        if (dup != null) r.Warnings.Add($"Possible duplicate of {dup} (same type, date and amount).");
    }

    private void ValidateByType(AppDbContext ctx, TxnDraft d, List<TxnLine> lines, OpResult r)
    {
        Category? cat = d.CategoryId == null ? null : ctx.Categories.AsNoTracking().FirstOrDefault(c => c.Id == d.CategoryId);
        if (d.CategoryId != null && cat == null) r.Errors.Add("Unknown category.");
        if (cat is { IsActive: false }) r.Errors.Add($"Category '{cat.Name}' is inactive.");

        Supplier? sup = d.SupplierId == null ? null : ctx.Suppliers.AsNoTracking().FirstOrDefault(s => s.Id == d.SupplierId);
        if (d.SupplierId != null && sup == null) r.Errors.Add("Unknown supplier.");

        void RequireCategory(params CategoryKind[] kinds)
        {
            if (cat == null) r.Errors.Add("Category is required.");
            else if (!kinds.Contains(cat.Kind)) r.Errors.Add($"Category '{cat.Name}' is not valid for {TxnTypeInfo.Label(d.Type)}.");
        }
        void RequirePayment()
        {
            if (d.Payments.Count == 0) r.Errors.Add("Select a payment method / account.");
        }
        void RequireSupplier()
        {
            if (sup == null) r.Errors.Add("Supplier is required.");
            else if (!sup.IsActive) r.Errors.Add($"Supplier '{sup.Name}' is inactive.");
        }

        switch (d.Type)
        {
            case TxnType.Sale:
                RequirePayment();
                if (lines.Sum(l => l.Amount) < d.Amount && d.Party == null)
                    r.Errors.Add("Customer name is required for a credit sale.");
                break;

            case TxnType.SaleReturn:
                RequirePayment();
                if (d.OriginalTxnId != null)
                {
                    var orig = ctx.Txns.AsNoTracking().FirstOrDefault(t => t.Id == d.OriginalTxnId);
                    if (orig is not { Type: TxnType.Sale, Status: TxnStatus.Posted })
                        r.Errors.Add("The linked original sale was not found or is voided.");
                    else
                    {
                        var returned = ctx.Txns.Where(t => t.OriginalTxnId == orig.Id && t.Status == TxnStatus.Posted)
                            .Sum(t => (long?)t.Amount) ?? 0;
                        if (returned + d.Amount > orig.Amount)
                            r.Errors.Add($"Return exceeds the original sale {orig.TxnNo} (already returned {Money.Format(returned)}).");
                        d.Party ??= orig.Party;
                    }
                }
                if (lines.Sum(l => -l.Amount) < d.Amount && d.Party == null)
                    r.Errors.Add("Customer name is required when the return reduces a credit balance.");
                break;

            case TxnType.CustomerReceipt:
                RequirePayment();
                if (d.Party == null) r.Errors.Add("Customer name is required.");
                else if (BalanceService.CustomerBalance(ctx, d.Party) < d.Amount)
                    r.Warnings.Add($"Receipt is more than '{d.Party}' owes ({Money.Format(BalanceService.CustomerBalance(ctx, d.Party))}).");
                break;

            case TxnType.Expense:
                RequireCategory(CategoryKind.Expense);
                RequirePayment(); // FR-024
                break;

            case TxnType.Expenditure:
                RequireCategory(CategoryKind.Expenditure);
                RequirePayment();
                break;

            case TxnType.Drawing:
                if (cat != null && cat.Kind != CategoryKind.Drawing) r.Errors.Add($"Category '{cat.Name}' is not a drawing category.");
                if (d.DrawingType == DrawingType.Goods)
                {
                    if (d.Payments.Count > 0) r.Errors.Add("Goods taken for personal use do not move cash/bank; remove the payment.");
                }
                else RequirePayment();
                break;

            case TxnType.Receipt:
                if (cat != null && cat.Kind is not (CategoryKind.Receipt or CategoryKind.Income))
                    r.Errors.Add($"Category '{cat.Name}' is not a receipt category.");
                RequirePayment();
                break;

            case TxnType.Payment:
                if (cat != null && cat.Kind is not (CategoryKind.Payment or CategoryKind.Expense or CategoryKind.Expenditure))
                    r.Errors.Add($"Category '{cat.Name}' is not a payment category.");
                RequirePayment();
                break;

            case TxnType.CreditPurchase:
                RequireSupplier();
                if (cat != null && cat.Kind is not (CategoryKind.Expense or CategoryKind.Expenditure))
                    r.Errors.Add($"Category '{cat.Name}' is not an expense/expenditure category.");
                if (sup != null && d.InvoiceNo != null &&
                    ctx.Txns.Any(t => t.SupplierId == sup.Id && t.InvoiceNo == d.InvoiceNo &&
                                      t.Type == TxnType.CreditPurchase && t.Status == TxnStatus.Posted))
                    r.Errors.Add($"Invoice '{d.InvoiceNo}' is already recorded for {sup.Name}.");
                if (d.DueDate != null && d.DueDate < d.Date) r.Errors.Add("Due date cannot be before the invoice date.");
                break;

            case TxnType.CreditorPayment:
            case TxnType.SupplierCreditNote:
                RequireSupplier();
                if (d.Type == TxnType.CreditorPayment) RequirePayment();
                if (sup != null)
                {
                    var outstanding = BalanceService.SupplierOutstanding(ctx, sup.Id);
                    if (d.Amount > outstanding)
                    {
                        var msg = $"Amount exceeds {sup.Name}'s outstanding balance of {Money.Format(outstanding)}.";
                        var policy = SettingsService.GetEnum(ctx, "OverpaymentPolicy", OverpaymentPolicy.Warn);
                        if (policy == OverpaymentPolicy.Block) r.Errors.Add(msg); else r.Warnings.Add(msg);
                    }
                }
                break;

            case TxnType.Contra:
                if (d.Reference == null) r.Warnings.Add("No reference / deposit slip number entered.");
                break;

            case TxnType.Saving:
                if (d.ToAccountId != null &&
                    ctx.MoneyAccounts.AsNoTracking().First(a => a.Id == d.ToAccountId).AccountType != AccountType.Savings)
                    r.Errors.Add("The destination of a Saving must be a Savings account.");
                break;

            case TxnType.SpecialEntry:
                if (cat != null && cat.Kind != CategoryKind.Special) r.Errors.Add($"Category '{cat.Name}' is not a special-register particular.");
                if (d.SpecialKind is SpecialKind.LoanGiven or SpecialKind.LoanReceived or SpecialKind.RepaymentMade
                        or SpecialKind.RepaymentReceived or SpecialKind.Installment && d.Party == null)
                    r.Errors.Add("Party is required for loans, repayments and installments.");
                if (d.Payments.Count > 1) r.Errors.Add("A special-register entry can use only one account.");
                break;

            case TxnType.CashAdjustment:
                if (d.Payments.Count != 1) r.Errors.Add("A cash adjustment needs exactly one account.");
                break;
        }
    }

    internal static string NextNumber(AppDbContext ctx, TxnType type)
    {
        var prefix = TxnTypeInfo.Prefix(type) + "-";
        var last = ctx.Txns.Where(t => t.TxnNo.StartsWith(prefix))
            .OrderByDescending(t => t.TxnNo).Select(t => t.TxnNo).FirstOrDefault();
        var n = last != null && int.TryParse(last[prefix.Length..], out var x) ? x + 1 : 1;
        return $"{prefix}{n:D6}";
    }

    private static object Snapshot(Txn t) => new
    {
        t.TxnNo, Date = t.Date.ToString("yyyy-MM-dd"), Type = t.Type.ToString(), Status = t.Status.ToString(),
        t.Amount, t.Description, t.Reference, t.Party, t.CategoryId, t.SupplierId, t.InvoiceNo,
        DueDate = t.DueDate?.ToString("yyyy-MM-dd"), t.AccountingPeriod, t.Item,
        DrawingType = t.DrawingType?.ToString(), SpecialKind = t.SpecialKind?.ToString(), t.OriginalTxnId,
        Lines = t.Lines.Select(l => new { l.MoneyAccountId, l.PaymentMethodId, l.Amount })
    };

    // ---- Void and controlled edit (FR-016, FR-084, SRS 4.1) ---------------------------

    /// <summary>Voids a posted transaction. It stays in the database (never deleted) and drops out of balances.</summary>
    public OpResult Void(int txnId, string reason)
    {
        using var ctx = db.Create();
        using var tx = ctx.Database.BeginTransaction();
        var t = ctx.Txns.Include(x => x.Lines).FirstOrDefault(x => x.Id == txnId);
        if (t == null) return OpResult.Fail("Transaction not found.");
        if (t.Status == TxnStatus.Voided) return OpResult.Fail("Transaction is already voided.");
        if (string.IsNullOrWhiteSpace(reason)) return OpResult.Fail("A reason is required to void a transaction.");
        if (ctx.DailyClosings.Any(c => c.ClosingDate == t.Date && c.IsClosed))
            return OpResult.Fail($"{t.Date:d} is closed. Reopen the day before voiding its transactions.");
        if (ctx.Txns.Any(x => x.OriginalTxnId == t.Id && x.Status == TxnStatus.Posted))
            return OpResult.Fail("This sale has posted returns linked to it. Void the returns first.");

        var before = Snapshot(t);
        t.Status = TxnStatus.Voided;
        t.VoidedAt = clock.Now;
        t.VoidReason = reason.Trim();
        t.UpdatedAt = clock.Now;
        Audit.Write(ctx, clock, "Txn", t.Id, "Void", before, new { Status = "Voided", Reason = t.VoidReason });
        ctx.SaveChanges();
        tx.Commit();
        return new OpResult { Saved = true, Txn = t };
    }

    /// <summary>Erases a transaction permanently, with its money lines, items and history. Balances and reports
    /// are worked out from the remaining entries, so they correct themselves.</summary>
    public OpResult Delete(int txnId)
    {
        using var ctx = db.Create();
        using var tx = ctx.Database.BeginTransaction();
        var t = ctx.Txns.Include(x => x.Lines).Include(x => x.Items).FirstOrDefault(x => x.Id == txnId);
        if (t == null) return OpResult.Fail("Transaction not found.");
        if (ctx.DailyClosings.Any(c => c.ClosingDate == t.Date && c.IsClosed))
            return OpResult.Fail($"{t.Date:d} is closed. Reopen the day in Daily Closing before deleting its transactions.");
        var returns = ctx.Txns.Where(x => x.OriginalTxnId == t.Id).Select(x => x.TxnNo).ToList();
        if (returns.Count > 0)
            return OpResult.Fail($"This sale has returns linked to it ({string.Join(", ", returns)}). Delete those first.");

        ctx.AuditLogs.RemoveRange(ctx.AuditLogs.Where(a => a.EntityName == "Txn" && a.EntityId == t.Id));
        ctx.TxnLines.RemoveRange(t.Lines);
        ctx.SaleItems.RemoveRange(t.Items);
        ctx.Txns.Remove(t);
        ctx.SaveChanges();
        tx.Commit();
        return new OpResult { Saved = true, Txn = t };
    }

    /// <summary>Edits descriptive fields only, from the details window. <see cref="Update"/> changes everything else.</summary>
    public OpResult EditDetails(int txnId, string? description, string? reference, string? party,
        string? accountingPeriod, string? invoiceNo, DateOnly? dueDate)
    {
        using var ctx = db.Create();
        var t = ctx.Txns.FirstOrDefault(x => x.Id == txnId);
        if (t == null) return OpResult.Fail("Transaction not found.");
        if (t.Status == TxnStatus.Voided) return OpResult.Fail("Voided transactions cannot be edited.");
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        accountingPeriod = Clean(accountingPeriod);
        if (accountingPeriod != null && !DateOnly.TryParseExact(accountingPeriod + "-01", "yyyy-MM-dd", out _))
            return OpResult.Fail("Accounting period must be in the form YYYY-MM.");
        if (t.Type is TxnType.Sale or TxnType.SaleReturn or TxnType.CustomerReceipt && Clean(party) != t.Party)
            return OpResult.Fail("The customer of a sale/receipt affects balances and cannot be edited. Void and re-enter instead.");

        var old = new { t.Description, t.Reference, t.Party, t.AccountingPeriod, t.InvoiceNo, DueDate = t.DueDate?.ToString("yyyy-MM-dd") };
        t.Description = Clean(description);
        t.Reference = Clean(reference);
        t.Party = Clean(party);
        t.AccountingPeriod = accountingPeriod;
        t.InvoiceNo = Clean(invoiceNo);
        t.DueDate = dueDate;
        var @new = new { t.Description, t.Reference, t.Party, t.AccountingPeriod, t.InvoiceNo, DueDate = t.DueDate?.ToString("yyyy-MM-dd") };
        if (old.Equals(@new)) return new OpResult { Saved = true, Txn = t };
        t.UpdatedAt = clock.Now;
        Audit.Write(ctx, clock, "Txn", t.Id, "Edit", old, @new);
        ctx.SaveChanges();
        return new OpResult { Saved = true, Txn = t };
    }
}
