using BizAccounts.Data;
using BizAccounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Services;

public record AccountBalance(int AccountId, string Name, AccountType Type, long Balance, bool IsActive);
public record SupplierBalance(int SupplierId, string Name, long Opening, long Purchases, long Payments,
    long CreditNotes, long Outstanding, long Overdue);
public record PartyBalance(string Party, long Balance);

/// <summary>All balances are derived from posted transactions only (NFR-007).</summary>
public class BalanceService(Db db, IClock clock)
{
    // ---- Money accounts --------------------------------------------------

    internal static long AccountBalance(AppDbContext ctx, int accountId, DateOnly? asOf = null)
    {
        var acc = ctx.MoneyAccounts.AsNoTracking().First(a => a.Id == accountId);
        var opening = asOf == null || acc.OpeningDate <= asOf ? acc.OpeningBalance : 0;
        var q = ctx.TxnLines.Where(l => l.MoneyAccountId == accountId && l.Txn!.Status == TxnStatus.Posted);
        if (asOf != null) q = q.Where(l => l.Txn!.Date <= asOf);
        return opening + (q.Sum(l => (long?)l.Amount) ?? 0);
    }

    public long GetAccountBalance(int accountId, DateOnly? asOf = null)
    {
        using var ctx = db.Create();
        return AccountBalance(ctx, accountId, asOf);
    }

    public List<AccountBalance> GetAccountBalances(DateOnly? asOf = null, bool includeInactive = false)
    {
        using var ctx = db.Create();
        var accounts = ctx.MoneyAccounts.AsNoTracking()
            .Where(a => includeInactive || a.IsActive).OrderBy(a => a.AccountType).ThenBy(a => a.Name).ToList();
        var lines = ctx.TxnLines.Where(l => l.Txn!.Status == TxnStatus.Posted);
        if (asOf != null) lines = lines.Where(l => l.Txn!.Date <= asOf);
        var sums = lines.GroupBy(l => l.MoneyAccountId)
            .Select(g => new { g.Key, Total = g.Sum(l => l.Amount) })
            .ToDictionary(x => x.Key, x => x.Total);
        return accounts.Select(a => new AccountBalance(a.Id, a.Name, a.AccountType,
            (asOf == null || a.OpeningDate <= asOf ? a.OpeningBalance : 0) + sums.GetValueOrDefault(a.Id),
            a.IsActive)).ToList();
    }

    // ---- Suppliers (FR-043, FR-045) ----------------------------------------

    internal static long SupplierOutstanding(AppDbContext ctx, int supplierId, DateOnly? asOf = null)
    {
        var s = ctx.Suppliers.AsNoTracking().First(x => x.Id == supplierId);
        var q = ctx.Txns.Where(t => t.SupplierId == supplierId && t.Status == TxnStatus.Posted);
        if (asOf != null) q = q.Where(t => t.Date <= asOf);
        var plus = q.Where(t => t.Type == TxnType.CreditPurchase).Sum(t => (long?)t.Amount) ?? 0;
        var minus = q.Where(t => t.Type == TxnType.CreditorPayment || t.Type == TxnType.SupplierCreditNote)
            .Sum(t => (long?)t.Amount) ?? 0;
        var opening = asOf == null || s.OpeningDate <= asOf ? s.OpeningBalance : 0;
        return opening + plus - minus;
    }

    public long GetSupplierOutstanding(int supplierId)
    {
        using var ctx = db.Create();
        return SupplierOutstanding(ctx, supplierId);
    }

