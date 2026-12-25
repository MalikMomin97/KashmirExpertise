using System.Text;
using BizAccounts.Domain;
using BizAccounts.Services;
using static BizAccounts.Tests.TestHost;

namespace BizAccounts.Tests;

/// <summary>Every report has a place in the catalogue, headline figures and a PDF that opens.</summary>
public class ReportTests : IDisposable
{
    private readonly TestHost h = new();
    private readonly int supplierId;
    public void Dispose() => h.Dispose();

    public ReportTests()
    {
        var p = h.Master.GetProfile();
        p.BusinessName = "Kashmir Test Traders";
        p.Address = "Residency Road, Srinagar";
        p.Phone = "0194 000000";
        h.Master.SaveProfile(p);

        var savings = h.Master.GetPaymentMethods().Single(m => m.Name == "Savings").Id;
        var s = h.Master.SaveSupplier(new Supplier { Name = "Ali Traders", OpeningBalance = 1_000_00, OpeningDate = Day.AddDays(-30) });
        supplierId = s.Id;
        for (int i = 0; i < 40; i++)   // enough rows for more than one PDF page
        {
            var d = Day.AddDays(-i % 14);
            h.Post(new TxnDraft { Type = TxnType.Sale, Date = d, Amount = (1_000 + i * 37) * 100, Payments = Pay(i % 3 == 0 ? h.UpiMethod : h.CashMethod, (1_000 + i * 37) * 100) });
            h.Post(new TxnDraft { Type = TxnType.Expense, Date = d, Amount = (100 + i * 9) * 100, CategoryId = h.Cat(i % 2 == 0 ? "Transport" : "Wages"),
                Payments = Pay(h.CashMethod, (100 + i * 9) * 100), Description = $"Entry {i} with a longer description to test wrapping in narrow columns" });
        }
        h.Post(new TxnDraft { Type = TxnType.Sale, Amount = 2_000_00, Party = "Ravi", Payments = Pay(h.CreditMethod, 2_000_00) });
        h.Post(new TxnDraft { Type = TxnType.SaleReturn, Amount = 150_00, Payments = Pay(h.CashMethod, 150_00) });
        h.Post(new TxnDraft { Type = TxnType.CreditPurchase, Date = Day.AddDays(-20), SupplierId = s.Id, Amount = 5_000_00, InvoiceNo = "INV-1", CategoryId = h.Cat("Purchases"), DueDate = Day.AddDays(-2) });
        h.Post(new TxnDraft { Type = TxnType.CreditorPayment, SupplierId = s.Id, Amount = 2_500_00, Payments = Pay(h.BankMethod, 2_500_00) });
        h.Post(new TxnDraft { Type = TxnType.Saving, Amount = 1_000_00, FromAccountId = h.Cash.Id, ToAccountId = h.Savings.Id });
        h.Post(new TxnDraft { Type = TxnType.Expense, Amount = 400_00, CategoryId = h.Cat("Repairs"), Payments = Pay(savings, 400_00) });
        h.Post(new TxnDraft { Type = TxnType.Drawing, Amount = 700_00, DrawingType = DrawingType.Cash, CategoryId = h.Master.GetCategories().First(c => c.Kind == CategoryKind.Drawing).Id, Payments = Pay(h.CashMethod, 700_00) });
        h.Post(new TxnDraft { Type = TxnType.Contra, Amount = 3_000_00, FromAccountId = h.Cash.Id, ToAccountId = h.Bank.Id, Reference = "slip 44" });
        h.Post(new TxnDraft { Type = TxnType.SpecialEntry, Amount = 300_00, SpecialKind = SpecialKind.LoanGiven, Party = "Brother", Payments = Pay(h.CashMethod, 300_00) });
    }

    private ReportTable Run(ReportKind k) => h.Reports.Run(new ReportRequest
    {
        Kind = k, From = Day.AddDays(-20), To = Day, AccountId = h.Cash.Id, SupplierId = supplierId
    });

