namespace BizAccounts.Domain;

/// <summary>Single-row business profile (FR-001, FR-002).</summary>
public class BusinessProfile
{
    public int Id { get; set; }
    public string BusinessName { get; set; } = "My Business";
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public string CurrencySymbol { get; set; } = "₹";
    public DateOnly FinancialYearStart { get; set; }
    public DateOnly FinancialYearEnd { get; set; }
}

/// <summary>Cash, bank, wallet or savings pool account (FR-003, SRS 16.9).</summary>
public class MoneyAccount
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public AccountType AccountType { get; set; }
    /// <summary>Opening balance in minor units (paise).</summary>
    public long OpeningBalance { get; set; }
    public DateOnly OpeningDate { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }

    public override string ToString() => Name;
}

/// <summary>User-facing payment method mapped to a money account (FR-110..FR-113).
/// A method with no account (e.g. "Credit") represents an unpaid portion.</summary>
public class PaymentMethod
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int? MoneyAccountId { get; set; }
    public MoneyAccount? MoneyAccount { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }

    public bool IsCredit => MoneyAccountId == null;
    public override string ToString() => Name;
}

/// <summary>Configurable category (FR-004, FR-021, FR-120).</summary>
public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public CategoryKind Kind { get; set; }
    public Treatment Treatment { get; set; } = Treatment.BusinessExpense;
    public bool IsActive { get; set; } = true;

    public override string ToString() => Name;
}

/// <summary>Supplier / creditor master (FR-040).</summary>
public class Supplier
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? ContactPerson { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    /// <summary>Amount owed to the supplier at the opening date (paise).</summary>
    public long OpeningBalance { get; set; }
    public DateOnly OpeningDate { get; set; }
    public bool IsActive { get; set; } = true;

    public override string ToString() => Name;
}

/// <summary>Common transaction header (SRS 8 Transaction / 16.9).</summary>
public class Txn
{
    public int Id { get; set; }
    public string TxnNo { get; set; } = "";
    public DateOnly Date { get; set; }
    /// <summary>Month the transaction relates to, "yyyy-MM" (FR-130). Optional.</summary>
    public string? AccountingPeriod { get; set; }
    public TxnType Type { get; set; }
    public TxnStatus Status { get; set; } = TxnStatus.Posted;
    /// <summary>Total transaction value in paise (always ≥ 0).</summary>
    public long Amount { get; set; }
    public string? Description { get; set; }
    public string? Reference { get; set; }
    /// <summary>Payee, customer, recipient or party name.</summary>
    public string? Party { get; set; }

    public int? CategoryId { get; set; }
    public Category? Category { get; set; }
    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    public string? InvoiceNo { get; set; }
    public DateOnly? DueDate { get; set; }
    public DrawingType? DrawingType { get; set; }
    public SpecialKind? SpecialKind { get; set; }
    public string? Item { get; set; }
    /// <summary>Links a sales return to its sale, etc.</summary>
    public int? OriginalTxnId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? VoidedAt { get; set; }
    public string? VoidReason { get; set; }

    public List<TxnLine> Lines { get; set; } = new();
    public List<SaleItem> Items { get; set; } = new();
}

/// <summary>A money movement in one account. Amount is signed: + money in, − money out.</summary>
public class TxnLine
{
    public int Id { get; set; }
    public int TxnId { get; set; }
    public Txn? Txn { get; set; }
    public int MoneyAccountId { get; set; }
    public MoneyAccount? MoneyAccount { get; set; }
    public int? PaymentMethodId { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public long Amount { get; set; }
}

/// <summary>Optional sale line item (FR-012).</summary>
public class SaleItem
{
    public int Id { get; set; }
    public int TxnId { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Quantity × 1000 (3 decimals) to avoid floating point.</summary>
    public long QuantityMilli { get; set; }
    public long Rate { get; set; }
    public long Discount { get; set; }
    public long LineTotal { get; set; }
}

/// <summary>Daily cash closing (FR-070..FR-074).</summary>
public class DailyClosing
{
    public int Id { get; set; }
    public DateOnly ClosingDate { get; set; }
    public int CashAccountId { get; set; }
    public long ExpectedCash { get; set; }
    public long? PhysicalCash { get; set; }
    public long Difference { get; set; }
    public string? Notes { get; set; }
    public bool IsClosed { get; set; }
    public DateTime? ClosedAt { get; set; }
}

/// <summary>Audit history (FR-084).</summary>
public class AuditLog
{
    public int Id { get; set; }
    public string EntityName { get; set; } = "";
    public int EntityId { get; set; }
    public string Action { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTime ChangedAt { get; set; }
    public string UserName { get; set; } = "";
}

public class AppSetting
{
    public string Key { get; set; } = "";
    public string? Value { get; set; }
}
