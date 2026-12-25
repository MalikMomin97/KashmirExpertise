using System.Collections.ObjectModel;
using BizAccounts.App.Infrastructure;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

public enum CreditorTxnKind { CreditPurchase, Payment, CreditNote }

/// <summary>Supplier master, credit purchases, payments, credit notes and statements (FR-040..FR-045, SRS 9.3).</summary>
public partial class CreditorsViewModel : EntryFormBase
{
    private readonly MasterDataService _master;
    private readonly BalanceService _balances;
    private readonly ReportService _reports;

    public ObservableCollection<SupplierBalance> Suppliers { get; } = new();
    public ObservableCollection<Category> Categories { get; } = new();
    public PaymentEditorVM Payment { get; } = new();
    public CreditorTxnKind[] Kinds { get; } = Enum.GetValues<CreditorTxnKind>();

    [ObservableProperty] public partial SupplierBalance? Selected { get; set; }
    [ObservableProperty] public partial CreditorTxnKind Kind { get; set; } = CreditorTxnKind.CreditPurchase;
    [ObservableProperty] public partial Category? Category { get; set; }
    [ObservableProperty] public partial string? InvoiceNo { get; set; }
    [ObservableProperty] public partial DateTime? DueDate { get; set; }
    [ObservableProperty] public partial ReportTable? Statement { get; set; }
    [ObservableProperty] public partial DateTime StatementFrom { get; set; } = DateTime.Today.AddMonths(-3);
    [ObservableProperty] public partial DateTime StatementTo { get; set; } = DateTime.Today;
    [ObservableProperty] public partial bool ShowInactive { get; set; }

    // Supplier editor
    [ObservableProperty] public partial bool Editing { get; set; }
    [ObservableProperty] public partial int EditId { get; set; }
    [ObservableProperty] public partial string? EditName { get; set; }
    [ObservableProperty] public partial string? EditContact { get; set; }
    [ObservableProperty] public partial string? EditPhone { get; set; }
    [ObservableProperty] public partial string? EditAddress { get; set; }
    [ObservableProperty] public partial string? EditNotes { get; set; }
    [ObservableProperty] public partial string? EditOpening { get; set; }
    [ObservableProperty] public partial DateTime EditOpeningDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial bool EditActive { get; set; } = true;

    public bool IsPayment => Kind == CreditorTxnKind.Payment;
    public bool IsPurchase => Kind == CreditorTxnKind.CreditPurchase;
    public long TotalOutstanding => Suppliers.Sum(s => s.Outstanding);

    public CreditorsViewModel(PostingService p, IClock c, MasterDataService master, BalanceService balances, ReportService reports)
        : base(p, c)
    {
        _master = master;
        _balances = balances;
        _reports = reports;
        Posted += _ => RefreshSuppliers();
    }

    public override void OnActivated()
    {
        Payment.Load(_master.GetPaymentMethods(), allowCredit: false);
        Fill(Categories, _master.GetCategories(true, CategoryKind.Expense, CategoryKind.Expenditure));
        RefreshSuppliers();
    }

    partial void OnKindChanged(CreditorTxnKind value)
    {
        OnPropertyChanged(nameof(IsPayment));
        OnPropertyChanged(nameof(IsPurchase));
    }

    partial void OnSelectedChanged(SupplierBalance? value) => LoadStatement();
    partial void OnStatementFromChanged(DateTime value) => LoadStatement();
    partial void OnStatementToChanged(DateTime value) => LoadStatement();
    partial void OnShowInactiveChanged(bool value) => RefreshSuppliers();

    private void RefreshSuppliers()
    {
        var keep = Selected?.SupplierId;
        Fill(Suppliers, _balances.GetSupplierBalances(includeInactive: ShowInactive));
        Selected = Suppliers.FirstOrDefault(s => s.SupplierId == keep) ?? Suppliers.FirstOrDefault();
        OnPropertyChanged(nameof(TotalOutstanding));
        LoadStatement();
    }

