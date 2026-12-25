using System.ComponentModel;
using System.Windows.Data;
using BizAccounts.App.Infrastructure;
using BizAccounts.App.Views;
using BizAccounts.Data;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;

namespace BizAccounts.App.ViewModels;

/// <summary>A page in the sidebar. A group starting with a space is shown as a separator line without a heading.</summary>
public record NavItem(string Title, string Key, string Icon, string Group, string Subtitle, string Shortcut, ViewModelBase Page)
{
    public string Tip => $"{Title}  ({Shortcut})";
}

/// <summary>A shortcut to a common entry form, offered by the New menu and by search.</summary>
public record QuickAction(string Title, string Icon, string Shortcut, Action Run);

public record SearchHit(string Title, string Detail, string Icon, string Right, Action Run);

public partial class MainViewModel : ObservableObject
{
    private readonly MasterDataService _master;
    private readonly SettingsService _settings;
    private readonly ClosingService _closing;
    private readonly QueryService _query;
    private readonly PostingService _posting;
    private readonly IClock _clock;

    public List<NavItem> Nav { get; }
    public ICollectionView NavView { get; }
    public List<QuickAction> QuickActions { get; }
    public string DbPath { get; }

    [ObservableProperty] public partial NavItem? Current { get; set; }
    [ObservableProperty] public partial string BusinessName { get; set; } = "";
    [ObservableProperty] public partial bool DayClosed { get; set; }
    [ObservableProperty] public partial string DayStatus { get; set; } = "";

    public bool SidebarCollapsed
    {
        get => _settings.Get("UiSidebarCollapsed") == "true";
        set => _settings.Set("UiSidebarCollapsed", value ? "true" : "false");
    }

    /// <summary>Drives the "new version ready" banner.</summary>
    public AppUpdater Updater { get; }

    [RelayCommand] private void RestartToUpdate() => Updater.RestartToUpdate();
    [RelayCommand] private void UpdateLater() => Updater.BannerDismissed = true;

