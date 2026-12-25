using BizAccounts.Data;
using BizAccounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Services;

public class TxnFilter
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<TxnType>? Types { get; set; }
    public int? CategoryId { get; set; }
    public int? AccountId { get; set; }
    public int? SupplierId { get; set; }
    public string? Text { get; set; }   // matches number, reference, party, description, invoice
    public long? MinAmount { get; set; }
    public long? MaxAmount { get; set; }
    public bool IncludeVoided { get; set; }
    public int Limit { get; set; } = 2000;
}

/// <summary>Flat row for transaction lists.</summary>
public class TxnRow
{
    public int Id { get; init; }
    public string TxnNo { get; init; } = "";
    public DateOnly Date { get; init; }
    public TxnType Type { get; init; }
    public string TypeLabel => TxnTypeInfo.Label(Type);
    public TxnStatus Status { get; init; }
    public long Amount { get; init; }
    public string AmountText => Money.Format(Amount);
    public string? Category { get; init; }
    public string? Supplier { get; init; }
    public string? Party { get; init; }
    public string? Description { get; init; }
    public string? Reference { get; init; }
    public string Accounts { get; init; } = "";
    public string? Period { get; init; }
    public bool IsVoided => Status == TxnStatus.Voided;
}

public record TxnLineView(string Account, string? Method, long Amount)
{
    public string AmountText => Money.Format(Amount);
}

public record AuditView(DateTime ChangedAt, string Action, string User, string? OldValue, string? NewValue);

public class TxnDetail
{
    public Txn Txn { get; init; } = null!;
    public List<TxnLineView> Lines { get; init; } = new();
    public List<SaleItem> Items { get; init; } = new();
    public List<AuditView> History { get; init; } = new();
    public string? OriginalTxnNo { get; init; }
    public long CreditPortion { get; init; }
}

public class QueryService(Db db)
{
    public List<TxnRow> Search(TxnFilter f)
    {
        using var ctx = db.Create();
        var q = ctx.Txns.AsNoTracking().AsQueryable();
        if (!f.IncludeVoided) q = q.Where(t => t.Status == TxnStatus.Posted);
        if (f.From != null) q = q.Where(t => t.Date >= f.From);
        if (f.To != null) q = q.Where(t => t.Date <= f.To);
        if (f.Types is { Count: > 0 }) q = q.Where(t => f.Types.Contains(t.Type));
        if (f.CategoryId != null) q = q.Where(t => t.CategoryId == f.CategoryId);
        if (f.SupplierId != null) q = q.Where(t => t.SupplierId == f.SupplierId);
        if (f.AccountId != null) q = q.Where(t => t.Lines.Any(l => l.MoneyAccountId == f.AccountId));
        if (f.MinAmount != null) q = q.Where(t => t.Amount >= f.MinAmount);
        if (f.MaxAmount != null) q = q.Where(t => t.Amount <= f.MaxAmount);
        if (!string.IsNullOrWhiteSpace(f.Text))
        {
            // LIKE ignores letter case in SQLite; Contains() would not.
            var s = "%" + f.Text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            q = q.Where(t => EF.Functions.Like(t.TxnNo, s, "\\") || EF.Functions.Like(t.Reference!, s, "\\") ||
                             EF.Functions.Like(t.Party!, s, "\\") || EF.Functions.Like(t.Description!, s, "\\") ||
                             EF.Functions.Like(t.InvoiceNo!, s, "\\") || EF.Functions.Like(t.Item!, s, "\\") ||
                             EF.Functions.Like(t.Supplier!.Name, s, "\\"));
        }

        var rows = q.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id).Take(f.Limit)
            .Select(t => new
            {
                t.Id, t.TxnNo, t.Date, t.Type, t.Status, t.Amount, t.Party, t.Description, t.Reference, t.AccountingPeriod,
                Category = t.Category != null ? t.Category.Name : null,
                Supplier = t.Supplier != null ? t.Supplier.Name : null,
                Accounts = t.Lines.Select(l => l.MoneyAccount!.Name).ToList()
            }).ToList();

        return rows.Select(t => new TxnRow
        {
            Id = t.Id, TxnNo = t.TxnNo, Date = t.Date, Type = t.Type, Status = t.Status, Amount = t.Amount,
            Party = t.Party, Description = t.Description, Reference = t.Reference, Category = t.Category,
            Supplier = t.Supplier, Period = t.AccountingPeriod,
            Accounts = string.Join(" → ", t.Accounts.Distinct())
        }).ToList();
    }

    public TxnDetail? GetDetail(int id)
    {
        using var ctx = db.Create();
        var t = ctx.Txns.AsNoTracking()
            .Include(x => x.Lines).ThenInclude(l => l.MoneyAccount)
            .Include(x => x.Lines).ThenInclude(l => l.PaymentMethod)
            .Include(x => x.Items).Include(x => x.Category).Include(x => x.Supplier)
            .FirstOrDefault(x => x.Id == id);
        if (t == null) return null;
        var history = ctx.AuditLogs.AsNoTracking().Where(a => a.EntityName == "Txn" && a.EntityId == id)
            .OrderBy(a => a.ChangedAt).ThenBy(a => a.Id)
            .Select(a => new AuditView(a.ChangedAt, a.Action, a.UserName, a.OldValue, a.NewValue)).ToList();
        long paid = t.Lines.Sum(l => l.Amount);
        return new TxnDetail
        {
            Txn = t,
            Lines = t.Lines.Select(l => new TxnLineView(l.MoneyAccount!.Name, l.PaymentMethod?.Name, l.Amount)).ToList(),
            Items = t.Items,
            History = history,
            OriginalTxnNo = t.OriginalTxnId == null ? null : ctx.Txns.Where(x => x.Id == t.OriginalTxnId).Select(x => x.TxnNo).FirstOrDefault(),
            CreditPortion = t.Type switch
            {
                TxnType.Sale => t.Amount - paid,
                TxnType.SaleReturn => t.Amount + paid,
                _ => 0
            }
        };
    }

    public List<TxnRow> SalesForReturnLookup(string? text)
    {
        return Search(new TxnFilter { Types = [TxnType.Sale], Text = text, Limit = 200 });
    }

    public List<AuditView> GetAuditLog(DateOnly from, DateOnly to)
    {
        using var ctx = db.Create();
        var start = from.ToDateTime(TimeOnly.MinValue);
        var end = to.ToDateTime(TimeOnly.MaxValue);
        return ctx.AuditLogs.AsNoTracking().Where(a => a.ChangedAt >= start && a.ChangedAt <= end)
            .OrderByDescending(a => a.ChangedAt).Take(5000)
            .Select(a => new AuditView(a.ChangedAt, a.EntityName + " #" + a.EntityId + " " + a.Action, a.UserName, a.OldValue, a.NewValue))
            .ToList();
    }
}
