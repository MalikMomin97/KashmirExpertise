using System.Text.Json;
using BizAccounts.Domain;
using BizAccounts.Mcp;
using BizAccounts.Services;
using static BizAccounts.Tests.TestHost;

namespace BizAccounts.Tests;

/// <summary>The AI-agent tools, called the way an agent calls them (names, rupees, text dates), against a real database.</summary>
public class McpToolTests : IDisposable
{
    private readonly TestHost h = new();
    private readonly EntryTools entries;
    private readonly ReadTools read;
    private readonly DayTools day;
    private readonly SetupTools setup;
    private readonly BackupTools backups;

    public McpToolTests()
    {
        var b = new Books(h.Db, h.Clock, h.Settings, h.Master, h.Posting, h.Balances, h.Query, h.Closing, h.Dashboard, h.Reports, h.Backup);
        entries = new EntryTools(b); read = new ReadTools(b); day = new DayTools(b); setup = new SetupTools(b); backups = new BackupTools(b);
    }

    public void Dispose() => h.Dispose();

    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement;
    private static string Status(string json) => J(json).GetProperty("status").GetString()!;
    private static string No(string json) => J(json).GetProperty("entry").GetProperty("txn_no").GetString()!;

    [Fact]
    public void Sale_by_name_in_rupees_today()
    {
        var r = entries.AddSale(amount: 200, method: "cash");
        Assert.Equal("saved", Status(r));
        Assert.Equal("SAL-000001", No(r));
        Assert.Equal(200_00, h.Bal(h.Cash));
        var e = J(r).GetProperty("entry");
        Assert.Equal("2026-10-15", e.GetProperty("date").GetString());
        Assert.Equal(200m, e.GetProperty("amount").GetDecimal());
    }

    [Fact]
    public void Missing_method_asks_how_it_was_paid_and_saves_nothing()
    {
        var r = J(entries.AddSale(amount: 200));
        Assert.Equal("rejected", r.GetProperty("status").GetString());
        Assert.Contains("How was it paid", r.GetProperty("error").GetString());
        Assert.Contains("Google Pay / UPI", r.GetProperty("error").GetString());
        Assert.Empty(h.Query.Search(new TxnFilter()));
    }

    [Fact]
    public void Partial_and_loose_names_resolve_and_unknown_names_list_options()
    {
        Assert.Equal("saved", Status(entries.AddExpense(150, "transport", method: "upi", confirm_warnings: true)));
        Assert.Equal(-150_00, h.Bal(h.Bank));
        var bad = J(entries.AddExpense(150, "tea", method: "cash")).GetProperty("error").GetString()!;
        Assert.Contains("Unknown category 'tea'", bad);
        Assert.Contains("Rent", bad);
        Assert.Contains("categories", bad);
    }

