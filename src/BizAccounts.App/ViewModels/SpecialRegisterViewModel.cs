using System.Collections.ObjectModel;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

/// <summary>Special register like the workbook's "IC Advertisers" sheet: items, carriage, memos, loans/advances (FR-121..FR-123).</summary>
public partial class SpecialRegisterViewModel : EntryFormBase
{
    private readonly MasterDataService _master;
    private readonly QueryService _query;
    private readonly BalanceService _balances;

    public ObservableCollection<Category> Particulars { get; } = new();
    public ObservableCollection<PaymentMethod> Methods { get; } = new();
    public ObservableCollection<TxnRow> Entries { get; } = new();
    public ObservableCollection<PartyBalance> Loans { get; } = new();
    public SpecialKind[] Kinds { get; } = Enum.GetValues<SpecialKind>();

    [ObservableProperty] public partial Category? Particular { get; set; }
    [ObservableProperty] public partial SpecialKind SpecialKind { get; set; } = SpecialKind.Item;
    [ObservableProperty] public partial string? Item { get; set; }
    [ObservableProperty] public partial string? Party { get; set; }
    [ObservableProperty] public partial bool AffectsMoney { get; set; }
    [ObservableProperty] public partial bool MoneyIn { get; set; }
    [ObservableProperty] public partial PaymentMethod? Method { get; set; }
    [ObservableProperty] public partial DateTime ListFrom { get; set; } = DateTime.Today.AddDays(-30);
    [ObservableProperty] public partial DateTime ListTo { get; set; } = DateTime.Today;

    public SpecialRegisterViewModel(PostingService p, IClock c, MasterDataService master, QueryService query, BalanceService balances)
        : base(p, c)
    {
        _master = master;
        _query = query;
        _balances = balances;
        Posted += _ => Refresh();
    }

    public override void OnActivated()
    {
        Fill(Particulars, _master.GetCategories(true, CategoryKind.Special));
        Fill(Methods, _master.GetPaymentMethods(activeOnly: true).Where(m => !m.IsCredit));
        Method ??= Methods.FirstOrDefault();
        Refresh();
    }

    partial void OnSpecialKindChanged(SpecialKind value)
    {
        // Sensible defaults for the money direction of loan movements.
        if (value is SpecialKind.LoanReceived or SpecialKind.RepaymentReceived) { AffectsMoney = true; MoneyIn = true; }
        else if (value is SpecialKind.LoanGiven or SpecialKind.RepaymentMade or SpecialKind.Installment) { AffectsMoney = true; MoneyIn = false; }
    }

    partial void OnListFromChanged(DateTime value) => Refresh();
    partial void OnListToChanged(DateTime value) => Refresh();

    protected override TxnDraft BuildDraft()
    {
        var amount = ParseAmount(AmountText, allowZero: !AffectsMoney);
        var d = new TxnDraft
        {
            Type = TxnType.SpecialEntry, Amount = amount, CategoryId = Particular?.Id, SpecialKind = SpecialKind,
            Item = Item, Party = Party, MoneyIn = MoneyIn
        };
        if (AffectsMoney)
        {
            if (Method == null) throw new BusinessRuleException("Select the account / payment method.");
            d.Payments = [new PaymentPart { PaymentMethodId = Method.Id, Amount = amount }];
        }
        return d;
    }

    protected override void LoadForEdit(TxnDetail detail)
    {
        var t = detail.Txn;
        Particular = Particulars.FirstOrDefault(c => c.Id == t.CategoryId);
        SpecialKind = t.SpecialKind ?? SpecialKind.Memo;
        Item = t.Item;
        Party = t.Party;
        AffectsMoney = t.Lines.Count > 0;
        MoneyIn = t.Lines.Sum(l => l.Amount) > 0;
        if (t.Lines.FirstOrDefault() is { } line) Method = Methods.FirstOrDefault(m => m.Id == line.PaymentMethodId) ?? Method;
    }

    protected override void ResetFields(bool keepContext)
    {
        base.ResetFields(keepContext);
        Item = null;
        if (!keepContext) { Party = null; AffectsMoney = false; }
    }

    [RelayCommand]
    private void Refresh()
    {
        Fill(Entries, _query.Search(new TxnFilter { Types = [TxnType.SpecialEntry], From = D(ListFrom), To = D(ListTo), IncludeVoided = true }));
        Fill(Loans, _balances.GetLoanBalances());
    }
}