    private void LoadStatement()
    {
        if (Selected == null) { Statement = null; return; }
        Try(() => Statement = _reports.Run(new ReportRequest
        {
            Kind = ReportKind.SupplierStatement, SupplierId = Selected.SupplierId, From = D(StatementFrom), To = D(StatementTo)
        }));
    }

    protected override TxnDraft BuildDraft()
    {
        if (Selected == null) throw new BusinessRuleException("Select a supplier first.");
        var amount = ParseAmount(AmountText);
        return Kind switch
        {
            CreditorTxnKind.CreditPurchase => new TxnDraft
            {
                Type = TxnType.CreditPurchase, SupplierId = Selected.SupplierId, Amount = amount, CategoryId = Category?.Id,
                InvoiceNo = InvoiceNo, Reference = InvoiceNo, DueDate = DueDate == null ? null : D(DueDate.Value)
            },
            CreditorTxnKind.Payment => new TxnDraft
            {
                Type = TxnType.CreditorPayment, SupplierId = Selected.SupplierId, Amount = amount, Payments = Payment.Build(amount)
            },
            _ => new TxnDraft { Type = TxnType.SupplierCreditNote, SupplierId = Selected.SupplierId, Amount = amount, InvoiceNo = InvoiceNo }
        };
    }

    protected override void LoadForEdit(TxnDetail detail)
    {
        var t = detail.Txn;
        if (Suppliers.All(s => s.SupplierId != t.SupplierId) && !ShowInactive) ShowInactive = true;
        Selected = Suppliers.FirstOrDefault(s => s.SupplierId == t.SupplierId) ?? Selected;
        Kind = t.Type switch
        {
            TxnType.CreditorPayment => CreditorTxnKind.Payment,
            TxnType.SupplierCreditNote => CreditorTxnKind.CreditNote,
            _ => CreditorTxnKind.CreditPurchase
        };
        Category = Categories.FirstOrDefault(c => c.Id == t.CategoryId);
        InvoiceNo = t.InvoiceNo;
        DueDate = t.DueDate is DateOnly due ? DT(due) : null;
        Payment.LoadFrom(t);
    }

    protected override void ResetFields(bool keepContext)
    {
        base.ResetFields(keepContext);
        InvoiceNo = null;
        DueDate = null;
        Payment.Reset(keepContext);
    }

    // ---- Supplier editor --------------------------------------------------

    [RelayCommand]
    private void NewSupplier()
    {
        EditId = 0; EditName = EditContact = EditPhone = EditAddress = EditNotes = null;
        EditOpening = null; EditOpeningDate = DateTime.Today; EditActive = true;
        Editing = true;
    }

    [RelayCommand]
    private void EditSupplier()
    {
        if (Selected == null) return;
        var s = _master.GetSuppliers().First(x => x.Id == Selected.SupplierId);
        EditId = s.Id; EditName = s.Name; EditContact = s.ContactPerson; EditPhone = s.Phone; EditAddress = s.Address;
        EditNotes = s.Notes; EditOpening = Money.Format(s.OpeningBalance, false); EditOpeningDate = DT(s.OpeningDate);
        EditActive = s.IsActive;
        Editing = true;
    }

    [RelayCommand]
    private void SaveSupplier()
    {
        Supplier? saved = null;
        if (!Try(() => saved = _master.SaveSupplier(new Supplier
            {
                Id = EditId, Name = EditName ?? "", ContactPerson = EditContact, Phone = EditPhone, Address = EditAddress,
                Notes = EditNotes, OpeningBalance = ParseAmount(EditOpening, "Opening balance", allowZero: true),
                OpeningDate = D(EditOpeningDate), IsActive = EditActive
            }))) return;
        Editing = false;
        RefreshSuppliers();
        Selected = Suppliers.FirstOrDefault(s => s.SupplierId == saved!.Id) ?? Selected;
        Notify($"Supplier '{saved!.Name}' saved.");
    }

    [RelayCommand] private void CancelEdit() => Editing = false;

    [RelayCommand]
    private void PrintStatement()
    {
        if (Statement != null) Try(() => ReportPrinter.Print(Statement));
    }
}