    public MainViewModel(IServiceProvider sp, MasterDataService master, SettingsService settings, ClosingService closing,
        QueryService query, PostingService posting, IClock clock, Db db)
    {
        _master = master; _settings = settings; _closing = closing; _query = query; _posting = posting; _clock = clock;
        DbPath = db.DbPath;
        Updater = sp.GetRequiredService<AppUpdater>();
        var sales = sp.GetRequiredService<SalesViewModel>();
        var moneyOut = sp.GetRequiredService<MoneyOutViewModel>();
        var creditors = sp.GetRequiredService<CreditorsViewModel>();
        var cashBank = sp.GetRequiredService<CashBankViewModel>();
        var dayEnd = sp.GetRequiredService<ClosingViewModel>();
        var special = sp.GetRequiredService<SpecialRegisterViewModel>();

        // SRS 6.1 main navigation (+ Special Register and Transactions from v2.0 / FR-080).
        const string record = "RECORD", review = "REVIEW";
        Nav =
        [
            new("Dashboard", "D", "", " home", "Your business at a glance", "Ctrl+1", sp.GetRequiredService<DashboardViewModel>()),
            new("Sales", "S", "", record, "Sales, returns and customer receipts", "Ctrl+2", sales),
            new("Expenses & Drawings", "E", "", record, "Expenses, expenditure, drawings and savings", "Ctrl+3", moneyOut),
            new("Creditors", "C", "", record, "Suppliers, credit purchases and payments", "Ctrl+4", creditors),
            new("Cash & Bank", "B", "", record, "Transfers, other receipts and payments, account books", "Ctrl+5", cashBank),
            new("Special Register", "R", "", record, "Items, notes, loans and advances", "Ctrl+6", special),
            new("Daily Closing", "L", "", review, "Count the cash and lock the day", "Ctrl+7", dayEnd),
            new("Transactions", "T", "", review, "Find, open, correct or void any entry", "Ctrl+8", sp.GetRequiredService<TransactionsViewModel>()),
            new("Reports", "P", "", review, "View, print and export", "Ctrl+9", sp.GetRequiredService<ReportsViewModel>()),
            new("Settings", "G", "", " system", "Business, accounts, backup and about", "Ctrl+0", sp.GetRequiredService<SettingsViewModel>()),
        ];
        NavView = new ListCollectionView(Nav);
        NavView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(NavItem.Group)));

        QuickActions =
        [
            new("New sale", "", "Ctrl+N", () => { sales.Tab = 0; Go("S"); }),
            new("New expense", "", "Ctrl+E", () => { moneyOut.Kind = MoneyOutKind.Expense; Go("E"); }),
            new("Customer receipt", "", "", () => { sales.Tab = 2; Go("S"); }),
            new("Credit purchase", "", "", () => { creditors.Kind = CreditorTxnKind.CreditPurchase; Go("C"); }),
            new("Pay a supplier", "", "", () => { creditors.Kind = CreditorTxnKind.Payment; Go("C"); }),
            new("Transfer between accounts", "", "", () => { cashBank.Tab = 0; Go("B"); }),
        ];

        // After Restore or Delete all data: drop half-finished edits that point at old entries, refresh everything.
        SettingsViewModel.DataReplaced += () =>
        {
            foreach (var f in new EntryFormBase[] { sales.Sale, sales.Return, sales.Receipt, moneyOut, creditors, cashBank.Entry, cashBank.Contra, special })
                if (f.IsEditing) f.CancelEntryEditCommand.Execute(null);
            BusinessName = _master.GetProfile().BusinessName;
            RefreshDay();
        };

        // Edit opens the entry in the same form it was entered with (Transactions, details window, lists).
        TxnActions.EditHandler = id =>
        {
            var detail = _query.GetDetail(id);
            if (detail == null) { Dialogs.Error("Transaction not found. It may have been deleted."); return; }
            var t = detail.Txn;
            if (t.Status != TxnStatus.Posted) { Dialogs.Info("A voided entry cannot be edited. Delete it, or enter it again."); return; }
            if (_closing.GetClosings(t.Date, t.Date).Any(c => c.IsClosed))
            {
                Dialogs.Error($"{t.Date:d} is closed. Reopen the day in Daily Closing before editing its transactions.");
                return;
            }
            (string page, EntryFormBase? form, Action? tab) = t.Type switch
            {
                TxnType.Sale => ("S", sales.Sale, () => sales.Tab = 0),
                TxnType.SaleReturn => ("S", sales.Return, () => sales.Tab = 1),
                TxnType.CustomerReceipt => ("S", sales.Receipt, () => sales.Tab = 2),
                TxnType.Expense or TxnType.Expenditure or TxnType.Drawing or TxnType.Saving => ("E", moneyOut, null),
                TxnType.CreditPurchase or TxnType.CreditorPayment or TxnType.SupplierCreditNote => ("C", creditors, null),
                TxnType.Contra => ("B", cashBank.Contra, () => cashBank.Tab = 0),
                TxnType.Receipt or TxnType.Payment => ("B", cashBank.Entry, () => cashBank.Tab = 1),
                TxnType.SpecialEntry => ("R", special, null),
                _ => ("", (EntryFormBase?)null, (Action?)null)
            };
            if (form == null)
            {
                Dialogs.Info($"{TxnTypeInfo.Label(t.Type)} entries cannot be edited in a form. Delete it and enter it again.");
                return;
            }
            Go(page);   // loads the page's lists first, so the form can select the entry's accounts and categories
            tab?.Invoke();
            form.BeginEdit(detail);
        };

        dayEnd.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ClosingViewModel.Summary)) RefreshDay(); };
        Current = Nav[0];
    }

    partial void OnCurrentChanged(NavItem? value)
    {
        BusinessName = _master.GetProfile().BusinessName;
        RefreshDay();
        value?.Page.OnActivated();
    }

    private void RefreshDay()
    {
        DayClosed = _closing.GetClosings(_clock.Today, _clock.Today).Any(c => c.IsClosed);
        DayStatus = $"{_clock.Today:ddd d MMM} · {(DayClosed ? "closed" : "open")}";
    }

    [RelayCommand] private void Go(string key) => Current = Nav.First(n => n.Key == key);
    [RelayCommand] private void NewSale() => QuickActions[0].Run();
    [RelayCommand] private void NewExpense() => QuickActions[1].Run();

    /// <summary>The books changed outside this window (e.g. an AI agent added an entry). Refreshes what can be
    /// refreshed safely: the open page if it has no typed input, the day status and the business name.</summary>
    public void OnBooksChangedElsewhere()
    {
        var profile = _master.GetProfile();
        Money.Symbol = profile.CurrencySymbol;
        BusinessName = profile.BusinessName;
        RefreshDay();
        Reload();
    }

    /// <summary>F5. Pages with entry forms opt out, so nothing half-typed is lost.</summary>
    [RelayCommand] private void Reload() { if (Current?.Page.CanReload == true) Current.Page.OnActivated(); }

    /// <summary>Finds pages, quick actions and transactions (by number, party, reference, note or exact amount).</summary>
    public List<SearchHit> Search(string? text)
    {
        var s = text?.Trim() ?? "";
        bool Match(string title) => s.Length == 0 || title.Contains(s, StringComparison.CurrentCultureIgnoreCase);
        var hits = QuickActions.Where(a => Match(a.Title)).Select(a => new SearchHit(a.Title, "Action", a.Icon, a.Shortcut, a.Run))
            .Concat(Nav.Where(n => Match(n.Title)).Select(n => new SearchHit(n.Title, n.Subtitle, n.Icon, n.Shortcut, () => Current = n))).ToList();
        if (s.Length < 2) return hits;

        var found = _query.Search(new TxnFilter { Text = s, IncludeVoided = true, Limit = 12 });
        if (Money.TryParse(s, out var amount) && amount > 0)
            found = found.Concat(_query.Search(new TxnFilter { MinAmount = amount, MaxAmount = amount, IncludeVoided = true, Limit = 12 }))
                .DistinctBy(t => t.Id).ToList();
        hits.AddRange(found.Select(t => new SearchHit(
            $"{t.TxnNo} · {t.TypeLabel}{(t.IsVoided ? " (voided)" : "")}",
            string.Join(" · ", new[] { t.Date.ToString("d"), t.Party ?? t.Supplier, t.Category, t.Description }.Where(x => !string.IsNullOrWhiteSpace(x))),
            "", t.AmountText,
            () => { if (TxnDetailWindow.ShowFor(t.Id, _query, _posting)) Current?.Page.OnActivated(); })));
        return hits;
    }
}