    public List<SupplierBalance> GetSupplierBalances(DateOnly? from = null, DateOnly? to = null, bool includeInactive = false)
    {
        using var ctx = db.Create();
        var today = clock.Today;
        var suppliers = ctx.Suppliers.AsNoTracking().Where(s => includeInactive || s.IsActive).OrderBy(s => s.Name).ToList();
        var txns = ctx.Txns.AsNoTracking()
            .Where(t => t.SupplierId != null && t.Status == TxnStatus.Posted &&
                        (t.Type == TxnType.CreditPurchase || t.Type == TxnType.CreditorPayment || t.Type == TxnType.SupplierCreditNote))
            .Where(t => to == null || t.Date <= to)
            .Select(t => new { t.SupplierId, t.Type, t.Amount, t.Date, t.DueDate })
            .ToList();

        var result = new List<SupplierBalance>();
        foreach (var s in suppliers)
        {
            var mine = txns.Where(t => t.SupplierId == s.Id).ToList();
            // Opening for the period = master opening + everything before 'from'.
            long opening = (to == null || s.OpeningDate <= to) ? s.OpeningBalance : 0;
            var before = from == null ? [] : mine.Where(t => t.Date < from).ToList();
            opening += before.Sum(t => t.Type == TxnType.CreditPurchase ? t.Amount : -t.Amount);
            var period = from == null ? mine : mine.Where(t => t.Date >= from).ToList();
            long purchases = period.Where(t => t.Type == TxnType.CreditPurchase).Sum(t => t.Amount);
            long payments = period.Where(t => t.Type == TxnType.CreditorPayment).Sum(t => t.Amount);
            long notes = period.Where(t => t.Type == TxnType.SupplierCreditNote).Sum(t => t.Amount);
            long outstanding = opening + purchases - payments - notes;

            // Overdue: apply payments/notes to oldest invoices first (FIFO), then sum unpaid past-due invoices.
            // Payments settle the opening balance first, then invoices oldest first.
            long masterOpening = (to == null || s.OpeningDate <= to) ? s.OpeningBalance : 0;
            long settled = Math.Max(0, mine.Where(t => t.Type != TxnType.CreditPurchase).Sum(t => t.Amount) - masterOpening);
            long overdue = 0;
            foreach (var inv in mine.Where(t => t.Type == TxnType.CreditPurchase).OrderBy(t => t.Date))
            {
                var applied = Math.Min(settled, inv.Amount);
                settled -= applied;
                var unpaid = inv.Amount - applied;
                if (unpaid > 0 && inv.DueDate != null && inv.DueDate < today) overdue += unpaid;
            }
            result.Add(new SupplierBalance(s.Id, s.Name, opening, purchases, payments, notes, outstanding, overdue));
        }
        return result;
    }

    // ---- Customers (FR-015) ----------------------------------------------

    /// <summary>Receivable per customer name: credit portions of sales − credit returns − receipts.</summary>
    public List<PartyBalance> GetCustomerBalances()
    {
        using var ctx = db.Create();
        var rows = ctx.Txns.AsNoTracking()
            .Where(t => t.Status == TxnStatus.Posted && t.Party != null &&
                        (t.Type == TxnType.Sale || t.Type == TxnType.SaleReturn || t.Type == TxnType.CustomerReceipt))
            .Select(t => new { t.Party, t.Type, t.Amount, Paid = t.Lines.Sum(l => (long?)l.Amount) ?? 0 })
            .ToList();
        return rows.GroupBy(r => r.Party!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new PartyBalance(g.Key, g.Sum(r => r.Type switch
            {
                TxnType.Sale => r.Amount - r.Paid,               // unpaid portion
                TxnType.SaleReturn => -(r.Amount + r.Paid),      // Paid is negative (refund); rest reduces receivable
                TxnType.CustomerReceipt => -r.Amount,
                _ => 0
            })))
            .Where(p => p.Balance != 0)
            .OrderByDescending(p => p.Balance).ToList();
    }

    internal static long CustomerBalance(AppDbContext ctx, string party)
    {
        var p = party.Trim().ToLower();
        var rows = ctx.Txns.AsNoTracking()
            .Where(t => t.Status == TxnStatus.Posted && t.Party != null && t.Party.Trim().ToLower() == p &&
                        (t.Type == TxnType.Sale || t.Type == TxnType.SaleReturn || t.Type == TxnType.CustomerReceipt))
            .Select(t => new { t.Type, t.Amount, Paid = t.Lines.Sum(l => (long?)l.Amount) ?? 0 }).ToList();
        return rows.Sum(r => r.Type switch
        {
            TxnType.Sale => r.Amount - r.Paid,
            TxnType.SaleReturn => -(r.Amount + r.Paid),
            _ => -r.Amount
        });
    }

    // ---- Loans / advances (FR-123) ----------------------------------------

    /// <summary>Positive = party owes the business; negative = business owes the party.</summary>
    public List<PartyBalance> GetLoanBalances()
    {
        using var ctx = db.Create();
        var rows = ctx.Txns.AsNoTracking()
            .Where(t => t.Status == TxnStatus.Posted && t.Type == TxnType.SpecialEntry && t.Party != null && t.SpecialKind != null)
            .Select(t => new { t.Party, t.SpecialKind, t.Amount }).ToList();
        return rows.GroupBy(r => r.Party!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new PartyBalance(g.Key, g.Sum(r => r.SpecialKind switch
            {
                SpecialKind.LoanGiven => r.Amount,
                SpecialKind.RepaymentReceived => -r.Amount,
                SpecialKind.LoanReceived => -r.Amount,
                SpecialKind.RepaymentMade or SpecialKind.Installment => r.Amount,
                _ => 0
            })))
            .Where(p => p.Balance != 0).OrderBy(p => p.Party).ToList();
    }
}
