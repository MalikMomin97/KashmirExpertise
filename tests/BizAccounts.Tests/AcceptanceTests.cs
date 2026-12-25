using BizAccounts.Data;
using BizAccounts.Domain;
using BizAccounts.Services;
using static BizAccounts.Tests.TestHost;

namespace BizAccounts.Tests;

/// <summary>Maps to SRS section 13 acceptance criteria and section 4 business rules.</summary>
public class AcceptanceTests
{
    [Fact]
    public void Creates_database_with_seeded_setup()
    {
        using var h = new TestHost();
        Assert.Equal("My Business", h.Master.GetProfile().BusinessName);
        Assert.Equal(3, h.Master.GetAccounts().Count);
        Assert.NotEmpty(h.Master.GetCategories(CategoryKind.Expense));
    }

    [Fact]
    public void Cash_sale_increases_cash_and_sales()
    {
        using var h = new TestHost();
        var t = h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 5_000_00, Payments = Pay(h.CashMethod, 5_000_00) });
        Assert.StartsWith("SAL-", t.TxnNo);
        Assert.Equal(5_000_00, h.Bal(h.Cash));
        var tot = h.Dashboard.GetTotals(Day, Day);
        Assert.Equal(5_000_00, tot.CashSales);
        Assert.Equal(5_000_00, tot.NetSales);
    }

    [Fact]
    public void Upi_sale_increases_mapped_bank_account()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_200_00, Payments = Pay(h.UpiMethod, 1_200_00) });
        Assert.Equal(1_200_00, h.Bal(h.Bank));
        Assert.Equal(0, h.Bal(h.Cash));
        Assert.Equal(1_200_00, h.Dashboard.GetTotals(Day, Day).BankSales);
    }

    [Fact]
    public void Split_and_credit_sale_records_receivable_and_receipt_reduces_it()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft
        {
            Type = TxnType.Sale, Amount = 10_000_00, Party = "Ravi",
            Payments = [new() { PaymentMethodId = h.CashMethod, Amount = 3_000_00 },
                        new() { PaymentMethodId = h.CreditMethod, Amount = 7_000_00 }]
        });
        Assert.Equal(3_000_00, h.Bal(h.Cash));
        Assert.Equal(7_000_00, h.Balances.GetCustomerBalances().Single().Balance);

        h.Post(new TxnDraft { Type = TxnType.CustomerReceipt, Amount = 2_000_00, Party = "ravi", Payments = Pay(h.BankMethod, 2_000_00) });
        Assert.Equal(5_000_00, h.Balances.GetCustomerBalances().Single().Balance);
        Assert.Equal(2_000_00, h.Bal(h.Bank));
    }

    [Fact]
    public void Credit_sale_requires_customer()
    {
        using var h = new TestHost();
        var r = h.Posting.Post(new TxnDraft { Type = TxnType.Sale, Date = Day, Amount = 100_00, Payments = Pay(h.CreditMethod, 100_00) });
        Assert.Contains(r.Errors, e => e.Contains("Customer"));
    }

    [Fact]
    public void Sale_items_set_the_total()
    {
        using var h = new TestHost();
        var t = h.Post(new TxnDraft
        {
            Type = TxnType.Sale, Payments = Pay(h.CashMethod, 250_00),
            Items = [new() { Description = "Widget", QuantityMilli = 2500, Rate = 100_00, Discount = 0 }]
        });
        Assert.Equal(250_00, t.Amount);
    }

    [Fact]
    public void Expense_decreases_account_and_increases_expense()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 5_000_00, Payments = Pay(h.CashMethod, 5_000_00) });
        h.Post(new TxnDraft { Type = TxnType.Expense, Amount = 1_000_00, CategoryId = h.Cat("Electricity"), Payments = Pay(h.CashMethod, 1_000_00) });
        Assert.Equal(4_000_00, h.Bal(h.Cash));
        var tot = h.Dashboard.GetTotals(Day, Day);
        Assert.Equal(1_000_00, tot.Expenses);
        Assert.Equal(4_000_00, tot.BusinessResult);
    }

    [Fact]
    public void Expense_requires_category_and_payment()
    {
        using var h = new TestHost();
        var r = h.Posting.Post(new TxnDraft { Type = TxnType.Expense, Date = Day, Amount = 10_00 });
        Assert.Contains(r.Errors, e => e.Contains("Category"));
        Assert.Contains(r.Errors, e => e.Contains("payment"));
    }

    [Fact]
    public void Drawing_is_not_an_operating_expense()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 5_000_00, Payments = Pay(h.CashMethod, 5_000_00) });
        h.Post(new TxnDraft { Type = TxnType.Drawing, Amount = 2_000_00, DrawingType = DrawingType.Cash, Payments = Pay(h.CashMethod, 2_000_00) });
        var tot = h.Dashboard.GetTotals(Day, Day);
        Assert.Equal(2_000_00, tot.Drawings);
        Assert.Equal(0, tot.OperatingExpenses);
        Assert.Equal(5_000_00, tot.BusinessResult);
        Assert.Equal(3_000_00, h.Bal(h.Cash));
    }

    [Fact]
    public void Credit_purchase_then_partial_payment_reduces_supplier_and_cash()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 8_000_00, Payments = Pay(h.CashMethod, 8_000_00) });
        var s = h.Master.SaveSupplier(new Supplier { Name = "ABC Traders", OpeningBalance = 1_000_00, OpeningDate = Day.AddDays(-30) });
        h.Post(new TxnDraft { Type = TxnType.CreditPurchase, SupplierId = s.Id, Amount = 5_000_00, InvoiceNo = "INV-1",
            CategoryId = h.Cat("Purchases"), DueDate = Day.AddDays(10) });
        Assert.Equal(6_000_00, h.Balances.GetSupplierOutstanding(s.Id));

        h.Post(new TxnDraft { Type = TxnType.CreditorPayment, SupplierId = s.Id, Amount = 2_500_00, Payments = Pay(h.CashMethod, 2_500_00) });
        Assert.Equal(3_500_00, h.Balances.GetSupplierOutstanding(s.Id));
        Assert.Equal(5_500_00, h.Bal(h.Cash));

        // Creditor payment must not create a second expense (SRS 4.1).
        var tot = h.Dashboard.GetTotals(Day, Day);
        Assert.Equal(5_000_00, tot.OperatingExpenses);
        Assert.Equal(2_500_00, tot.CreditorPayments);

        var stmt = h.Reports.Run(new ReportRequest { Kind = ReportKind.SupplierStatement, From = Day, To = Day, SupplierId = s.Id });
        Assert.Equal(3, stmt.Rows.Count); // opening + purchase + payment
    }

    [Fact]
    public void Duplicate_invoice_for_supplier_is_rejected()
    {
        using var h = new TestHost();
        var s = h.Master.SaveSupplier(new Supplier { Name = "S1", OpeningDate = Day });
        h.Post(new TxnDraft { Type = TxnType.CreditPurchase, SupplierId = s.Id, Amount = 100_00, InvoiceNo = "A1" });
        var r = h.Posting.Post(new TxnDraft { Type = TxnType.CreditPurchase, Date = Day, SupplierId = s.Id, Amount = 200_00, InvoiceNo = "A1" });
        Assert.True(r.HasErrors);
    }

    [Fact]
    public void Overpayment_policy_warns_or_blocks()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_000_00, Payments = Pay(h.CashMethod, 1_000_00) });
        var s = h.Master.SaveSupplier(new Supplier { Name = "S1", OpeningBalance = 100_00, OpeningDate = Day });
        var d = new TxnDraft { Type = TxnType.CreditorPayment, Date = Day, SupplierId = s.Id, Amount = 200_00, Payments = Pay(h.CashMethod, 200_00) };
        var r = h.Posting.Post(d);
        Assert.True(r.NeedsConfirmation);
        h.Settings.OverpaymentPolicy = OverpaymentPolicy.Block;
        Assert.True(h.Posting.Post(d, confirmWarnings: true).HasErrors);
    }

    [Fact]
    public void Contra_entries_move_funds_without_affecting_profit()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 20_000_00, Payments = Pay(h.CashMethod, 20_000_00) });
        h.Post(new TxnDraft { Type = TxnType.Contra, Amount = 10_000_00, FromAccountId = h.Cash.Id, ToAccountId = h.Bank.Id, Reference = "SLIP1" });
        h.Post(new TxnDraft { Type = TxnType.Contra, Amount = 3_000_00, FromAccountId = h.Bank.Id, ToAccountId = h.Cash.Id, Reference = "CHQ1" });
        Assert.Equal(13_000_00, h.Bal(h.Cash));
        Assert.Equal(7_000_00, h.Bal(h.Bank));
        Assert.Equal(20_000_00, h.Balances.GetAccountBalances().Sum(b => b.Balance));
        var tot = h.Dashboard.GetTotals(Day, Day);
        Assert.Equal(20_000_00, tot.BusinessResult);
        Assert.Equal(0, tot.OperatingExpenses);
    }

    [Fact]
    public void Contra_same_account_is_rejected()
    {
        using var h = new TestHost();
        var r = h.Posting.Post(new TxnDraft { Type = TxnType.Contra, Date = Day, Amount = 10_00, FromAccountId = h.Cash.Id, ToAccountId = h.Cash.Id });
        Assert.Contains(r.Errors, e => e.Contains("different"));
    }

    [Fact]
    public void Saving_moves_money_to_savings_pool_and_is_not_expense()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 2_000_00, Payments = Pay(h.CashMethod, 2_000_00) });
        h.Post(new TxnDraft { Type = TxnType.Saving, Amount = 500_00, FromAccountId = h.Cash.Id, ToAccountId = h.Savings.Id });
        Assert.Equal(1_500_00, h.Bal(h.Cash));
        Assert.Equal(500_00, h.Bal(h.Savings));
        var tot = h.Dashboard.GetTotals(Day, Day);
        Assert.Equal(0, tot.OperatingExpenses);
        Assert.Equal(500_00, tot.WorkbookTotalOutflow);  // workbook-compatible figure still available
        Assert.Equal(2_000_00, tot.BusinessResult);
    }

    [Fact]
    public void Ledger_and_daily_summary_are_consistent()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 5_000_00, Payments = Pay(h.CashMethod, 5_000_00), Date = Day.AddDays(-1) });
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_000_00, Payments = Pay(h.CashMethod, 1_000_00) });
        h.Post(new TxnDraft { Type = TxnType.Expense, Amount = 300_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 300_00) });
        h.Post(new TxnDraft { Type = TxnType.Contra, Amount = 2_000_00, FromAccountId = h.Cash.Id, ToAccountId = h.Bank.Id, Reference = "x" });

        var day = h.Closing.GetSummary(Day, h.Cash.Id);
        Assert.Equal(5_000_00, day.OpeningCash);
        Assert.Equal(1_000_00, day.CashReceipts);
        Assert.Equal(300_00, day.CashPayments);
        Assert.Equal(2_000_00, day.ContraOut);
        Assert.Equal(h.Bal(h.Cash), day.ExpectedClosingCash);

        var ledger = h.Reports.Run(new ReportRequest { Kind = ReportKind.AccountLedger, From = Day.AddDays(-5), To = Day, AccountId = h.Cash.Id });
        Assert.Equal(Money.Format(h.Bal(h.Cash), false), ledger.Totals![^1]);
    }

    [Fact]
    public void Closed_day_blocks_posting_until_reopened()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_000_00, Payments = Pay(h.CashMethod, 1_000_00) });
        var r = h.Closing.CloseDay(Day, h.Cash.Id, 990_00, "short by 10", postAdjustment: true);
        Assert.True(r.Saved, string.Join(";", r.Errors));
        Assert.Equal(990_00, h.Bal(h.Cash));

        var blocked = h.Posting.Post(new TxnDraft { Type = TxnType.Sale, Date = Day, Amount = 1_00, Payments = Pay(h.CashMethod, 1_00) });
        Assert.Contains(blocked.Errors, e => e.Contains("closed"));

        Assert.True(h.Closing.Reopen(Day, "late entry").Saved);
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_00, Payments = Pay(h.CashMethod, 1_00) });
    }

    [Fact]
    public void Difference_requires_note()
    {
        using var h = new TestHost();
        var r = h.Closing.CloseDay(Day, h.Cash.Id, 5_00, null, false);
        Assert.True(r.HasErrors);
    }

    [Fact]
    public void Void_keeps_record_removes_effect_and_audits()
    {
        using var h = new TestHost();
        var t = h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 700_00, Payments = Pay(h.CashMethod, 700_00) });
        Assert.True(h.Posting.Void(t.Id, "entered twice").Saved);
        Assert.Equal(0, h.Bal(h.Cash));
        var d = h.Query.GetDetail(t.Id)!;
        Assert.Equal(TxnStatus.Voided, d.Txn.Status);
        Assert.Contains(d.History, a => a.Action == "Void");
        Assert.Contains(d.History, a => a.Action == "Post");
        Assert.True(h.Posting.Void(t.Id, "again").HasErrors);
    }

    [Fact]
    public void Edit_details_is_audited()
    {
        using var h = new TestHost();
        var t = h.Post(new TxnDraft { Type = TxnType.Expense, Amount = 10_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 10_00), Description = "old" });
        h.Posting.EditDetails(t.Id, "new", "R1", null, "2026-09", null, null);
        var d = h.Query.GetDetail(t.Id)!;
        Assert.Equal("new", d.Txn.Description);
        Assert.Equal("2026-09", d.Txn.AccountingPeriod);
        Assert.Contains(d.History, a => a.Action == "Edit" && a.OldValue!.Contains("old"));
    }

    [Fact]
    public void Validation_rules()
    {
        using var h = new TestHost();
        Assert.True(h.Posting.Post(new TxnDraft { Type = TxnType.Sale, Date = Day, Amount = 0, Payments = Pay(h.CashMethod, 0) }).HasErrors);
        Assert.True(h.Posting.Post(new TxnDraft { Type = TxnType.Sale, Date = Day.AddDays(1), Amount = 1_00, Payments = Pay(h.CashMethod, 1_00) }).HasErrors);
        Assert.True(h.Posting.Post(new TxnDraft { Type = TxnType.Sale, Date = Day, Amount = 2_00, Payments = Pay(h.CashMethod, 1_00) }).HasErrors);
        Assert.True(h.Posting.Post(new TxnDraft { Type = TxnType.Expense, Date = Day, Amount = 1_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CreditMethod, 1_00) }).HasErrors);
        // before account opening date
        Assert.True(h.Posting.Post(new TxnDraft { Type = TxnType.Sale, Date = Day.AddDays(-60), Amount = 1_00, Payments = Pay(h.CashMethod, 1_00) }).HasErrors);
    }

    [Fact]
    public void Negative_balance_and_duplicate_warnings()
    {
        using var h = new TestHost();
        var d = new TxnDraft { Type = TxnType.Expense, Date = Day, Amount = 50_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 50_00) };
        var r = h.Posting.Post(d);
        Assert.True(r.NeedsConfirmation);
        Assert.Contains(r.Warnings, w => w.Contains("negative"));
        h.Posting.Post(d, true);
        var r2 = h.Posting.Post(new TxnDraft { Type = TxnType.Expense, Date = Day, Amount = 50_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 50_00) });
        Assert.Contains(r2.Warnings, w => w.Contains("duplicate"));
        h.Settings.NegativeBalancePolicy = NegativeBalancePolicy.Block;
        Assert.True(h.Posting.Post(d, true).HasErrors);
    }

    [Fact]
    public void Sales_return_linked_to_sale_cannot_exceed_it()
    {
        using var h = new TestHost();
        var sale = h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_000_00, Payments = Pay(h.CashMethod, 1_000_00) });
        h.Post(new TxnDraft { Type = TxnType.SaleReturn, OriginalTxnId = sale.Id, Amount = 400_00, Payments = Pay(h.CashMethod, 400_00) });
        Assert.Equal(600_00, h.Bal(h.Cash));
        Assert.Equal(600_00, h.Dashboard.GetTotals(Day, Day).NetSales);
        var r = h.Posting.Post(new TxnDraft { Type = TxnType.SaleReturn, Date = Day, OriginalTxnId = sale.Id, Amount = 700_00, Payments = Pay(h.CashMethod, 700_00) }, true);
        Assert.True(r.HasErrors);
        Assert.True(h.Posting.Void(sale.Id, "x").HasErrors); // has linked return
    }

    [Fact]
    public void Special_register_memo_and_loans()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.SpecialEntry, Amount = 0, SpecialKind = SpecialKind.Memo, Description = "note only", CategoryId = h.Cat("Note") });
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_000_00, Payments = Pay(h.CashMethod, 1_000_00) });
        h.Post(new TxnDraft { Type = TxnType.SpecialEntry, Amount = 300_00, SpecialKind = SpecialKind.LoanGiven, Party = "Brother", Payments = Pay(h.CashMethod, 300_00) });
        h.Post(new TxnDraft { Type = TxnType.SpecialEntry, Amount = 100_00, SpecialKind = SpecialKind.RepaymentReceived, Party = "Brother", MoneyIn = true, Payments = Pay(h.CashMethod, 100_00) });
        Assert.Equal(800_00, h.Bal(h.Cash));
        Assert.Equal(200_00, h.Balances.GetLoanBalances().Single().Balance);
        Assert.Equal(0, h.Dashboard.GetTotals(Day, Day).Expenses);
    }

    [Fact]
    public void Accounting_period_basis_in_reports()
    {
        using var h = new TestHost();
        h.Clock.Today = new DateOnly(2026, 10, 5);
        h.Post(new TxnDraft { Type = TxnType.Expense, Date = new DateOnly(2026, 10, 5), Amount = 900_00, AccountingPeriod = "2026-09",
            CategoryId = h.Cat("Wages"), Payments = Pay(h.CashMethod, 900_00) });
        var sept = h.Dashboard.GetTotals(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), byAccountingPeriod: true);
        var septByDate = h.Dashboard.GetTotals(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30));
        Assert.Equal(900_00, sept.Expenses);
        Assert.Equal(0, septByDate.Expenses);
    }

    [Fact]
    public void Search_ignores_case_finds_suppliers_and_takes_symbols_literally()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 100_00, Party = "Asha Stores", Description = "50% deposit", Payments = TestHost.Pay(h.CashMethod, 100_00) });
        var supplier = h.Master.SaveSupplier(new Supplier { Name = "City Packaging", OpeningDate = Day });
        h.Post(new TxnDraft { Type = TxnType.CreditPurchase, Amount = 70_00, SupplierId = supplier.Id, CategoryId = h.Cat("Purchases") });

        Assert.Single(h.Query.Search(new TxnFilter { Text = "asha" }));
        Assert.Single(h.Query.Search(new TxnFilter { Text = "PACKAG" }));
        Assert.Single(h.Query.Search(new TxnFilter { Text = "50%" }));
        Assert.Empty(h.Query.Search(new TxnFilter { Text = "5%t" }));
        Assert.Empty(h.Query.Search(new TxnFilter { Text = "a_ha" }));
        Assert.Equal(2, h.Query.Search(new TxnFilter { Text = "-00000" }).Count);
    }

    [Fact]
    public void Search_by_date_and_type()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_00, Payments = Pay(h.CashMethod, 1_00), Reference = "ABC" });
        h.Post(new TxnDraft { Type = TxnType.Expense, Amount = 1_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 1_00) });
        Assert.Single(h.Query.Search(new TxnFilter { From = Day, To = Day, Types = [TxnType.Sale] }));
        Assert.Single(h.Query.Search(new TxnFilter { Text = "ABC" }));
        Assert.Equal(2, h.Query.Search(new TxnFilter { AccountId = h.Cash.Id }).Count);
    }

    [Fact]
    public void All_reports_run()
    {
        using var h = new TestHost();
        var s = h.Master.SaveSupplier(new Supplier { Name = "S1", OpeningDate = Day });
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_000_00, Payments = Pay(h.CashMethod, 1_000_00) });
        foreach (var k in Enum.GetValues<ReportKind>())
        {
            var t = h.Reports.Run(new ReportRequest { Kind = k, From = Day.AddDays(-10), To = Day, AccountId = h.Cash.Id, SupplierId = s.Id });
            Assert.NotEmpty(t.Columns);
            Assert.False(string.IsNullOrEmpty(t.ToCsv()));
        }
    }

    [Fact]
    public void Backup_and_restore_round_trip()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_000_00, Payments = Pay(h.CashMethod, 1_000_00) });
        var file = h.Backup.CreateBackup();
        Assert.True(File.Exists(file));
        Assert.Null(BackupService.Validate(file));

        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 500_00, Payments = Pay(h.CashMethod, 500_00) });
        Assert.Equal(1_500_00, h.Bal(h.Cash));

        var safety = h.Backup.Restore(file);
        Assert.True(File.Exists(safety));
        Assert.Equal(1_000_00, h.Bal(h.Cash));

        // invalid file is rejected without touching current data
        var junk = Path.Combine(h.Folder, "junk.db");
        File.WriteAllText(junk, "not a database");
        Assert.Throws<BusinessRuleException>(() => h.Backup.Restore(junk));
        Assert.Equal(1_000_00, h.Bal(h.Cash));
    }

    [Fact]
    public void Auto_backup_prunes_to_retention()
    {
        using var h = new TestHost();
        h.Settings.BackupRetention = 2;
        for (int i = 0; i < 4; i++) h.Backup.AutoBackup();
        Assert.Equal(2, Directory.GetFiles(h.Backup.BackupFolder, "auto_*.db").Length);
    }

    // ---- Full edit and permanent delete ---------------------------------------------

    [Fact]
    public void Update_changes_amount_account_date_and_items_keeping_number()
    {
        using var h = new TestHost();
        var t = h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_000_00, Payments = Pay(h.CashMethod, 1_000_00) });
        var r = h.Posting.Update(t.Id, new TxnDraft
        {
            Type = TxnType.Sale, Date = Day.AddDays(-1), Party = "Ravi",
            Items = [new SaleItemDraft { Description = "Shirt", QuantityMilli = 3000, Rate = 500_00 }],
            Payments = [new() { PaymentMethodId = h.UpiMethod, Amount = 1_000_00 }, new() { PaymentMethodId = h.CreditMethod, Amount = 500_00 }]
        }, confirmWarnings: true);
        Assert.True(r.Saved, string.Join("; ", r.Errors));

        var d = h.Query.GetDetail(t.Id)!;
        Assert.Equal(t.TxnNo, d.Txn.TxnNo);
        Assert.Equal(1_500_00, d.Txn.Amount);
        Assert.Equal(Day.AddDays(-1), d.Txn.Date);
        Assert.Single(d.Items);
        Assert.Equal(0, h.Bal(h.Cash));
        Assert.Equal(1_000_00, h.Bal(h.Bank));
        Assert.Equal(500_00, h.Balances.GetCustomerBalances().Single().Balance);
        Assert.Contains(d.History, a => a.Action == "Edit" && a.OldValue!.Contains("100000"));
        Assert.Single(h.Query.Search(new TxnFilter { IncludeVoided = true }));
    }

    [Fact]
    public void Update_leaves_the_old_version_out_of_balance_and_duplicate_checks()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 500_00, Payments = Pay(h.CashMethod, 500_00) });
        var exp = h.Post(new TxnDraft { Type = TxnType.Expense, Amount = 500_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 500_00) });

        // Saving it unchanged is neither a duplicate of itself nor a negative balance.
        var same = h.Posting.Update(exp.Id, new TxnDraft { Type = TxnType.Expense, Date = Day, Amount = 500_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 500_00) });
        Assert.True(same.Saved);
        Assert.Empty(same.Warnings);

        var more = h.Posting.Update(exp.Id, new TxnDraft { Type = TxnType.Expense, Date = Day, Amount = 600_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 600_00) });
        Assert.False(more.Saved);
        Assert.Contains(more.Warnings, w => w.Contains("negative") && w.Contains(Money.Format(500_00)));
        Assert.Equal(0, h.Bal(h.Cash)); // nothing changed until confirmed
        Assert.Equal(TxnStatus.Posted, h.Query.GetDetail(exp.Id)!.Txn.Status);
    }

    [Fact]
    public void Failed_update_changes_nothing_and_type_change_renumbers()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 900_00, Payments = Pay(h.CashMethod, 900_00) });
        var exp = h.Post(new TxnDraft { Type = TxnType.Expense, Amount = 100_00, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 100_00) });

        Assert.True(h.Posting.Update(exp.Id, new TxnDraft { Type = TxnType.Expense, Date = Day, Amount = 0, CategoryId = h.Cat("Rent"), Payments = Pay(h.CashMethod, 0) }).HasErrors);
        var d = h.Query.GetDetail(exp.Id)!;
        Assert.Equal(100_00, d.Txn.Amount);
        Assert.Equal(TxnStatus.Posted, d.Txn.Status);
        Assert.Equal(800_00, h.Bal(h.Cash));

        var r = h.Posting.Update(exp.Id, new TxnDraft { Type = TxnType.Drawing, Date = Day, Amount = 100_00, Payments = Pay(h.CashMethod, 100_00) }, true);
        Assert.True(r.Saved, string.Join("; ", r.Errors));
        Assert.StartsWith(TxnTypeInfo.Prefix(TxnType.Drawing) + "-", r.Txn!.TxnNo);
        Assert.Equal(0, h.Dashboard.GetTotals(Day, Day).Expenses);
    }

    [Fact]
    public void Delete_erases_entry_lines_and_history()
    {
        using var h = new TestHost();
        var t = h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 700_00, Payments = Pay(h.CashMethod, 700_00) });
        Assert.True(h.Posting.Delete(t.Id).Saved);
        Assert.Null(h.Query.GetDetail(t.Id));
        Assert.Equal(0, h.Bal(h.Cash));
        Assert.Empty(h.Query.Search(new TxnFilter { IncludeVoided = true }));
        using var ctx = h.Db.Create();
        Assert.False(ctx.AuditLogs.Any(a => a.EntityName == "Txn" && a.EntityId == t.Id));
        Assert.False(ctx.TxnLines.Any());
    }

    [Fact]
    public void Delete_and_update_respect_closed_days_and_linked_returns()
    {
        using var h = new TestHost();
        var sale = h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 1_000_00, Payments = Pay(h.CashMethod, 1_000_00) });
        var ret = h.Post(new TxnDraft { Type = TxnType.SaleReturn, OriginalTxnId = sale.Id, Amount = 100_00, Payments = Pay(h.CashMethod, 100_00) });
        Assert.True(h.Posting.Delete(sale.Id).HasErrors);
        Assert.True(h.Posting.Update(sale.Id, new TxnDraft { Type = TxnType.Sale, Date = Day, Amount = 50_00, Payments = Pay(h.CashMethod, 50_00) }, true).HasErrors);

        Assert.True(h.Closing.CloseDay(Day, h.Cash.Id, 900_00, null, false).Saved);
        Assert.Contains(h.Posting.Delete(ret.Id).Errors, e => e.Contains("closed"));
        Assert.Contains(h.Posting.Update(ret.Id, new TxnDraft { Type = TxnType.SaleReturn, Date = Day, OriginalTxnId = sale.Id, Amount = 50_00, Payments = Pay(h.CashMethod, 50_00) }, true).Errors, e => e.Contains("closed"));

        Assert.True(h.Closing.Reopen(Day, "fix").Saved);
        Assert.True(h.Posting.Delete(ret.Id).Saved);
        Assert.True(h.Posting.Delete(sale.Id).Saved);
    }

    // ---- Delete all data, morning backup, data folder ---------------------------------

    [Fact]
    public void Erase_all_data_starts_fresh_and_keeps_a_verified_safety_copy()
    {
        using var h = new TestHost();
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 700_00, Payments = Pay(h.CashMethod, 700_00) });
        var p = h.Master.GetProfile(); p.BusinessName = "Kashmir Shop"; h.Master.SaveProfile(p);

        var safety = h.Backup.EraseAllData(Day);

        Assert.Empty(h.Query.Search(new TxnFilter { IncludeVoided = true }));
        Assert.Equal("My Business", h.Master.GetProfile().BusinessName);
        Assert.Equal(3, h.Master.GetAccounts().Count);           // seeded again, as on first run
        Assert.Equal(0, h.Balances.GetAccountBalances().Sum(a => a.Balance));
        Assert.Null(BackupService.Validate(safety, expectTxnCount: 1));
        Assert.True(File.Exists(safety));
    }

    [Fact]
    public void Daily_backup_runs_once_a_day_and_keeps_thirty()
    {
        using var h = new TestHost();
        Assert.False(h.Backup.HasDailyBackupToday());
        Assert.NotNull(h.Backup.DailyBackup());
        Assert.True(h.Backup.HasDailyBackupToday());
        Assert.Null(h.Backup.DailyBackup());                     // already done today

        for (int i = 1; i <= 35; i++)
        {
            h.Clock.Today = Day.AddDays(i);
            h.Backup.DailyBackup();
        }
        Assert.Equal(BackupService.DailyBackupsKept, Directory.GetFiles(h.Backup.BackupFolder, "daily_*.db").Length);
    }

    [Fact]
    public void Old_data_folder_is_moved_to_the_new_name_once()
    {
        var root = Path.Combine(Path.GetTempPath(), "ke_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "BizAccounts", "Data"));
            File.WriteAllText(Path.Combine(root, "BizAccounts", "Data", "business.db"), "x");

            Assert.Equal(Path.Combine(root, "BizAccounts"), Db.ResolveDataFolder(root));   // looking never moves
            Db.MoveLegacyFolder(root);
            var folder = Db.ResolveDataFolder(root);
            Assert.Equal(Path.Combine(root, "KashmirExpertise"), folder);
            Assert.True(File.Exists(Path.Combine(folder, "Data", "business.db")));
            Assert.False(Directory.Exists(Path.Combine(root, "BizAccounts")));
            Db.MoveLegacyFolder(root);                                                        // nothing left to move
            Assert.Equal(folder, Db.ResolveDataFolder(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Morning_task_definition_is_valid_xml_with_catch_up()
    {
        var xml = BackupScheduler.BuildTaskXml(@"C:\Apps\Kashmir & Co\KashmirExpertise.exe", BackupScheduler.At);
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        System.Xml.Linq.XNamespace n = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal(@"C:\Apps\Kashmir & Co\KashmirExpertise.exe", doc.Descendants(n + "Command").Single().Value);
        Assert.Equal("--daily-backup", doc.Descendants(n + "Arguments").Single().Value);
        Assert.Equal("true", doc.Descendants(n + "StartWhenAvailable").Single().Value);
        Assert.EndsWith("T06:00:00", doc.Descendants(n + "StartBoundary").Single().Value);
    }

    /// <summary>Touches the real Windows Task Scheduler, so it only runs when KE_TASK_TEST=1.
    /// Uses its own task name and removes it again.</summary>
    [Fact]
    public void Morning_task_registers_and_unregisters_in_windows()
    {
        if (Environment.GetEnvironmentVariable("KE_TASK_TEST") != "1") return;
        const string name = "KashmirExpertise Daily Backup (test)";
        try
        {
            BackupScheduler.Register(@"C:\Windows\System32\notepad.exe", name);
            Assert.True(BackupScheduler.IsRegistered(name));
            BackupScheduler.Register(@"C:\Windows\System32\notepad.exe", name);   // updating is fine
        }
        finally { BackupScheduler.Unregister(name); }
        Assert.False(BackupScheduler.IsRegistered(name));
    }

    /// <summary>Uninstalling one copy of the app removes its own morning task but never another copy's.</summary>
    [Fact]
    public void Uninstall_removes_only_its_own_morning_task()
    {
        if (Environment.GetEnvironmentVariable("KE_TASK_TEST") != "1") return;
        const string name = "KashmirExpertise Daily Backup (uninstall test)";
        try
        {
            BackupScheduler.Register(@"C:\Windows\System32\notepad.exe", name);
            Assert.Equal(@"C:\Windows\System32\notepad.exe", BackupScheduler.RegisteredExe(name));
            Assert.False(BackupScheduler.UnregisterIfInside(@"C:\Windows\System", name));   // a different folder (prefix only)
            Assert.True(BackupScheduler.IsRegistered(name));
            Assert.True(BackupScheduler.UnregisterIfInside(@"C:\Windows\System32", name));
            Assert.False(BackupScheduler.IsRegistered(name));
            Assert.Null(BackupScheduler.RegisteredExe(name));
        }
        finally { BackupScheduler.Unregister(name); }
    }

    [Fact]
    public void Pre_update_backups_keep_the_last_five()
    {
        using var h = new TestHost();
        for (int i = 0; i < 7; i++) h.Backup.PreUpdateBackup();
        Assert.Equal(5, Directory.GetFiles(h.Backup.BackupFolder, "preupdate_business_*.db").Length);
        Assert.Null(BackupService.Validate(Directory.GetFiles(h.Backup.BackupFolder, "preupdate_business_*.db")[0]));
    }
}
