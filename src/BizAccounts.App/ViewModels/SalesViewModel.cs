using System.Collections.ObjectModel;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

public partial class SaleItemVM : ObservableObject
{
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial string? Quantity { get; set; } = "1";
    [ObservableProperty] public partial string? Rate { get; set; }
    [ObservableProperty] public partial string? Discount { get; set; }
    [ObservableProperty] public partial string LineTotalText { get; set; } = "";

    public event Action? Changed;
    partial void OnQuantityChanged(string? value) => Recalc();
    partial void OnRateChanged(string? value) => Recalc();
    partial void OnDiscountChanged(string? value) => Recalc();

    public SaleItemDraft? ToDraft()
    {
        if (string.IsNullOrWhiteSpace(Description) && string.IsNullOrWhiteSpace(Rate)) return null;
        if (!decimal.TryParse(Quantity, out var q) || q <= 0) throw new BusinessRuleException($"Invalid quantity for '{Description}'.");
        if (!Money.TryParse(Rate, out var r)) throw new BusinessRuleException($"Invalid rate for '{Description}'.");
        long disc = 0;
        if (!string.IsNullOrWhiteSpace(Discount) && !Money.TryParse(Discount, out disc)) throw new BusinessRuleException("Invalid discount.");
        return new SaleItemDraft
        {
            Description = Description ?? "", QuantityMilli = (long)decimal.Round(q * 1000m), Rate = r, Discount = disc
        };
    }

    private void Recalc()
    {
        try { LineTotalText = ToDraft() is { } d ? Money.Format(d.LineTotal) : ""; }
        catch { LineTotalText = "?"; }
        Changed?.Invoke();
    }
}

/// <summary>New sale (FR-010..FR-013).</summary>
public partial class SaleFormVM : EntryFormBase
{
    public PaymentEditorVM Payment { get; } = new();
    public ObservableCollection<SaleItemVM> Items { get; } = new();
    public ObservableCollection<string> Customers { get; } = new();

    [ObservableProperty] public partial string? Customer { get; set; }
    [ObservableProperty] public partial bool UseItems { get; set; }
    [ObservableProperty] public partial string ItemsTotalText { get; set; } = "";

    public SaleFormVM(PostingService p, IClock c) : base(p, c) { }

    partial void OnUseItemsChanged(bool value)
    {
        if (value && Items.Count == 0) AddItem();
    }

    [RelayCommand]
    private void AddItem()
    {
        var i = new SaleItemVM();
        i.Changed += RecalcItems;
        Items.Add(i);
    }

    [RelayCommand] private void RemoveItem(SaleItemVM i) { Items.Remove(i); RecalcItems(); }

    private void RecalcItems()
    {
        try
        {
            var total = Items.Select(i => i.ToDraft()).Where(d => d != null).Sum(d => d!.LineTotal);
            ItemsTotalText = Money.Format(total);
            AmountText = Money.Format(total, false);
        }
        catch { ItemsTotalText = "?"; }
    }

    protected override TxnDraft BuildDraft()
    {
        var items = UseItems ? Items.Select(i => i.ToDraft()).Where(d => d != null).Select(d => d!).ToList() : [];
        var amount = items.Count > 0 ? items.Sum(i => i.LineTotal) : ParseAmount(AmountText);
        return new TxnDraft
        {
            Type = TxnType.Sale, Amount = amount, Party = Customer, Items = items, Payments = Payment.Build(amount)
        };
    }

    protected override void LoadForEdit(TxnDetail detail)
    {
        var t = detail.Txn;
        Customer = t.Party;
        if (t.Items.Count > 0)
        {
            foreach (var i in t.Items)
            {
                var vm = new SaleItemVM
                {
                    Description = i.Description, Quantity = (i.QuantityMilli / 1000m).ToString("0.###"),
                    Rate = Money.Format(i.Rate, false), Discount = i.Discount == 0 ? null : Money.Format(i.Discount, false)
                };
                vm.Changed += RecalcItems;
                Items.Add(vm);
            }
            UseItems = true;
            RecalcItems();
        }
        Payment.LoadFrom(t);
    }

    protected override void ResetFields(bool keepContext)
    {
        base.ResetFields(keepContext);
        Customer = null;
        Items.Clear();
        UseItems = false;
        ItemsTotalText = "";
        Payment.Reset(keepContext);
    }
}

/// <summary>Sales return / credit note (FR-014).</summary>
public partial class SaleReturnFormVM : EntryFormBase
{
    private readonly QueryService _query;
    public PaymentEditorVM Payment { get; } = new();
    [ObservableProperty] public partial string? OriginalNo { get; set; }
    [ObservableProperty] public partial string? OriginalInfo { get; set; }
    [ObservableProperty] public partial string? Customer { get; set; }
    private int? _originalId;

