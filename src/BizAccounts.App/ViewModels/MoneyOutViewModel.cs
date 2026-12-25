using System.Collections.ObjectModel;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

public enum MoneyOutKind { Expense, Expenditure, Drawing, Saving }

/// <summary>Daily money out — the workbook's Expense sheet: Expense, Expenditure, Drawing, Saving
/// (FR-020..FR-032, FR-100, FR-120).</summary>
public partial class MoneyOutViewModel : EntryFormBase
{
    private readonly MasterDataService _master;
    private readonly QueryService _query;
    private List<Category> _allCategories = new();

    public PaymentEditorVM Payment { get; } = new();
    public ObservableCollection<Category> Categories { get; } = new();
    public ObservableCollection<MoneyAccount> FromAccounts { get; } = new();
    public ObservableCollection<MoneyAccount> SavingsAccounts { get; } = new();
    public ObservableCollection<TxnRow> Recent { get; } = new();
    public MoneyOutKind[] Kinds { get; } = Enum.GetValues<MoneyOutKind>();
    public DrawingType[] DrawingTypes { get; } = Enum.GetValues<DrawingType>();

    [ObservableProperty] public partial MoneyOutKind Kind { get; set; } = MoneyOutKind.Expense;
    [ObservableProperty] public partial Category? Category { get; set; }
    [ObservableProperty] public partial string? Payee { get; set; }
    [ObservableProperty] public partial DrawingType DrawingType { get; set; } = DrawingType.Cash;
    [ObservableProperty] public partial MoneyAccount? FromAccount { get; set; }
    [ObservableProperty] public partial MoneyAccount? SavingsAccount { get; set; }
    [ObservableProperty] public partial string? KindHint { get; set; }
    [ObservableProperty] public partial DateTime ListDate { get; set; } = DateTime.Today;

    public bool IsSaving => Kind == MoneyOutKind.Saving;
    public bool UsesPayment => Kind != MoneyOutKind.Saving && !(Kind == MoneyOutKind.Drawing && DrawingType == DrawingType.Goods);
    public bool IsDrawing => Kind == MoneyOutKind.Drawing;

    public MoneyOutViewModel(PostingService p, IClock c, MasterDataService master, QueryService query) : base(p, c)
    {
        _master = master;
        _query = query;
        Posted += _ => Refresh();
        UpdateKind();
    }

    public override void OnActivated()
    {
        Payment.Load(_master.GetPaymentMethods(), allowCredit: false);
        _allCategories = _master.GetCategories(activeOnly: true);
        var accounts = _master.GetAccounts(activeOnly: true);
        Fill(FromAccounts, accounts.Where(a => a.AccountType != AccountType.Savings));
        Fill(SavingsAccounts, accounts.Where(a => a.AccountType == AccountType.Savings));
        FromAccount ??= FromAccounts.FirstOrDefault();
        SavingsAccount ??= SavingsAccounts.FirstOrDefault();
        UpdateKind();
        Refresh();
    }

    partial void OnKindChanged(MoneyOutKind value) => UpdateKind();
    partial void OnDrawingTypeChanged(DrawingType value) => OnPropertyChanged(nameof(UsesPayment));
    partial void OnListDateChanged(DateTime value) => Refresh();

    private void UpdateKind()
    {
        var kind = Kind switch
        {
            MoneyOutKind.Expense => CategoryKind.Expense,
            MoneyOutKind.Expenditure => CategoryKind.Expenditure,
            MoneyOutKind.Drawing => CategoryKind.Drawing,
            _ => CategoryKind.Saving
        };
        Fill(Categories, _allCategories.Where(c => c.Kind == kind));
        Category = Categories.FirstOrDefault(c => c.Id == Category?.Id);
        KindHint = Kind switch
        {
            MoneyOutKind.Expense => "Business operating cost (rent, electricity, wages…). Counts in operating expenses.",
            MoneyOutKind.Expenditure => "Other outflow. Its category's treatment (business expense, asset, liability, transfer) decides how it is reported.",
            MoneyOutKind.Drawing => "Owner's personal withdrawal. Reported separately — never a business expense.",
            _ => "Money set aside into the savings pool. Moves money between accounts — not an expense."
        };
        OnPropertyChanged(nameof(IsSaving));
        OnPropertyChanged(nameof(UsesPayment));
        OnPropertyChanged(nameof(IsDrawing));
    }

    protected override TxnDraft BuildDraft()
    {
        var amount = ParseAmount(AmountText);
        var d = new TxnDraft { Amount = amount, CategoryId = Category?.Id, Party = Payee };
        switch (Kind)
        {
            case MoneyOutKind.Expense: d.Type = TxnType.Expense; d.Payments = Payment.Build(amount); break;
            case MoneyOutKind.Expenditure: d.Type = TxnType.Expenditure; d.Payments = Payment.Build(amount); break;
            case MoneyOutKind.Drawing:
                d.Type = TxnType.Drawing;
                d.DrawingType = DrawingType;
                if (DrawingType != DrawingType.Goods) d.Payments = Payment.Build(amount);
                break;
            case MoneyOutKind.Saving:
                d.Type = TxnType.Saving;
                d.FromAccountId = FromAccount?.Id;
                d.ToAccountId = SavingsAccount?.Id;
                break;
        }
        return d;
    }

    protected override void LoadForEdit(TxnDetail detail)
    {
        var t = detail.Txn;
        Kind = t.Type switch
        {
            TxnType.Expenditure => MoneyOutKind.Expenditure,
            TxnType.Drawing => MoneyOutKind.Drawing,
            TxnType.Saving => MoneyOutKind.Saving,
            _ => MoneyOutKind.Expense
        };
        UpdateKind();
        DrawingType = t.DrawingType ?? DrawingType.Cash;
        Category = Categories.FirstOrDefault(c => c.Id == t.CategoryId);
        Payee = t.Party;
        if (t.Type == TxnType.Saving)
        {
            FromAccount = FromAccounts.FirstOrDefault(a => t.Lines.Any(l => l.Amount < 0 && l.MoneyAccountId == a.Id)) ?? FromAccount;
            SavingsAccount = SavingsAccounts.FirstOrDefault(a => t.Lines.Any(l => l.Amount > 0 && l.MoneyAccountId == a.Id)) ?? SavingsAccount;
        }
        else Payment.LoadFrom(t);
    }

    protected override void ResetFields(bool keepContext)
    {
        base.ResetFields(keepContext);
        Payee = null;
        if (!keepContext) Category = null;
        Payment.Reset(keepContext);
    }

    [RelayCommand]
    private void Refresh()
    {
        var d = D(ListDate);
        Fill(Recent, _query.Search(new TxnFilter
        {
            From = d, To = d, IncludeVoided = true,
            Types = [TxnType.Expense, TxnType.Expenditure, TxnType.Drawing, TxnType.Saving]
        }));
    }
}
