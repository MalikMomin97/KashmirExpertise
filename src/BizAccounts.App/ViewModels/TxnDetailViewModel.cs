using BizAccounts.App.Infrastructure;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

/// <summary>Full transaction details with audit history, controlled edit and void (FR-016, FR-081, FR-084).</summary>
public partial class TxnDetailViewModel : ViewModelBase
{
    private readonly QueryService _query;
    private readonly PostingService _posting;
    private readonly int _id;

    [ObservableProperty] public partial TxnDetail Detail { get; set; } = null!;
    [ObservableProperty] public partial string? EditDescription { get; set; }
    [ObservableProperty] public partial string? EditReference { get; set; }
    [ObservableProperty] public partial string? EditParty { get; set; }
    [ObservableProperty] public partial string? EditPeriod { get; set; }
    [ObservableProperty] public partial string? EditInvoice { get; set; }
    [ObservableProperty] public partial DateTime? EditDueDate { get; set; }

    [ObservableProperty] public partial string? PeriodError { get; set; }
    partial void OnEditPeriodChanged(string? value) => PeriodError = PeriodProblem(value);

    public bool HasItems => Detail.Items.Count > 0;
    public bool HasCredit => Detail.CreditPortion != 0;
    public string TypeLabel => TxnTypeInfo.Label(Detail.Txn.Type);

    public bool Changed { get; private set; }
    /// <summary>The user pressed Edit: the window closes and the entry opens in its own form.</summary>
    public bool EditRequested { get; private set; }
    public event Action? RequestClose;
    public bool CanModify => Detail.Txn.Status == TxnStatus.Posted;
    public bool CanEdit => CanModify && Detail.Txn.Type != TxnType.CashAdjustment;
    public string Title => $"{Detail.Txn.TxnNo} · {TxnTypeInfo.Label(Detail.Txn.Type)}";

    public TxnDetailViewModel(int id, QueryService query, PostingService posting)
    {
        _id = id;
        _query = query;
        _posting = posting;
        Load();
    }

    private void Load()
    {
        Detail = _query.GetDetail(_id) ?? throw new BusinessRuleException("Transaction not found.");
        var t = Detail.Txn;
        EditDescription = t.Description;
        EditReference = t.Reference;
        EditParty = t.Party;
        EditPeriod = t.AccountingPeriod;
        EditInvoice = t.InvoiceNo;
        EditDueDate = t.DueDate is DateOnly d ? DT(d) : null;
        OnPropertyChanged(nameof(CanModify));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(Title));
    }

    [RelayCommand]
    private void SaveDetails()
    {
        OpResult? r = null;
        if (!Try(() => r = _posting.EditDetails(_id, EditDescription, EditReference, EditParty, EditPeriod, EditInvoice,
                EditDueDate is DateTime dt ? D(dt) : null))) return;
        if (r!.HasErrors) { Dialogs.Error(string.Join("\n", r.Errors)); return; }
        Changed = true;
        Status = "Details saved (change recorded in history).";
        Load();
    }

    [RelayCommand]
    private void Edit()
    {
        EditRequested = true;
        RequestClose?.Invoke();
    }

    [RelayCommand]
    private void Delete()
    {
        if (!TxnActions.ConfirmAndDelete(_posting, _id, Detail.Txn.TxnNo, Detail.Txn.Amount)) return;
        Changed = true;
        RequestClose?.Invoke();
    }

    [RelayCommand]
    private void Void()
    {
        var reason = Dialogs.Prompt(
            $"Void {Detail.Txn.TxnNo} for {Money.Format(Detail.Txn.Amount)}?\n\nIt stays on the list marked Voided but no longer affects balances. " +
            "To correct it, use Edit instead; to remove it completely, use Delete.\n\nReason:", "Void transaction", danger: "Void");
        if (reason == null) return;
        OpResult? r = null;
        if (!Try(() => r = _posting.Void(_id, reason))) return;
        if (r!.HasErrors) { Dialogs.Error(string.Join("\n", r.Errors)); return; }
        Changed = true;
        Status = "Transaction voided.";
        Load();
    }
}
