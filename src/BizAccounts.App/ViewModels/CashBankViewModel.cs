using System.Collections.ObjectModel;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

/// <summary>Other cash/bank receipts and payments (FR-050..FR-052).</summary>
public partial class ReceiptPaymentFormVM : EntryFormBase
{
    public PaymentEditorVM Payment { get; } = new();
    public ObservableCollection<Category> Categories { get; } = new();
    private List<Category> _all = new();

    [ObservableProperty] public partial bool IsReceipt { get; set; } = true;
    [ObservableProperty] public partial Category? Category { get; set; }
    [ObservableProperty] public partial string? Party { get; set; }

    public ReceiptPaymentFormVM(PostingService p, IClock c) : base(p, c) { }

    public void Load(List<PaymentMethod> methods, List<Category> categories)
    {
        Payment.Load(methods, allowCredit: false);
        _all = categories;
        FilterCategories();
    }

    partial void OnIsReceiptChanged(bool value) => FilterCategories();

    private void FilterCategories()
    {
        Fill(Categories, _all.Where(c => IsReceipt
            ? c.Kind is CategoryKind.Receipt or CategoryKind.Income
            : c.Kind is CategoryKind.Payment or CategoryKind.Expenditure));
        Category = Categories.FirstOrDefault(c => c.Id == Category?.Id) ?? Categories.FirstOrDefault();
    }

    protected override TxnDraft BuildDraft()
    {
        var amount = ParseAmount(AmountText);
        return new TxnDraft
        {
            Type = IsReceipt ? TxnType.Receipt : TxnType.Payment, Amount = amount, CategoryId = Category?.Id,
            Party = Party, Payments = Payment.Build(amount)
        };
    }

    protected override void LoadForEdit(TxnDetail detail)
    {
        var t = detail.Txn;
        IsReceipt = t.Type == TxnType.Receipt;
        Category = Categories.FirstOrDefault(c => c.Id == t.CategoryId);
        Party = t.Party;
        Payment.LoadFrom(t);
    }

    protected override void ResetFields(bool keepContext)
    {
        base.ResetFields(keepContext);
        Party = null;
        Payment.Reset(keepContext);
    }
}

/// <summary>Contra: cash ↔ bank or any account-to-account transfer (FR-060..FR-064, SRS 9.4).</summary>
public partial class ContraFormVM : EntryFormBase
{
    public ObservableCollection<MoneyAccount> Accounts { get; } = new();
    [ObservableProperty] public partial MoneyAccount? From { get; set; }
    [ObservableProperty] public partial MoneyAccount? To { get; set; }

    public ContraFormVM(PostingService p, IClock c) : base(p, c) { }

    public void Load(List<MoneyAccount> accounts)
    {
        var f = From?.Id; var t = To?.Id;
        Fill(Accounts, accounts);
        From = Accounts.FirstOrDefault(a => a.Id == f) ?? Accounts.FirstOrDefault(a => a.AccountType == AccountType.Cash);
        To = Accounts.FirstOrDefault(a => a.Id == t) ?? Accounts.FirstOrDefault(a => a.AccountType == AccountType.Bank);
    }

    protected override void LoadForEdit(TxnDetail detail)
    {
        var lines = detail.Txn.Lines;
        From = Accounts.FirstOrDefault(a => lines.Any(l => l.Amount < 0 && l.MoneyAccountId == a.Id)) ?? From;
        To = Accounts.FirstOrDefault(a => lines.Any(l => l.Amount > 0 && l.MoneyAccountId == a.Id)) ?? To;
    }

    [RelayCommand] private void Swap() => (From, To) = (To, From);

    protected override TxnDraft BuildDraft() => new()
    {
        Type = TxnType.Contra, Amount = ParseAmount(AmountText), FromAccountId = From?.Id, ToAccountId = To?.Id
    };
}

public partial class CashBankViewModel : ViewModelBase
{
    private readonly MasterDataService _master;
    private readonly BalanceService _balances;
    private readonly ReportService _reports;

    public ReceiptPaymentFormVM Entry { get; }
    public ContraFormVM Contra { get; }
    public ObservableCollection<AccountBalance> Balances { get; } = new();
    public ObservableCollection<MoneyAccount> Accounts { get; } = new();

    [ObservableProperty] public partial int Tab { get; set; }
    [ObservableProperty] public partial MoneyAccount? LedgerAccount { get; set; }
    [ObservableProperty] public partial DateTime LedgerFrom { get; set; } = DateTime.Today.AddDays(-30);
    [ObservableProperty] public partial DateTime LedgerTo { get; set; } = DateTime.Today;
    [ObservableProperty] public partial ReportTable? Ledger { get; set; }

    public CashBankViewModel(PostingService p, IClock c, MasterDataService master, BalanceService balances, ReportService reports)
    {
        _master = master;
        _balances = balances;
        _reports = reports;
        Entry = new ReceiptPaymentFormVM(p, c);
        Contra = new ContraFormVM(p, c);
        Entry.Posted += _ => Refresh();
        Contra.Posted += _ => Refresh();
    }

    public override void OnActivated()
    {
        var accounts = _master.GetAccounts(activeOnly: true);
        Entry.Load(_master.GetPaymentMethods(), _master.GetCategories(activeOnly: true));
        Contra.Load(accounts);
        var keep = LedgerAccount?.Id;
        Fill(Accounts, accounts);
        LedgerAccount = Accounts.FirstOrDefault(a => a.Id == keep) ?? Accounts.FirstOrDefault();
        Refresh();
    }

    partial void OnLedgerAccountChanged(MoneyAccount? value) => LoadLedger();
    partial void OnLedgerFromChanged(DateTime value) => LoadLedger();
    partial void OnLedgerToChanged(DateTime value) => LoadLedger();

    [RelayCommand]
    private void Refresh()
    {
        Fill(Balances, _balances.GetAccountBalances());
        LoadLedger();
    }

    private void LoadLedger()
    {
        if (LedgerAccount == null) { Ledger = null; return; }
        Try(() => Ledger = _reports.Run(new ReportRequest
        {
            Kind = ReportKind.AccountLedger, AccountId = LedgerAccount.Id, From = D(LedgerFrom), To = D(LedgerTo)
        }));
    }
}
