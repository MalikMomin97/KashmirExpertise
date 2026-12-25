using System.ComponentModel;
using BizAccounts.Domain;
using BizAccounts.Services;
using ModelContextProtocol.Server;

namespace BizAccounts.Mcp;

/// <summary>Recording, editing and removing entries. Each tool fills a draft exactly as the matching form does.</summary>
[McpServerToolType]
public sealed class EntryTools(Books b)
{
    private const string DateHelp = "Date (YYYY-MM-DD, 'today' or 'yesterday'). Default: today.";
    private const string MethodHelp = "How it was paid/received, for the full amount: a payment method name such as Cash, Bank Transfer, Google Pay / UPI, or Savings when it was paid out of saved money. Ask the user if they did not say.";
    private const string SplitHelp = "Instead of method: split across several methods, e.g. [{method:'Cash',amount:500},{method:'UPI',amount:300}]. Parts must add up to the total.";
    private const string ConfirmHelp = "Set true only after the user agreed to save despite warnings from a previous call.";
    private const string PeriodHelp = "Optional accounting month YYYY-MM if different from the date's month.";

    [McpServerTool(Name = "add_sale", Title = "Record a sale"), Description(
        "Record a sale. Give amount, or items (amount is then their total). For a credit sale, put the unpaid part on the " +
        "'Credit' method in payments and give the customer name, e.g. payments [{method:'UPI',amount:500},{method:'Credit',amount:1000}].")]
    public string AddSale(
        [Description("Total in rupees (leave out when giving items)")] decimal? amount = null,
        [Description(MethodHelp)] string? method = null,
        [Description(SplitHelp)] List<PayPart>? payments = null,
        [Description("Item lines, if the user listed what was sold")] List<ItemInput>? items = null,
        [Description("Customer name (required when part is on credit)")] string? customer = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description("Bill / reference number")] string? reference = null,
        [Description(PeriodHelp)] string? accounting_period = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var its = Books.Items(items);
        var total = Books.AmountOf(amount, its);
        return b.Submit(new TxnDraft
        {
            Type = TxnType.Sale, Date = b.Date(date), Amount = total, Items = its, Payments = b.Payments(method, payments, total),
            Party = customer, Description = description, Reference = reference, AccountingPeriod = accounting_period
        }, confirm_warnings);
    });

    [McpServerTool(Name = "add_sale_return", Title = "Record a sales return"), Description(
        "Record goods returned by a customer: money paid back (method/payments) or reduced from what they owe ('Credit' method). " +
        "Link to the original sale with original_sale_no when known.")]
    public string AddSaleReturn(
        [Description("Amount returned in rupees (leave out when giving items)")] decimal? amount = null,
        [Description("Original sale number, e.g. SAL-000012")] string? original_sale_no = null,
        [Description(MethodHelp + " Use 'Credit' when the amount is taken off the customer's balance.")] string? method = null,
        [Description(SplitHelp)] List<PayPart>? payments = null,
        [Description("Item lines returned")] List<ItemInput>? items = null,
        [Description("Customer name")] string? customer = null,
        [Description(DateHelp)] string? date = null,
        [Description("Reason / note")] string? description = null,
        [Description("Reference")] string? reference = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var its = Books.Items(items);
        var total = Books.AmountOf(amount, its);
        int? orig = null;
        if (!string.IsNullOrWhiteSpace(original_sale_no))
        {
            var row = b.FindRow(original_sale_no);
            if (row.Type != TxnType.Sale) throw new ToolError($"{row.TxnNo} is not a sale.");
            orig = row.Id;
        }
        return b.Submit(new TxnDraft
        {
            Type = TxnType.SaleReturn, Date = b.Date(date), Amount = total, Items = its, OriginalTxnId = orig,
            Payments = b.Payments(method, payments, total), Party = customer, Description = description, Reference = reference
        }, confirm_warnings);
    });

    [McpServerTool(Name = "add_customer_receipt", Title = "Record money received from a customer"), Description(
        "Record a customer paying back what they owe from earlier credit sales.")]
    public string AddCustomerReceipt(
        [Description("Customer name (as used on their credit sales)")] string customer,
        [Description("Amount in rupees")] decimal amount,
        [Description(MethodHelp)] string? method = null,
        [Description(SplitHelp)] List<PayPart>? payments = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description("Reference")] string? reference = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var total = Books.Paise(amount);
        return b.Submit(new TxnDraft
        {
            Type = TxnType.CustomerReceipt, Date = b.Date(date), Amount = total, Party = customer,
            Payments = b.Payments(method, payments, total), Description = description, Reference = reference
        }, confirm_warnings);
    });

    [McpServerTool(Name = "add_expense", Title = "Record an expense"), Description(
        "Record money paid out for the business (rent, tea, salary, transport, stock bought for cash...). The category decides " +
        "whether it is an Expense or an Expenditure; see get_setup for categories. Bought on credit from a supplier? Use add_credit_purchase. " +
        "Personal use is add_drawing.")]
    public string AddExpense(
        [Description("Amount in rupees")] decimal amount,
        [Description("Expense or expenditure category name, e.g. Tea, Rent, Salary")] string category,
        [Description(MethodHelp)] string? method = null,
        [Description(SplitHelp)] List<PayPart>? payments = null,
        [Description("Paid to (optional)")] string? payee = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description("Bill / reference number")] string? reference = null,
        [Description(PeriodHelp)] string? accounting_period = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var total = Books.Paise(amount);
        var cat = b.Category(category, CategoryKind.Expense, CategoryKind.Expenditure);
        return b.Submit(new TxnDraft
        {
            Type = cat.Kind == CategoryKind.Expenditure ? TxnType.Expenditure : TxnType.Expense, CategoryId = cat.Id,
            Date = b.Date(date), Amount = total, Payments = b.Payments(method, payments, total), Party = payee,
            Description = description, Reference = reference, AccountingPeriod = accounting_period
        }, confirm_warnings);
    });

    [McpServerTool(Name = "add_drawing", Title = "Record owner's drawing"), Description(
        "Record money or goods the owner took for personal use. Not a business expense.")]
    public string AddDrawing(
        [Description("Amount in rupees")] decimal amount,
        [Description("Cash, Bank or Goods. Goods = stock taken home (no money moves, no method).")] string drawing_type = "Cash",
        [Description(MethodHelp + " Not used for Goods.")] string? method = null,
        [Description("Drawing category (optional)")] string? category = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var total = Books.Paise(amount);
        var kind = Books.ParseEnum<DrawingType>(drawing_type, "drawing type");
        return b.Submit(new TxnDraft
        {
            Type = TxnType.Drawing, DrawingType = kind, Date = b.Date(date), Amount = total,
            CategoryId = string.IsNullOrWhiteSpace(category) ? null : b.Category(category, CategoryKind.Drawing).Id,
            Payments = kind == DrawingType.Goods ? [] : b.Payments(method, null, total), Description = description
        }, confirm_warnings);
    });

    [McpServerTool(Name = "add_saving", Title = "Move money into savings"), Description(
        "Put money aside: moves it from a cash/bank account into a Savings account. Not an expense.")]
    public string AddSaving(
        [Description("Amount in rupees")] decimal amount,
        [Description("Account the money leaves, e.g. Cash in Hand")] string from_account,
        [Description("Savings account it goes to, e.g. Savings Pool")] string to_account,
        [Description("Saving category (optional)")] string? category = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description("Reference")] string? reference = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() => b.Submit(new TxnDraft
    {
        Type = TxnType.Saving, Date = b.Date(date), Amount = Books.Paise(amount),
        FromAccountId = b.Account(from_account).Id, ToAccountId = b.Account(to_account).Id,
        CategoryId = string.IsNullOrWhiteSpace(category) ? null : b.Category(category, CategoryKind.Saving).Id,
        Description = description, Reference = reference
    }, confirm_warnings));

    [McpServerTool(Name = "add_transfer", Title = "Move money between own accounts"), Description(
        "Contra: move money between the business's own accounts, e.g. cash deposited in the bank, or cash withdrawn.")]
    public string AddTransfer(
        [Description("Amount in rupees")] decimal amount,
        [Description("Account the money leaves")] string from_account,
        [Description("Account the money goes to")] string to_account,
        [Description("Deposit slip / reference (a warning is shown without one)")] string? reference = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() => b.Submit(new TxnDraft
    {
        Type = TxnType.Contra, Date = b.Date(date), Amount = Books.Paise(amount),
        FromAccountId = b.Account(from_account).Id, ToAccountId = b.Account(to_account).Id,
        Reference = reference, Description = description
    }, confirm_warnings));

    [McpServerTool(Name = "add_other_receipt", Title = "Record other money received"), Description(
        "Money received that is not a sale or customer payment (e.g. commission, refund, interest).")]
    public string AddOtherReceipt(
        [Description("Amount in rupees")] decimal amount,
        [Description(MethodHelp)] string? method = null,
        [Description(SplitHelp)] List<PayPart>? payments = null,
        [Description("Receipt or income category (optional)")] string? category = null,
        [Description("Received from (optional)")] string? party = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description("Reference")] string? reference = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var total = Books.Paise(amount);
        return b.Submit(new TxnDraft
        {
            Type = TxnType.Receipt, Date = b.Date(date), Amount = total, Payments = b.Payments(method, payments, total),
            CategoryId = string.IsNullOrWhiteSpace(category) ? null : b.Category(category, CategoryKind.Receipt, CategoryKind.Income).Id,
            Party = party, Description = description, Reference = reference
        }, confirm_warnings);
    });

    [McpServerTool(Name = "add_other_payment", Title = "Record other money paid"), Description(
        "Money paid out that is not an expense, drawing, saving or supplier payment (e.g. a deposit or advance). Prefer add_expense for business costs.")]
    public string AddOtherPayment(
        [Description("Amount in rupees")] decimal amount,
        [Description(MethodHelp)] string? method = null,
        [Description(SplitHelp)] List<PayPart>? payments = null,
        [Description("Payment category (optional)")] string? category = null,
        [Description("Paid to (optional)")] string? party = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description("Reference")] string? reference = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var total = Books.Paise(amount);
        return b.Submit(new TxnDraft
        {
            Type = TxnType.Payment, Date = b.Date(date), Amount = total, Payments = b.Payments(method, payments, total),
            CategoryId = string.IsNullOrWhiteSpace(category) ? null
                : b.Category(category, CategoryKind.Payment, CategoryKind.Expense, CategoryKind.Expenditure).Id,
            Party = party, Description = description, Reference = reference
        }, confirm_warnings);
    });

    [McpServerTool(Name = "add_credit_purchase", Title = "Record a purchase on credit"), Description(
        "Record a supplier bill not paid yet (goods or services bought on credit). It raises what the business owes the supplier; no money moves.")]
    public string AddCreditPurchase(
        [Description("Supplier name (see get_setup; create with save_supplier)")] string supplier,
        [Description("Bill amount in rupees")] decimal amount,
        [Description("Expense/expenditure category (optional)")] string? category = null,
        [Description("Supplier's invoice number")] string? invoice_no = null,
        [Description("Due date YYYY-MM-DD (optional)")] string? due_date = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description(PeriodHelp)] string? accounting_period = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() => b.Submit(new TxnDraft
    {
        Type = TxnType.CreditPurchase, SupplierId = b.Supplier(supplier).Id, Amount = Books.Paise(amount), Date = b.Date(date),
        CategoryId = string.IsNullOrWhiteSpace(category) ? null : b.Category(category, CategoryKind.Expense, CategoryKind.Expenditure).Id,
        InvoiceNo = invoice_no, DueDate = b.OptDate(due_date), Description = description, AccountingPeriod = accounting_period
    }, confirm_warnings));

    [McpServerTool(Name = "pay_supplier", Title = "Pay a supplier"), Description(
        "Record paying a supplier what the business owes them (not a new expense).")]
    public string PaySupplier(
        [Description("Supplier name")] string supplier,
        [Description("Amount in rupees")] decimal amount,
        [Description(MethodHelp)] string? method = null,
        [Description(SplitHelp)] List<PayPart>? payments = null,
        [Description(DateHelp)] string? date = null,
        [Description("Cheque / UTR / reference")] string? reference = null,
        [Description("Note")] string? description = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var total = Books.Paise(amount);
        return b.Submit(new TxnDraft
        {
            Type = TxnType.CreditorPayment, SupplierId = b.Supplier(supplier).Id, Amount = total, Date = b.Date(date),
            Payments = b.Payments(method, payments, total), Reference = reference, Description = description
        }, confirm_warnings);
    });

    [McpServerTool(Name = "add_supplier_credit_note", Title = "Record a supplier credit note"), Description(
        "Record a supplier reducing what the business owes them (goods returned to the supplier, discount). No money moves.")]
    public string AddSupplierCreditNote(
        [Description("Supplier name")] string supplier,
        [Description("Amount in rupees")] decimal amount,
        [Description(DateHelp)] string? date = null,
        [Description("Credit note number / reference")] string? reference = null,
        [Description("Note")] string? description = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() => b.Submit(new TxnDraft
    {
        Type = TxnType.SupplierCreditNote, SupplierId = b.Supplier(supplier).Id, Amount = Books.Paise(amount), Date = b.Date(date),
        Reference = reference, Description = description
    }, confirm_warnings));

    [McpServerTool(Name = "add_special_entry", Title = "Record a special-register entry"), Description(
        "Special register: loans given/received, repayments, installments, carriage, items or memos. Loans and repayments need a party. " +
        "A memo or item entry can have no money movement (leave method out).")]
    public string AddSpecialEntry(
        [Description("Memo, Item, Carriage, LoanGiven, LoanReceived, RepaymentReceived, RepaymentMade, Installment or Other")] string kind,
        [Description("Amount in rupees (0 allowed for a memo with no money)")] decimal amount = 0,
        [Description("Person or business involved (required for loans, repayments, installments)")] string? party = null,
        [Description("Payment method, if money moved. Leave out for a memo.")] string? method = null,
        [Description("True if money came in, false if it went out. Defaults from the kind (loan received / repayment received = in).")] bool? money_in = null,
        [Description("Item name, for item entries")] string? item = null,
        [Description("Special category / particular (optional)")] string? category = null,
        [Description(DateHelp)] string? date = null,
        [Description("Note")] string? description = null,
        [Description("Reference")] string? reference = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var k = Books.ParseEnum<SpecialKind>(kind, "special kind");
        var total = Books.Paise(amount);
        return b.Submit(new TxnDraft
        {
            Type = TxnType.SpecialEntry, SpecialKind = k, Amount = total, Date = b.Date(date), Party = party, Item = item,
            MoneyIn = money_in ?? k is SpecialKind.LoanReceived or SpecialKind.RepaymentReceived,
            Payments = b.Payments(method, null, total, required: false),
            CategoryId = string.IsNullOrWhiteSpace(category) ? null : b.Category(category, CategoryKind.Special).Id,
            Description = description, Reference = reference
        }, confirm_warnings);
    });

    // ---- Changing and removing ----------------------------------------------------------

    [McpServerTool(Name = "edit_entry", Title = "Change an entry"), Description(
        "Change a saved entry, keeping its number. Give only what changes; everything else stays. Pass an empty string to clear a text field. " +
        "If the amount changes and the entry was paid by one method, that payment follows the new amount; for a split entry give payments. " +
        "Changing an expense's category to an expenditure category (or back) changes its type. Closed days must be reopened first.")]
    public string EditEntry(
        [Description("Entry number, e.g. SAL-000012")] string txn_no,
        [Description("New amount in rupees")] decimal? amount = null,
        [Description("New date")] string? date = null,
        [Description("New single payment method for the full amount")] string? method = null,
        [Description("New payment split")] List<PayPart>? payments = null,
        [Description("New item lines (replaces all items)")] List<ItemInput>? items = null,
        [Description("Customer / payee / party name")] string? party = null,
        [Description("Category name")] string? category = null,
        [Description("Supplier name")] string? supplier = null,
        [Description("Note")] string? description = null,
        [Description("Reference")] string? reference = null,
        [Description("Accounting period YYYY-MM")] string? accounting_period = null,
        [Description("Supplier invoice number")] string? invoice_no = null,
        [Description("Due date")] string? due_date = null,
        [Description("Drawing type: Cash, Bank or Goods")] string? drawing_type = null,
        [Description("From account (transfers and savings)")] string? from_account = null,
        [Description("To account (transfers and savings)")] string? to_account = null,
        [Description("Special kind (special register)")] string? special_kind = null,
        [Description("Money in (special register)")] bool? money_in = null,
        [Description("Item name (special register)")] string? item = null,
        [Description(ConfirmHelp)] bool confirm_warnings = false) => Books.Run(() =>
    {
        var row = b.FindRow(txn_no);
        var det = b.Query.GetDetail(row.Id)!;
        var d = b.ToDraft(det);
        bool hadItems = d.Items.Count > 0;

        if (date != null) d.Date = b.Date(date);
        if (party != null) d.Party = Books.Clean(party);
        if (description != null) d.Description = Books.Clean(description);
        if (reference != null) d.Reference = Books.Clean(reference);
        if (accounting_period != null) d.AccountingPeriod = Books.Clean(accounting_period);
        if (invoice_no != null) d.InvoiceNo = Books.Clean(invoice_no);
        if (due_date != null) d.DueDate = b.OptDate(due_date);
        if (item != null) d.Item = Books.Clean(item);
        if (money_in != null) d.MoneyIn = money_in.Value;
        if (supplier != null) d.SupplierId = b.Supplier(supplier).Id;
        if (special_kind != null) d.SpecialKind = Books.ParseEnum<SpecialKind>(special_kind, "special kind");
        if (from_account != null) d.FromAccountId = b.Account(from_account).Id;
        if (to_account != null) d.ToAccountId = b.Account(to_account).Id;
        if (drawing_type != null)
        {
            d.DrawingType = Books.ParseEnum<DrawingType>(drawing_type, "drawing type");
            if (d.DrawingType == DrawingType.Goods) d.Payments = [];
        }
        if (category != null)
        {
            if (category.Trim().Length == 0) d.CategoryId = null;
            else
            {
                CategoryKind[] kinds = d.Type switch
                {
                    TxnType.Expense or TxnType.Expenditure or TxnType.CreditPurchase => [CategoryKind.Expense, CategoryKind.Expenditure],
                    TxnType.Drawing => [CategoryKind.Drawing],
                    TxnType.Saving => [CategoryKind.Saving],
                    TxnType.Receipt => [CategoryKind.Receipt, CategoryKind.Income],
                    TxnType.Payment => [CategoryKind.Payment, CategoryKind.Expense, CategoryKind.Expenditure],
                    TxnType.SpecialEntry => [CategoryKind.Special],
                    _ => throw new ToolError($"A {TxnTypeInfo.Label(d.Type)} has no category.")
                };
                var cat = b.Category(category, kinds);
                d.CategoryId = cat.Id;
                if (d.Type is TxnType.Expense or TxnType.Expenditure)
                    d.Type = cat.Kind == CategoryKind.Expenditure ? TxnType.Expenditure : TxnType.Expense;
            }
        }

        if (items != null) d.Items = Books.Items(items);
        if (amount != null)
        {
            if (items == null && hadItems)
                throw new ToolError($"{row.TxnNo} has item lines, so its amount is their total. Give the changed items instead of an amount.");
            d.Amount = Books.Paise(amount.Value);
        }
        if (d.Items.Count > 0) d.Amount = d.Items.Sum(i => i.LineTotal);

        if (payments is { Count: > 0 } || !string.IsNullOrWhiteSpace(method))
            d.Payments = b.Payments(method, payments, d.Amount);
        else if (d.Amount != det.Txn.Amount && d.Payments.Count > 0)
        {
            if (d.Payments.Count > 1)
                throw new ToolError($"{row.TxnNo} is split across several payment methods ({string.Join(", ",
                    det.Lines.Select(l => $"{l.Method ?? l.Account} {Books.R(Math.Abs(l.Amount))}"))}" +
                    (det.CreditPortion > 0 ? $", Credit {Books.R(det.CreditPortion)}" : "") + "). Give the new payments split.");
            d.Payments[0].Amount = d.Amount;
        }
        return b.Submit(d, confirm_warnings, row.Id);
    });

    [McpServerTool(Name = "void_entry", Title = "Void an entry"), Description(
        "Cancel an entry but keep it on record, marked void with a reason. It stops counting in balances and reports.")]
    public string VoidEntry(
        [Description("Entry number")] string txn_no,
        [Description("Why it is voided")] string reason) => Books.Run(() =>
    {
        var row = b.FindRow(txn_no);
        var r = b.Posting.Void(row.Id, reason);
        return r.HasErrors ? new { status = "rejected", saved = false, errors = r.Errors }
                           : new { status = "voided", saved = true, message = $"Voided {row.TxnNo}", entry = b.Entry(row.Id, false) } as object;
    });

    [McpServerTool(Name = "delete_entry", Title = "Delete an entry permanently", Destructive = true), Description(
        "Erase an entry permanently, with its history. Cannot be undone except by restoring a backup. " +
        "Only when the user clearly asks to delete; prefer void_entry when they want a record kept.")]
    public string DeleteEntry([Description("Entry number")] string txn_no) => Books.Run(() =>
    {
        var row = b.FindRow(txn_no);
        var r = b.Posting.Delete(row.Id);
        return r.HasErrors ? new { status = "rejected", saved = false, errors = r.Errors }
                           : new { status = "deleted", saved = true, message = $"Deleted {row.TxnNo} ({Books.R(row.Amount)})" } as object;
    });
}
