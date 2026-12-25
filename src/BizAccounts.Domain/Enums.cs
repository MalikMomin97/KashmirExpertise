namespace BizAccounts.Domain;

/// <summary>Kind of money account (SRS 16.9 MoneyAccount).</summary>
public enum AccountType
{
    Cash,
    Bank,
    Wallet,   // e.g. Google Pay / UPI wallet if tracked separately
    Savings,  // savings pool (SRS 16.4)
    Other
}

/// <summary>What a category is used for.</summary>
public enum CategoryKind
{
    Income,       // sales / income heads
    Expense,      // business operating expense
    Expenditure,  // user-defined outflow; treatment decides reporting (SRS 16.3)
    Drawing,
    Saving,
    Receipt,      // other money received
    Payment,      // other money paid
    Special       // special register particulars (SRS 16.6)
}

/// <summary>Accounting treatment of an expenditure category (SRS 16.3 / FR-120).</summary>
public enum Treatment
{
    BusinessExpense,
    AssetPurchase,
    LiabilityPayment,
    Transfer,
    Other
}

/// <summary>Transaction types (SRS 8.2, extended by v2.0).</summary>
public enum TxnType
{
    Sale,
    SaleReturn,
    CustomerReceipt,
    Expense,
    Expenditure,
    CreditPurchase,
    CreditorPayment,
    SupplierCreditNote,
    Drawing,
    Saving,
    Receipt,        // CASH_RECEIPT / BANK_RECEIPT depending on account
    Payment,        // CASH_PAYMENT / BANK_PAYMENT depending on account
    Contra,
    CashAdjustment, // posted from daily closing differences
    SpecialEntry    // special register (memo, items, loans/advances)
}

public enum TxnStatus
{
    Posted,
    Voided
}

public enum DrawingType
{
    Cash,
    Bank,
    Goods
}

/// <summary>Special-register classification (FR-121..FR-123).</summary>
public enum SpecialKind
{
    Memo,
    Item,
    Carriage,
    LoanGiven,
    LoanReceived,
    RepaymentReceived,
    RepaymentMade,
    Installment,
    Other
}

/// <summary>Policy for posting that would make an account negative (A-13).</summary>
public enum NegativeBalancePolicy
{
    Allow,
    Warn,
    Block
}

/// <summary>Policy for creditor payments exceeding outstanding (SRS 12).</summary>
public enum OverpaymentPolicy
{
    Warn,
    Block
}
