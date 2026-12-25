using System.Text.Json;
using BizAccounts.Data;
using BizAccounts.Domain;

namespace BizAccounts.Services;

public interface IClock
{
    DateOnly Today { get; }
    DateTime Now { get; }
}

public class SystemClock : IClock
{
    public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
    public DateTime Now => DateTime.Now;
}

/// <summary>Outcome of a validated operation. Warnings need the user's confirmation before saving.</summary>
public class OpResult
{
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool Saved { get; set; }
    public Txn? Txn { get; set; }

    public bool HasErrors => Errors.Count > 0;
    public bool NeedsConfirmation => !HasErrors && !Saved && Warnings.Count > 0;

    public static OpResult Fail(string error)
    {
        var r = new OpResult();
        r.Errors.Add(error);
        return r;
    }
}

public class BusinessRuleException(string message) : Exception(message);

/// <summary>Who is making changes in this process. The AI-agent server sets <see cref="Tag"/>, so its entries show
/// as e.g. "PC (AI agent)" in the audit history and the details window.</summary>
public static class AuditSource
{
    public static string? Tag { get; set; }
    internal static string UserName => Tag is { Length: > 0 } t ? $"{Environment.UserName} ({t})" : Environment.UserName;
}

internal static class Audit
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static void Write(AppDbContext ctx, IClock clock, string entity, int id, string action,
        object? oldValue = null, object? newValue = null)
    {
        ctx.AuditLogs.Add(new AuditLog
        {
            EntityName = entity,
            EntityId = id,
            Action = action,
            OldValue = oldValue is null ? null : oldValue as string ?? JsonSerializer.Serialize(oldValue, Json),
            NewValue = newValue is null ? null : newValue as string ?? JsonSerializer.Serialize(newValue, Json),
            ChangedAt = clock.Now,
            UserName = AuditSource.UserName
        });
    }
}

public static class TxnTypeInfo
{
    public static string Prefix(TxnType t) => t switch
    {
        TxnType.Sale => "SAL",
        TxnType.SaleReturn => "SRN",
        TxnType.CustomerReceipt => "CRC",
        TxnType.Expense => "EXP",
        TxnType.Expenditure => "EXD",
        TxnType.CreditPurchase => "CPU",
        TxnType.CreditorPayment => "CPY",
        TxnType.SupplierCreditNote => "SCN",
        TxnType.Drawing => "DRW",
        TxnType.Saving => "SAV",
        TxnType.Receipt => "RCT",
        TxnType.Payment => "PAY",
        TxnType.Contra => "CON",
        TxnType.CashAdjustment => "ADJ",
        TxnType.SpecialEntry => "SPL",
        _ => "TXN"
    };

    public static string Label(TxnType t) => t switch
    {
        TxnType.Sale => "Sale",
        TxnType.SaleReturn => "Sales Return",
        TxnType.CustomerReceipt => "Customer Receipt",
        TxnType.Expense => "Expense",
        TxnType.Expenditure => "Expenditure",
        TxnType.CreditPurchase => "Credit Purchase",
        TxnType.CreditorPayment => "Creditor Payment",
        TxnType.SupplierCreditNote => "Supplier Credit Note",
        TxnType.Drawing => "Drawing",
        TxnType.Saving => "Saving",
        TxnType.Receipt => "Receipt",
        TxnType.Payment => "Payment",
        TxnType.Contra => "Contra",
        TxnType.CashAdjustment => "Cash Adjustment",
        TxnType.SpecialEntry => "Special Register",
        _ => t.ToString()
    };

    /// <summary>Types whose payment lines bring money in.</summary>
    public static bool IsInflow(TxnType t) => t is TxnType.Sale or TxnType.CustomerReceipt or TxnType.Receipt;

    /// <summary>Types whose payment lines take money out.</summary>
    public static bool IsOutflow(TxnType t) => t is TxnType.SaleReturn or TxnType.Expense or TxnType.Expenditure
        or TxnType.CreditorPayment or TxnType.Drawing or TxnType.Payment;

    public static bool IsTransfer(TxnType t) => t is TxnType.Contra or TxnType.Saving;
}