    [Fact]
    public void Expenditure_category_makes_an_expenditure()
    {
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 5000_00, Date = Day, Payments = Pay(h.CashMethod, 5000_00) });
        var r = entries.AddExpense(1000, "Equipment", method: "Cash");
        Assert.Equal("Expenditure", J(r).GetProperty("entry").GetProperty("type").GetString());
        Assert.StartsWith("EXD-", No(r));
    }

    [Fact]
    public void Warnings_need_a_second_call_with_confirm()
    {
        var first = J(entries.AddExpense(150, "Rent", method: "Cash"));   // cash would go negative
        Assert.Equal("needs_confirmation", first.GetProperty("status").GetString());
        Assert.Contains("negative", first.GetProperty("warnings")[0].GetString());
        Assert.Empty(h.Query.Search(new TxnFilter()));

        Assert.Equal("saved", Status(entries.AddExpense(150, "Rent", method: "Cash", confirm_warnings: true)));
        Assert.Single(h.Query.Search(new TxnFilter()));
    }

    [Fact]
    public void Credit_sale_split_return_and_customer_receipt()
    {
        var sale = entries.AddSale(amount: 1500, customer: "Rahul",
            payments: [new PayPart("UPI", 500), new PayPart("Credit", 1000)]);
        Assert.Equal("saved", Status(sale));
        Assert.Equal(1000m, J(sale).GetProperty("entry").GetProperty("on_credit").GetDecimal());

        var ret = entries.AddSaleReturn(amount: 200, original_sale_no: "sal-000001", method: "credit");
        Assert.True(Status(ret) == "saved", ret);
        var rec = entries.AddCustomerReceipt("rahul", 800, method: "Cash");
        Assert.True(Status(rec) == "saved", rec);
        Assert.Equal(0, h.Balances.GetCustomerBalances().Where(c => c.Party == "Rahul").Sum(c => c.Balance));   // 1000 owed - 200 returned - 800 paid
    }

    [Fact]
    public void Sale_from_items_uses_their_total()
    {
        var r = entries.AddSale(items: [new ItemInput("Rice", 2.5m, 60), new ItemInput("Oil", 1, 180, 10)], method: "Cash");
        Assert.Equal(320m, J(r).GetProperty("entry").GetProperty("amount").GetDecimal());   // 150 + 170
        Assert.Equal(2, J(r).GetProperty("entry").GetProperty("items").GetArrayLength());
    }

    [Fact]
    public void Edit_changes_amount_and_method_keeping_the_number()
    {
        entries.AddSale(amount: 200, method: "Cash");
        var r = entries.EditEntry("SAL-000001", amount: 250);
        Assert.Equal("saved", Status(r));
        Assert.Equal("SAL-000001", No(r));
        Assert.Equal(250_00, h.Bal(h.Cash));

        Assert.Equal("saved", Status(entries.EditEntry("SAL-000001", method: "UPI", date: "yesterday", description: "corrected")));
        Assert.Equal(0, h.Bal(h.Cash));
        Assert.Equal(250_00, h.Bal(h.Bank));
        var e = J(read.GetEntry("SAL-000001"));
        Assert.Equal("2026-10-14", e.GetProperty("date").GetString());
        Assert.Contains(e.GetProperty("history").EnumerateArray(), x => x.GetProperty("by").GetString()!.Length > 0);
    }

    [Fact]
    public void Edit_of_split_sale_without_new_split_is_refused()
    {
        entries.AddSale(amount: 1500, customer: "Rahul", payments: [new PayPart("UPI", 500), new PayPart("Credit", 1000)]);
        var r = J(entries.EditEntry("SAL-000001", amount: 1800));
        Assert.Equal("rejected", r.GetProperty("status").GetString());
        Assert.Contains("split", r.GetProperty("error").GetString());
        // keeping the amount, other fields still edit fine and the credit part survives
        Assert.Equal("saved", Status(entries.EditEntry("SAL-000001", description: "note")));
        Assert.Equal(1000_00, h.Balances.GetCustomerBalances().Single().Balance);
    }

    [Fact]
    public void Edit_category_switches_expense_to_expenditure()
    {
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 5000_00, Date = Day, Payments = Pay(h.CashMethod, 5000_00) });
        entries.AddExpense(300, "Rent", method: "Cash");
        var r = entries.EditEntry("EXP-000001", category: "Other Expenditure");
        Assert.Equal("saved", Status(r));
        Assert.StartsWith("EXD-", No(r));
    }

    [Fact]
    public void Void_and_delete()
    {
        entries.AddSale(amount: 200, method: "Cash");
        entries.AddSale(amount: 300, method: "Cash");
        Assert.Equal("voided", Status(entries.VoidEntry("SAL-000001", "wrong entry")));
        Assert.Equal("deleted", Status(entries.DeleteEntry("SAL-000002")));
        Assert.Equal(0, h.Bal(h.Cash));
        Assert.Equal("rejected", Status(entries.DeleteEntry("SAL-000002")));
    }

    [Fact]
    public void Supplier_flow_transfer_saving_drawing_and_special()
    {
        Assert.Equal("saved", Status(setup.SaveSupplier("Ali Traders", phone: "98765")));
        Assert.Equal("saved", Status(entries.AddCreditPurchase("ali", 5000, category: "Purchases", invoice_no: "INV-9")));
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 10000_00, Date = Day, Payments = Pay(h.CashMethod, 10000_00) });
        Assert.Equal("saved", Status(entries.PaySupplier("Ali Traders", 2000, method: "Cash")));
        Assert.Equal("saved", Status(entries.AddSupplierCreditNote("Ali Traders", 500)));
        Assert.Equal(2500_00, h.Balances.GetSupplierOutstanding(h.Master.GetSuppliers().Single().Id));

        Assert.Equal("saved", Status(entries.AddTransfer(1000, "cash in hand", "bank account", reference: "SLIP-1")));
        Assert.Equal("saved", Status(entries.AddSaving(500, "Cash in Hand", "Savings Pool")));
        Assert.Equal("saved", Status(entries.AddDrawing(300, "Cash", method: "Cash")));
        Assert.Equal("saved", Status(entries.AddDrawing(100, "goods")));
        Assert.Equal("saved", Status(entries.AddSpecialEntry("LoanGiven", 700, party: "Imran", method: "Cash")));
        Assert.Equal("saved", Status(entries.AddSpecialEntry("memo", description: "Shop closed Friday")));
        Assert.Equal(700_00, h.Balances.GetLoanBalances().Single().Balance);
        Assert.Equal(10000_00 - 2000_00 - 1000_00 - 500_00 - 300_00 - 700_00, h.Bal(h.Cash));
    }

    [Fact]
    public void Reads_overview_search_totals_balances_report()
    {
        entries.AddSale(amount: 200, method: "Cash");
        entries.AddSale(amount: 300, method: "UPI", customer: "Rahul");
        var o = J(read.GetOverview());
        Assert.Equal("2026-10-15", o.GetProperty("today").GetString());
        Assert.Equal(500m, o.GetProperty("today_totals").GetProperty("net_sales").GetDecimal());

        var s = J(read.SearchEntries(text: "rahul"));
        Assert.Equal(1, s.GetProperty("found").GetInt32());
        Assert.Equal(2, J(read.SearchEntries(type: "Sale")).GetProperty("found").GetInt32());

        Assert.Equal(500m, J(read.GetTotals("2026-10-01")).GetProperty("totals").GetProperty("gross_sales").GetDecimal());
        Assert.Equal(200m, J(read.GetBalances()).GetProperty("accounts").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "Cash in Hand").GetProperty("balance").GetDecimal());

        var csv = Path.Combine(h.Folder, "sales.csv");
        var rep = J(read.RunReport("Daily Sales Report", from: "2026-10-01", save_csv_to: csv));
        Assert.True(rep.GetProperty("row_count").GetInt32() > 0);
        Assert.True(File.Exists(csv));
        Assert.Equal("Net sales", rep.GetProperty("summary")[0].GetProperty("Label").GetString());
        var pdf = Path.Combine(h.Folder, "out", "income");                     // ".pdf" is added
        var inc = J(read.RunReport("IncomeExpenseSummary", from: "2026-10-01", save_pdf_to: pdf));
        Assert.EndsWith(".pdf", inc.GetProperty("saved_pdf").GetString());
        Assert.StartsWith("%PDF-", File.ReadAllText(pdf + ".pdf")[..5]);
        Assert.Equal("rejected", Status(read.RunReport("AccountLedger")));     // needs an account
        Assert.Contains("Cash", J(read.GetSetup()).GetProperty("payment_methods").ToString());
    }

    [Fact]
    public void Close_day_blocks_entries_until_reopened()
    {
        entries.AddSale(amount: 200, method: "Cash");
        var c = J(day.CloseDay(counted_cash: 190, notes: "short by 10"));
        Assert.Equal("closed", c.GetProperty("status").GetString());
        Assert.Equal(-10m, c.GetProperty("difference").GetDecimal());
        Assert.Equal(190_00, h.Bal(h.Cash));     // adjustment posted
        Assert.Equal("rejected", Status(entries.AddSale(amount: 50, method: "Cash")));
        Assert.Equal("reopened", Status(day.ReopenDay("today", "forgot a sale")));
        Assert.Equal("saved", Status(entries.AddSale(amount: 50, method: "Cash")));
    }

    [Fact]
    public void Setup_tools_add_and_change_master_data()
    {
        Assert.Equal("saved", Status(setup.SaveAccount("HDFC Current", type: "Bank", opening_balance: 10000, opening_date: "2026-10-01")));
        Assert.Equal("saved", Status(setup.SavePaymentMethod("PhonePe", account: "HDFC")));
        Assert.Equal("saved", Status(setup.SaveCategory("Tea", kind: "Expense")));
        Assert.Equal("saved", Status(entries.AddExpense(40, "Tea", method: "PhonePe")));
        Assert.Equal(10000_00 - 40_00, h.Balances.GetAccountBalance(h.Master.GetAccounts().Single(a => a.Name == "HDFC Current").Id));
        Assert.Equal("saved", Status(setup.SaveCategory("Tea", new_name: "Tea & Snacks")));
        Assert.Contains(h.Master.GetCategories(), c => c.Name == "Tea & Snacks");
        Assert.Equal("rejected", Status(setup.SaveAccount("New Wallet")));   // type required

        Assert.Equal("saved", Status(setup.UpdateSettings(negative_balance_policy: "block", backdate_warn_days: 3)));
        Assert.Equal(NegativeBalancePolicy.Block, h.Settings.NegativeBalancePolicy);
        Assert.Equal("saved", Status(setup.UpdateBusinessProfile(business_name: "Kashmir Expertise Store")));
        Assert.Equal("Kashmir Expertise Store", h.Master.GetProfile().BusinessName);
    }

    [Fact]
    public void Agent_changes_are_marked_in_the_history()
    {
        AuditSource.Tag = "AI agent";
        try
        {
            entries.AddSale(amount: 200, method: "Cash");
            var by = J(read.GetEntry("SAL-000001")).GetProperty("history")[0].GetProperty("by").GetString();
            Assert.EndsWith("(AI agent)", by);
        }
        finally { AuditSource.Tag = null; }
    }

    [Fact]
    public void Backups_and_delete_all_need_the_exact_word()
    {
        entries.AddSale(amount: 200, method: "Cash");
        Assert.Equal("saved", Status(backups.BackupNow()));
        Assert.Contains("manual_", backups.ListBackups());
        Assert.Equal("rejected", Status(backups.DeleteAllData("delete")));
        Assert.Single(h.Query.Search(new TxnFilter()));
        if (Books.AppIsOpen()) return;      // the real app is open on this PC; that path is refused by design
        Assert.Equal("deleted", Status(backups.DeleteAllData("DELETE")));
        Assert.Empty(h.Query.Search(new TxnFilter()));
    }
}
