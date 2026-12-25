using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using BizAccounts.App.Infrastructure;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

/// <summary>Reports with date filters, print and CSV export (SRS 7, 16.8).</summary>
public partial class ReportsViewModel(ReportService reports, MasterDataService master, IClock clock) : ViewModelBase
{
    public List<Choice<ReportKind>> Kinds { get; } =
        Enum.GetValues<ReportKind>().Select(k => new Choice<ReportKind>(ReportService.Label(k), k)).ToList();
    public ObservableCollection<MoneyAccount> Accounts { get; } = new();
    public ObservableCollection<Supplier> Suppliers { get; } = new();

    [ObservableProperty] public partial Choice<ReportKind>? Kind { get; set; }
    [ObservableProperty] public partial DateTime From { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] public partial DateTime To { get; set; } = DateTime.Today;
    [ObservableProperty] public partial MoneyAccount? Account { get; set; }
    [ObservableProperty] public partial Supplier? Supplier { get; set; }
    [ObservableProperty] public partial bool ByPeriod { get; set; }
    [ObservableProperty] public partial ReportTable? Table { get; set; }

    public bool NeedsAccount => Kind != null && ReportService.NeedsAccount(Kind.Value);
    public bool NeedsSupplier => Kind != null && ReportService.NeedsSupplier(Kind.Value);
    public bool SupportsBasis => Kind != null && ReportService.SupportsPeriodBasis(Kind.Value);

    public override bool CanReload => true;

    public override void OnActivated()
    {
        Kind ??= Kinds[0];
        var a = Account?.Id; var s = Supplier?.Id;
        Fill(Accounts, master.GetAccounts());
        Fill(Suppliers, master.GetSuppliers());
        Account = Accounts.FirstOrDefault(x => x.Id == a) ?? Accounts.FirstOrDefault();
        Supplier = Suppliers.FirstOrDefault(x => x.Id == s) ?? Suppliers.FirstOrDefault();
        Run();
    }

    partial void OnKindChanged(Choice<ReportKind>? value)
    {
        OnPropertyChanged(nameof(NeedsAccount));
        OnPropertyChanged(nameof(NeedsSupplier));
        OnPropertyChanged(nameof(SupportsBasis));
        Run();
    }

    [RelayCommand]
    private void Run()
    {
        if (Kind == null) return;
        if (From > To) { Dialogs.Error("'From' date must be on or before 'To' date."); return; }
        if (NeedsSupplier && Supplier == null) { Table = null; Status = "Add a supplier first."; return; }
        Status = null;
        Try(() => Table = reports.Run(new ReportRequest
        {
            Kind = Kind.Value, From = D(From), To = D(To), AccountId = Account?.Id, SupplierId = Supplier?.Id, ByAccountingPeriod = ByPeriod
        }));
    }

    [RelayCommand] private void ThisMonth() { var t = DT(clock.Today); From = new DateTime(t.Year, t.Month, 1); To = t; Run(); }
    [RelayCommand] private void TodayOnly() { From = To = DT(clock.Today); Run(); }

    [RelayCommand]
    private void ExportCsv()
    {
        if (Table == null) return;
        var name = $"{Table.Title.Replace('/', '-').Replace(' ', '_')}_{D(From):yyyyMMdd}-{D(To):yyyyMMdd}.csv";
        var file = Dialogs.SaveFile("Export report", "CSV (opens in Excel)|*.csv", name);
        if (file == null) return;
        if (Try(() => File.WriteAllText(file, Table.ToCsv(), new UTF8Encoding(true)))) Notify("Exported to " + file);
    }

    [RelayCommand]
    private void Print()
    {
        if (Table != null) Try(() => ReportPrinter.Print(Table));
    }
}