    [Fact]
    public void Catalogue_lists_every_report_once()
    {
        Assert.Equal(Enum.GetValues<ReportKind>().OrderBy(k => k), ReportService.Catalogue.Select(c => c.Kind).OrderBy(k => k));
        Assert.All(ReportService.Catalogue, c => Assert.False(string.IsNullOrWhiteSpace(c.Description)));
    }

    [Fact]
    public void Every_report_has_letterhead_figures_and_a_pdf()
    {
        var outDir = Environment.GetEnvironmentVariable("KE_PDF_OUT");   // set to keep the PDFs for a visual check
        foreach (var k in Enum.GetValues<ReportKind>())
        {
            var t = Run(k);
            Assert.Equal("Kashmir Test Traders", t.BusinessName);
            Assert.Contains("Residency Road, Srinagar", t.BusinessDetails);
            Assert.False(string.IsNullOrEmpty(t.Group), k.ToString());
            Assert.NotEmpty(t.Summary);
            Assert.All(t.Summary, f => Assert.False(string.IsNullOrWhiteSpace(f.Value), $"{k}: {f.Label}"));

            var pdf = ReportPdf.Render(t);
            Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
            Assert.True(pdf.Length > 5_000, $"{k} PDF is {pdf.Length} bytes");
            if (outDir != null) File.WriteAllBytes(Path.Combine(outDir, t.FileName(Day.AddDays(-20), Day) + ".pdf"), pdf);
        }
    }

    [Fact]
    public void Long_reports_run_over_several_pages_and_wide_ones_turn_landscape()
    {
        var detail = Run(ReportKind.ExpenseDetail);
        Assert.True(detail.Columns.Count >= ReportPdf.LandscapeFromColumns);
        var text = Encoding.Latin1.GetString(ReportPdf.Render(detail));
        Assert.True(CountPages(text) >= 2, "40+ expense rows should need a second page");
        Assert.Matches(@"/MediaBox\s*\[\s*0\s+0\s+841\.\d+\s+595", text);   // A4 landscape is 842 x 595 points

        var portrait = Encoding.Latin1.GetString(ReportPdf.Render(Run(ReportKind.IncomeExpenseSummary)));
        Assert.Matches(@"/MediaBox\s*\[\s*0\s+0\s+595\.\d+\s+841", portrait);
    }

    private static int CountPages(string pdf) => System.Text.RegularExpressions.Regex.Matches(pdf, @"/Type\s*/Page[^s]").Count;

    [Fact]
    public void Figures_match_the_table()
    {
        var sales = Run(ReportKind.DailySales);
        Assert.Equal(sales.Totals![^1], sales.Summary[0].Value.Replace(Money.Symbol, ""));   // Net sales
        var income = Run(ReportKind.IncomeExpenseSummary);
        Assert.Equal(income.Totals![^1], income.Summary[0].Value.Replace(Money.Symbol, ""));  // Profit / loss
        Assert.Contains(income.HighlightRows, i => income.Rows[i][0].StartsWith("Net sales"));
        var creditors = Run(ReportKind.CreditorOutstanding);
        Assert.Equal("Bad", creditors.Summary.Single(f => f.Label == "Overdue").Tone);          // invoice due 2 days ago
        Assert.Contains(Run(ReportKind.SupplierStatement).Rows, r => r.Contains("INV-1"));         // invoice number shown
        var ledger = Run(ReportKind.AccountLedger);
        Assert.Contains(0, ledger.HighlightRows);                                                // opening balance
    }

    [Fact]
    public void Csv_and_file_name_carry_the_report_identity()
    {
        var t = Run(ReportKind.IncomeExpenseSummary);
        var csv = t.ToCsv();
        Assert.StartsWith("Kashmir Test Traders", csv);
        Assert.Contains("Net sales,", csv);
        Assert.Equal("Income - Expense Summary 2026-09-25 to 2026-10-15", t.FileName(Day.AddDays(-20), Day));
    }
}