    public SaleReturnFormVM(PostingService p, IClock c, QueryService q) : base(p, c) => _query = q;

    partial void OnOriginalNoChanged(string? value)
    {
        _originalId = null;
        OriginalInfo = null;
        if (string.IsNullOrWhiteSpace(value)) return;
        var hit = _query.Search(new TxnFilter { Types = [TxnType.Sale], Text = value.Trim(), Limit = 2 })
            .FirstOrDefault(r => r.TxnNo.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
        if (hit == null) { OriginalInfo = "No posted sale with that number."; return; }
        _originalId = hit.Id;
        Customer ??= hit.Party;
        OriginalInfo = $"{hit.Date:d} · {hit.AmountText} · {hit.Party ?? "walk-in"}";
    }

    protected override TxnDraft BuildDraft()
    {
        if (!string.IsNullOrWhiteSpace(OriginalNo) && _originalId == null)
            throw new BusinessRuleException("The original sale number was not found.");
        var amount = ParseAmount(AmountText);
        return new TxnDraft
        {
            Type = TxnType.SaleReturn, Amount = amount, OriginalTxnId = _originalId, Party = Customer, Payments = Payment.Build(amount)
        };
    }

    protected override void LoadForEdit(TxnDetail detail)
    {
        OriginalNo = detail.OriginalTxnNo;
        Customer = detail.Txn.Party;
        Payment.LoadFrom(detail.Txn);
    }

    protected override void ResetFields(bool keepContext)
    {
        base.ResetFields(keepContext);
        OriginalNo = null;
        Customer = null;
        Payment.Reset(keepContext);
    }
}

/// <summary>Customer receipt against credit sales (FR-015).</summary>
public partial class CustomerReceiptFormVM : EntryFormBase
{
    public PaymentEditorVM Payment { get; } = new();
    public ObservableCollection<PartyBalance> Balances { get; } = new();
    [ObservableProperty] public partial string? Customer { get; set; }

    public CustomerReceiptFormVM(PostingService p, IClock c) : base(p, c) { }

    protected override TxnDraft BuildDraft()
    {
        var amount = ParseAmount(AmountText);
        return new TxnDraft { Type = TxnType.CustomerReceipt, Amount = amount, Party = Customer, Payments = Payment.Build(amount) };
    }

    protected override void LoadForEdit(TxnDetail detail)
    {
        Customer = detail.Txn.Party;
        Payment.LoadFrom(detail.Txn);
    }

    protected override void ResetFields(bool keepContext)
    {
        base.ResetFields(keepContext);
        Customer = null;
        Payment.Reset(keepContext);
    }
}

public partial class SalesViewModel : ViewModelBase
{
    private readonly MasterDataService _master;
    private readonly QueryService _query;
    private readonly DashboardService _dash;
    private readonly BalanceService _balances;

    public SaleFormVM Sale { get; }
    public SaleReturnFormVM Return { get; }
    public CustomerReceiptFormVM Receipt { get; }
    public ObservableCollection<TxnRow> Recent { get; } = new();

    [ObservableProperty] public partial DateTime ListDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial int Tab { get; set; }
    [ObservableProperty] public partial PeriodTotals? DayTotals { get; set; }

    public SalesViewModel(PostingService posting, IClock clock, MasterDataService master, QueryService query,
        DashboardService dash, BalanceService balances)
    {
        _master = master; _query = query; _dash = dash; _balances = balances;
        Sale = new SaleFormVM(posting, clock);
        Return = new SaleReturnFormVM(posting, clock, query);
        Receipt = new CustomerReceiptFormVM(posting, clock);
        Sale.Posted += t => { ListDate = DT(t.Date); Refresh(); };
        Return.Posted += _ => Refresh();
        Receipt.Posted += _ => Refresh();
    }

    public override void OnActivated()
    {
        var methods = _master.GetPaymentMethods();
        Sale.Payment.Load(methods, allowCredit: true);
        Return.Payment.Load(methods, allowCredit: true);
        Receipt.Payment.Load(methods, allowCredit: false);
        Fill(Sale.Customers, _master.GetPartyNames());
        Refresh();
    }

    partial void OnListDateChanged(DateTime value) => Refresh();

    [RelayCommand]
    private void Refresh()
    {
        var d = D(ListDate);
        Fill(Recent, _query.Search(new TxnFilter
        {
            From = d, To = d, Types = [TxnType.Sale, TxnType.SaleReturn, TxnType.CustomerReceipt], IncludeVoided = true
        }));
        DayTotals = _dash.GetTotals(d, d);   // FR-013 daily totals: cash / bank / credit
        Fill(Receipt.Balances, _balances.GetCustomerBalances());
    }
}
