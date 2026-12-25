using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Data;
using BizAccounts.App.Infrastructure;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

/// <summary>A report in the picker, grouped by area (Overview, Sales & customers, Expenses...).</summary>
public record ReportChoice(string Label, ReportKind Value, string Group, string Description)
{
    public override string ToString() => Label;
}

public enum ReportPeriod { Today, Yesterday, ThisWeek, LastWeek, ThisMonth, LastMonth, ThisQuarter, FinancialYear, Custom }

/// <summary>Reports with period presets, key figures, PDF download, print and CSV export (SRS 7, 16.8).</summary>
public partial class ReportsViewModel(ReportService reports, MasterDataService master, IClock clock) : ViewModelBase
{
    public List<ReportChoice> Kinds { get; } = ReportService.Catalogue
        .Select(c => new ReportChoice(ReportService.Label(c.Kind), c.Kind, c.Group, c.Description)).ToList();

    private ICollectionView? _kindsView;
    /// <summary><see cref="Kinds"/> grouped by area for the picker.</summary>
    public ICollectionView KindsView
    {
        get
        {
            if (_kindsView != null) return _kindsView;
            _kindsView = new ListCollectionView(Kinds);
            _kindsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ReportChoice.Group)));
            return _kindsView;
        }
    }

    public List<Choice<ReportPeriod>> Periods { get; } =
    [
        new("Today", ReportPeriod.Today), new("Yesterday", ReportPeriod.Yesterday),
        new("This week", ReportPeriod.ThisWeek), new("Last week", ReportPeriod.LastWeek),
        new("This month", ReportPeriod.ThisMonth), new("Last month", ReportPeriod.LastMonth),
        new("This quarter", ReportPeriod.ThisQuarter), new("Financial year", ReportPeriod.FinancialYear),
        new("Custom dates", ReportPeriod.Custom)
    ];

    public ObservableCollection<MoneyAccount> Accounts { get; } = new();
    public ObservableCollection<Supplier> Suppliers { get; } = new();

    [ObservableProperty] public partial ReportChoice? Kind { get; set; }
    [ObservableProperty] public partial Choice<ReportPeriod>? Period { get; set; }
    [ObservableProperty] public partial DateTime From { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] public partial DateTime To { get; set; } = DateTime.Today;
    [ObservableProperty] public partial MoneyAccount? Account { get; set; }
    [ObservableProperty] public partial Supplier? Supplier { get; set; }
    [ObservableProperty] public partial bool ByPeriod { get; set; }
    [ObservableProperty] public partial ReportTable? Table { get; set; }

    public bool NeedsAccount => Kind != null && ReportService.NeedsAccount(Kind.Value);
    public bool NeedsSupplier => Kind != null && ReportService.NeedsSupplier(Kind.Value);
    public bool SupportsBasis => Kind != null && ReportService.SupportsPeriodBasis(Kind.Value);
    /// <summary>Customer balances are "as of today", so the dates don't apply.</summary>
    public bool UsesDates => Kind?.Value != ReportKind.CustomerBalances;
    public bool HasTable => Table != null;
    public bool HasNotes => Table?.Notes.Count > 0;

    public override bool CanReload => true;

    private bool _quiet;   // set while several filters change together, so the report runs once

    public override void OnActivated()
    {
        _quiet = true;
        Kind ??= Kinds[0];
        Period ??= Periods.First(p => p.Value == ReportPeriod.ThisMonth);
        var a = Account?.Id; var s = Supplier?.Id;
        Fill(Accounts, master.GetAccounts());
        Fill(Suppliers, master.GetSuppliers());
        Account = Accounts.FirstOrDefault(x => x.Id == a) ?? Accounts.FirstOrDefault();
        Supplier = Suppliers.FirstOrDefault(x => x.Id == s) ?? Suppliers.FirstOrDefault();
        if (Period.Value != ReportPeriod.Custom) ApplyPeriod(Period.Value);
        _quiet = false;
        Run();
    }

    /// <summary>Shows one report for the given dates (used by the Dashboard).</summary>
    public void Show(ReportKind kind, DateTime from, DateTime to)
    {
        _quiet = true;
        Kind = Kinds.First(k => k.Value == kind);
        Period = Periods.First(p => p.Value == ReportPeriod.Custom);
        From = from; To = to;
        _quiet = false;
        Run();
    }

    partial void OnKindChanged(ReportChoice? value)
    {
        OnPropertyChanged(nameof(NeedsAccount));
        OnPropertyChanged(nameof(NeedsSupplier));
        OnPropertyChanged(nameof(SupportsBasis));
        OnPropertyChanged(nameof(UsesDates));
        if (!_quiet) Run();
    }

    partial void OnPeriodChanged(Choice<ReportPeriod>? value)
    {
        if (value == null || value.Value == ReportPeriod.Custom) return;
        var was = _quiet;
        _quiet = true;
        ApplyPeriod(value.Value);
        _quiet = was;
        if (!_quiet) Run();
    }

    partial void OnFromChanged(DateTime value) => DatesEdited();
    partial void OnToChanged(DateTime value) => DatesEdited();
    partial void OnAccountChanged(MoneyAccount? value) { if (!_quiet && NeedsAccount) Run(); }
    partial void OnSupplierChanged(Supplier? value) { if (!_quiet && NeedsSupplier) Run(); }
    partial void OnByPeriodChanged(bool value) { if (!_quiet) Run(); }
    partial void OnTableChanged(ReportTable? value)
    {
        OnPropertyChanged(nameof(HasTable));
        OnPropertyChanged(nameof(HasNotes));
    }

    private void DatesEdited()
    {
        if (_quiet) return;
        _quiet = true;
        Period = Periods.First(p => p.Value == ReportPeriod.Custom);
        _quiet = false;
        if (From <= To) Run();
    }

    private void ApplyPeriod(ReportPeriod p)
    {
        var (f, t) = Range(p, clock.Today, master.GetProfile());
        From = DT(f); To = DT(t);
    }

    /// <summary>Dates for a preset. Weeks start on Monday; the financial year comes from the business profile.</summary>
    public static (DateOnly From, DateOnly To) Range(ReportPeriod p, DateOnly today, BusinessProfile profile)
    {
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var month = new DateOnly(today.Year, today.Month, 1);
        var quarter = new DateOnly(today.Year, (today.Month - 1) / 3 * 3 + 1, 1);
        return p switch
        {
            ReportPeriod.Today => (today, today),
            ReportPeriod.Yesterday => (today.AddDays(-1), today.AddDays(-1)),
            ReportPeriod.ThisWeek => (monday, today),
            ReportPeriod.LastWeek => (monday.AddDays(-7), monday.AddDays(-1)),
            ReportPeriod.ThisMonth => (month, today),
            ReportPeriod.LastMonth => (month.AddMonths(-1), month.AddDays(-1)),
            ReportPeriod.ThisQuarter => (quarter, today),
            ReportPeriod.FinancialYear => FinancialYear(today, profile),
            _ => (today, today)
        };
    }

    private static (DateOnly, DateOnly) FinancialYear(DateOnly today, BusinessProfile p)
    {
        // Use the profile's year if today falls in it; otherwise roll its start month forward or back (default April).
        if (p.FinancialYearStart != default && p.FinancialYearEnd >= p.FinancialYearStart &&
            today >= p.FinancialYearStart && today <= p.FinancialYearEnd)
            return (p.FinancialYearStart, today);
        var startMonth = p.FinancialYearStart != default ? p.FinancialYearStart.Month : 4;
        var start = new DateOnly(today.Month >= startMonth ? today.Year : today.Year - 1, startMonth, 1);
        return (start, today);
    }

    [RelayCommand]
    private void Run()
    {
        if (Kind == null) return;
        if (From > To) { Status = "'From' date must be on or before 'To' date."; return; }
        if (NeedsSupplier && Supplier == null) { Table = null; Status = "Add a supplier first."; return; }
        if (NeedsAccount && Account == null) { Table = null; Status = "Add an account first."; return; }
        Status = null;
        Try(() => Table = reports.Run(Request()));
    }

    private ReportRequest Request() => new()
    {
        Kind = Kind!.Value, From = D(From), To = D(To), AccountId = Account?.Id, SupplierId = Supplier?.Id, ByAccountingPeriod = ByPeriod
    };

    [RelayCommand]
    private void DownloadPdf()
    {
        if (Table == null) return;
        var file = Dialogs.SaveFile("Download report as PDF", "PDF document|*.pdf", Table.FileName(D(From), D(To)) + ".pdf");
        if (file == null) return;
        if (!Try(() => ReportPdf.Save(Table, file))) return;
        Notify("PDF saved: " + Path.GetFileName(file));
        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error(ex); }   // no PDF viewer: the file is still saved
    }

    [RelayCommand]
    private void ExportCsv()
    {
        if (Table == null) return;
        var file = Dialogs.SaveFile("Export report", "CSV (opens in Excel)|*.csv", Table.FileName(D(From), D(To)) + ".csv");
        if (file == null) return;
        if (Try(() => File.WriteAllText(file, Table.ToCsv(), new UTF8Encoding(true)))) Notify("Exported to " + file);
    }

    [RelayCommand]
    private void Print()
    {
        if (Table != null) Try(() => ReportPrinter.Print(Table));
    }
}
