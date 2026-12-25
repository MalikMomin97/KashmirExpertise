using System.Collections.ObjectModel;
using BizAccounts.App.Infrastructure;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

/// <summary>Daily cash closing and reconciliation (FR-070..FR-074, SRS 9.5).</summary>
public partial class ClosingViewModel(ClosingService closing, MasterDataService master, IClock clock) : ViewModelBase
{
    public ObservableCollection<MoneyAccount> CashAccounts { get; } = new();
    public ObservableCollection<DailyClosing> History { get; } = new();

    [ObservableProperty] public partial DateTime Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial MoneyAccount? CashAccount { get; set; }
    [ObservableProperty] public partial DaySummary? Summary { get; set; }
    [ObservableProperty] public partial string? PhysicalText { get; set; }
    [ObservableProperty] public partial string? PhysicalError { get; set; }
    [ObservableProperty] public partial string? DifferenceText { get; set; }
    [ObservableProperty] public partial bool DifferenceIsBad { get; set; }
    [ObservableProperty] public partial string? Notes { get; set; }
    [ObservableProperty] public partial bool PostAdjustment { get; set; }

    public override void OnActivated()
    {
        var keep = CashAccount?.Id;
        Fill(CashAccounts, master.GetAccounts(activeOnly: true).Where(a => a.AccountType == AccountType.Cash));
        CashAccount = CashAccounts.FirstOrDefault(a => a.Id == keep) ?? CashAccounts.FirstOrDefault();
        Load();
    }

    partial void OnDateChanged(DateTime value) => Load();
    partial void OnCashAccountChanged(MoneyAccount? value) => Load();
    partial void OnPhysicalTextChanged(string? value)
    {
        PhysicalError = AmountProblem(value);
        Recalc();
    }

    private void Load()
    {
        if (CashAccount == null) { Summary = null; return; }
        Summary = closing.GetSummary(D(Date), CashAccount.Id);
        if (Summary.Closing != null)
        {
            PhysicalText = Summary.Closing.PhysicalCash is long p ? Money.Format(p, false) : null;
            Notes = Summary.Closing.Notes;
        }
        else { PhysicalText = null; Notes = null; }
        Recalc();
        var d = D(Date);
        Fill(History, closing.GetClosings(d.AddDays(-30), d).OrderByDescending(c => c.ClosingDate));
    }

    private void Recalc()
    {
        if (Summary == null || string.IsNullOrWhiteSpace(PhysicalText) || !Money.TryParse(PhysicalText, out var p))
        {
            DifferenceText = null;
            DifferenceIsBad = false;
            return;
        }
        var diff = p - Summary.ExpectedClosingCash; // FR-072: physical − expected
        DifferenceText = diff == 0 ? "No difference — cash matches." :
            diff > 0 ? $"Excess cash: {Money.Format(diff)}" : $"Short by {Money.Format(-diff)}";
        DifferenceIsBad = diff != 0;
    }

    [RelayCommand]
    private void CloseDay()
    {
        if (CashAccount == null) return;
        long? physical = null;
        if (!Try(() => physical = string.IsNullOrWhiteSpace(PhysicalText) ? null : ParseAmount(PhysicalText, "Physical cash", true))) return;
        if (!Dialogs.Confirm($"Close {Date:d}? After closing, entries for this date need the day to be reopened.")) return;
        OpResult? r = null;
        if (!Try(() => r = closing.CloseDay(D(Date), CashAccount.Id, physical, Notes, PostAdjustment))) return;
        if (r!.HasErrors) { Dialogs.Error(string.Join("\n", r.Errors)); return; }
        Notify($"{Date:d} closed.");
        Load();
    }

    [RelayCommand]
    private void Reopen()
    {
        var reason = Dialogs.Prompt($"Why are you reopening {Date:d}? (kept in the audit history)", "Reopen day");
        if (reason == null) return;
        OpResult? r = null;
        if (!Try(() => r = closing.Reopen(D(Date), reason))) return;
        if (r!.HasErrors) { Dialogs.Error(string.Join("\n", r.Errors)); return; }
        Notify($"{Date:d} reopened.");
        Load();
    }

    [RelayCommand] private void Today() => Date = DT(clock.Today);
}
