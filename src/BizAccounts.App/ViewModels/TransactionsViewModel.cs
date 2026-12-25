using System.Collections.ObjectModel;
using BizAccounts.App.Infrastructure;
using BizAccounts.App.Views;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

public record Choice<T>(string Label, T? Value)
{
    public override string ToString() => Label;
}

/// <summary>Search and transaction management (FR-080..FR-084).</summary>
public partial class TransactionsViewModel(QueryService query, MasterDataService master, PostingService posting) : ViewModelBase
{
    public ObservableCollection<TxnRow> Results { get; } = new();
    public ObservableCollection<Choice<TxnType?>> Types { get; } = new();
    public ObservableCollection<Choice<int?>> Categories { get; } = new();
    public ObservableCollection<Choice<int?>> Accounts { get; } = new();
    public ObservableCollection<Choice<int?>> Suppliers { get; } = new();

    [ObservableProperty] public partial DateTime From { get; set; } = DateTime.Today.AddDays(-30);
    [ObservableProperty] public partial DateTime To { get; set; } = DateTime.Today;
    [ObservableProperty] public partial Choice<TxnType?>? Type { get; set; }
    [ObservableProperty] public partial Choice<int?>? Category { get; set; }
    [ObservableProperty] public partial Choice<int?>? Account { get; set; }
    [ObservableProperty] public partial Choice<int?>? Supplier { get; set; }
    [ObservableProperty] public partial string? Text { get; set; }
    [ObservableProperty] public partial string? MinText { get; set; }
    [ObservableProperty] public partial string? MaxText { get; set; }
    [ObservableProperty] public partial bool IncludeVoided { get; set; }
    [ObservableProperty] public partial TxnRow? Selected { get; set; }
    [ObservableProperty] public partial bool MoreFilters { get; set; }
    [ObservableProperty] public partial string? MinError { get; set; }
    [ObservableProperty] public partial string? MaxError { get; set; }
    /// <summary>Counts the extra filters in use, so they are never forgotten while hidden.</summary>
    [ObservableProperty] public partial string MoreFiltersText { get; set; } = "More filters";
    [ObservableProperty] public partial string? Summary { get; set; }

    public override bool CanReload => true;

    partial void OnMinTextChanged(string? value) => MinError = AmountProblem(value);
    partial void OnMaxTextChanged(string? value) => MaxError = AmountProblem(value);

    public override void OnActivated()
    {
        if (Types.Count == 0)
        {
            Types.Add(new("All types", null));
            foreach (var t in Enum.GetValues<TxnType>()) Types.Add(new(TxnTypeInfo.Label(t), t));
            Type = Types[0];
        }
        Reload(Categories, "All categories", master.GetCategories().Select(c => new Choice<int?>($"{c.Name} ({c.Kind})", c.Id)), Category, v => Category = v);
        Reload(Accounts, "All accounts", master.GetAccounts().Select(a => new Choice<int?>(a.Name, a.Id)), Account, v => Account = v);
        Reload(Suppliers, "All suppliers", master.GetSuppliers().Select(s => new Choice<int?>(s.Name, s.Id)), Supplier, v => Supplier = v);
        Search();
    }

    private static void Reload(ObservableCollection<Choice<int?>> target, string all, IEnumerable<Choice<int?>> items,
        Choice<int?>? current, Action<Choice<int?>?> set)
    {
        var keep = current?.Value;
        target.Clear();
        target.Add(new(all, null));
        foreach (var i in items) target.Add(i);
        set(target.FirstOrDefault(x => x.Value == keep) ?? target[0]);
    }

    [RelayCommand]
    private void Search()
    {
        Try(() =>
        {
            long? min = string.IsNullOrWhiteSpace(MinText) ? null : ParseAmount(MinText, "Minimum amount");
            long? max = string.IsNullOrWhiteSpace(MaxText) ? null : ParseAmount(MaxText, "Maximum amount");
            var rows = query.Search(new TxnFilter
            {
                From = D(From), To = D(To), Types = Type?.Value is TxnType t ? [t] : null, CategoryId = Category?.Value,
                AccountId = Account?.Value, SupplierId = Supplier?.Value, Text = Text, MinAmount = min, MaxAmount = max,
                IncludeVoided = IncludeVoided
            });
            Fill(Results, rows);
            var extra = new[] { Category?.Value != null, Account?.Value != null, Supplier?.Value != null, min != null, max != null }.Count(x => x);
            MoreFiltersText = extra == 0 ? "More filters" : $"More filters ({extra} on)";
            var posted = rows.Where(r => !r.IsVoided).ToList();
            Summary = $"{rows.Count} {(rows.Count == 1 ? "transaction" : "transactions")}{(rows.Count >= 2000 ? " (showing first 2000 — narrow the filter)" : "")} · " +
                      $"total of posted: {Money.Format(posted.Sum(r => r.Amount))}";
        });
    }

    [RelayCommand]
    private void ClearFilters()
    {
        Type = Types.FirstOrDefault(); Category = Categories.FirstOrDefault(); Account = Accounts.FirstOrDefault();
        Supplier = Suppliers.FirstOrDefault(); Text = MinText = MaxText = null; IncludeVoided = false;
        Search();
    }

    [RelayCommand]
    private void Open(TxnRow? row)
    {
        row ??= Selected;
        if (row == null) return;
        if (TxnDetailWindow.ShowFor(row.Id, query, posting)) Search();
    }
}
