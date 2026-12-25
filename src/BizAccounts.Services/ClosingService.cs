using BizAccounts.Data;
using BizAccounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Services;

public record AccountDayMovement(string Account, long Opening, long Receipts, long Payments, long ContraIn, long ContraOut, long Closing);

public class DaySummary
{
    public DateOnly Date { get; init; }
    public int CashAccountId { get; init; }
    public long OpeningCash { get; init; }
    public long CashReceipts { get; init; }
    public long CashPayments { get; init; }
    public long ContraIn { get; init; }
    public long ContraOut { get; init; }
    public long ExpectedClosingCash => OpeningCash + CashReceipts - CashPayments + ContraIn - ContraOut;
    public List<AccountDayMovement> OtherAccounts { get; init; } = new();
    public DailyClosing? Closing { get; init; }
    public bool IsClosed => Closing?.IsClosed == true;
}

/// <summary>Daily cash closing and reconciliation (FR-070..FR-074, SRS 9.5).</summary>
public class ClosingService(Db db, IClock clock, PostingService posting)
{
    public DaySummary GetSummary(DateOnly date, int cashAccountId)
    {
        using var ctx = db.Create();
        var accounts = ctx.MoneyAccounts.AsNoTracking().Where(a => a.IsActive || a.Id == cashAccountId).ToList();
        var dayLines = ctx.TxnLines.AsNoTracking()
            .Where(l => l.Txn!.Status == TxnStatus.Posted && l.Txn.Date == date)
            .Select(l => new { l.MoneyAccountId, l.Amount, l.Txn!.Type }).ToList();

        AccountDayMovement Move(MoneyAccount a)
        {
            var mine = dayLines.Where(l => l.MoneyAccountId == a.Id).ToList();
            bool transfer(TxnType t) => TxnTypeInfo.IsTransfer(t);
            var opening = BalanceService.AccountBalance(ctx, a.Id, date.AddDays(-1));
            if (a.OpeningDate == date) opening += a.OpeningBalance; // opening balance entered for this very day
            var m = new AccountDayMovement(a.Name, opening,
                mine.Where(l => !transfer(l.Type) && l.Amount > 0).Sum(l => l.Amount),
                mine.Where(l => !transfer(l.Type) && l.Amount < 0).Sum(l => -l.Amount),
                mine.Where(l => transfer(l.Type) && l.Amount > 0).Sum(l => l.Amount),
                mine.Where(l => transfer(l.Type) && l.Amount < 0).Sum(l => -l.Amount), 0);
            return m with { Closing = m.Opening + m.Receipts - m.Payments + m.ContraIn - m.ContraOut };
        }

        var cash = Move(accounts.First(a => a.Id == cashAccountId));
        return new DaySummary
        {
            Date = date,
            CashAccountId = cashAccountId,
            OpeningCash = cash.Opening,
            CashReceipts = cash.Receipts,
            CashPayments = cash.Payments,
            ContraIn = cash.ContraIn,
            ContraOut = cash.ContraOut,
            OtherAccounts = accounts.Where(a => a.Id != cashAccountId).Select(Move).ToList(),
            Closing = ctx.DailyClosings.AsNoTracking().FirstOrDefault(c => c.ClosingDate == date && c.CashAccountId == cashAccountId)
        };
    }

    /// <summary>Saves the count and closes the day. Optionally posts a cash adjustment for the difference first.</summary>
    public OpResult CloseDay(DateOnly date, int cashAccountId, long? physicalCash, string? notes, bool postAdjustment)
    {
        if (date > clock.Today) return OpResult.Fail("A future date cannot be closed.");
        var summary = GetSummary(date, cashAccountId);
        if (summary.IsClosed) return OpResult.Fail("This day is already closed.");
        var diff = physicalCash == null ? 0 : physicalCash.Value - summary.ExpectedClosingCash; // FR-072
        if (diff != 0 && string.IsNullOrWhiteSpace(notes))
            return OpResult.Fail("Please add a note explaining the cash difference."); // FR-074

        if (postAdjustment && diff != 0)
        {
            using var c0 = db.Create();
            var method = c0.PaymentMethods.AsNoTracking().FirstOrDefault(m => m.MoneyAccountId == cashAccountId && m.IsActive);
            if (method == null) return OpResult.Fail("No active payment method is mapped to this cash account.");
            var adj = posting.Post(new TxnDraft
            {
                Type = TxnType.CashAdjustment, Date = date, Amount = Math.Abs(diff), MoneyIn = diff > 0,
                Description = "Cash count difference: " + notes,
                Payments = [new PaymentPart { PaymentMethodId = method.Id, Amount = Math.Abs(diff) }]
            }, confirmWarnings: true);
            if (adj.HasErrors) return adj;
        }

        using var ctx = db.Create();
        var c = ctx.DailyClosings.FirstOrDefault(x => x.ClosingDate == date && x.CashAccountId == cashAccountId);
        if (c == null)
        {
            c = new DailyClosing { ClosingDate = date, CashAccountId = cashAccountId };
            ctx.DailyClosings.Add(c);
        }
        c.ExpectedCash = summary.ExpectedClosingCash;
        c.PhysicalCash = physicalCash;
        c.Difference = diff;
        c.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        c.IsClosed = true;
        c.ClosedAt = clock.Now;
        ctx.SaveChanges();
        Audit.Write(ctx, clock, "DailyClosing", c.Id, "Close", null,
            new { Date = date.ToString("yyyy-MM-dd"), c.ExpectedCash, c.PhysicalCash, c.Difference, c.Notes, AdjustmentPosted = postAdjustment && diff != 0 });
        ctx.SaveChanges();
        return new OpResult { Saved = true };
    }

    /// <summary>Controlled reopening of a closed day (FR-073).</summary>
    public OpResult Reopen(DateOnly date, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return OpResult.Fail("A reason is required to reopen a day.");
        using var ctx = db.Create();
        var closings = ctx.DailyClosings.Where(x => x.ClosingDate == date && x.IsClosed).ToList();
        if (closings.Count == 0) return OpResult.Fail("This day is not closed.");
        foreach (var c in closings)
        {
            c.IsClosed = false;
            Audit.Write(ctx, clock, "DailyClosing", c.Id, "Reopen", new { Closed = true }, new { Closed = false, Reason = reason.Trim() });
        }
        ctx.SaveChanges();
        return new OpResult { Saved = true };
    }

    public List<DailyClosing> GetClosings(DateOnly from, DateOnly to)
    {
        using var ctx = db.Create();
        return ctx.DailyClosings.AsNoTracking().Where(c => c.ClosingDate >= from && c.ClosingDate <= to)
            .OrderBy(c => c.ClosingDate).ToList();
    }
}
