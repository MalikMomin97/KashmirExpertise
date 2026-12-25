using System.Collections.ObjectModel;
using BizAccounts.App.Infrastructure;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BizAccounts.App.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
{
    [ObservableProperty] public partial string? Status { get; set; }

    /// <summary>Called each time the page is shown, so lookups reflect Settings changes.</summary>
    public virtual void OnActivated() { }

    /// <summary>True when F5 may run <see cref="OnActivated"/> again without losing typed input.</summary>
    public virtual bool CanReload => false;

    /// <summary>Confirms a finished action beside the form and as a toast.</summary>
    protected void Notify(string message)
    {
        Status = message;
        Toasts.Show(message);
    }

    /// <summary>Runs an action, turning failures into friendly messages (NFR-004, SRS 12).</summary>
    protected bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (BusinessRuleException ex)
        {
            Dialogs.Error(ex.Message);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6)
        {
            Dialogs.Error("The database is busy or locked. Please try again in a moment.");
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            Dialogs.Error("Something went wrong and nothing was saved.\n\n" + ex.Message, "Error");
        }
        return false;
    }

    /// <summary>Posts a draft; asks the user to confirm any warnings before saving.</summary>
    protected static Txn? PostWithConfirm(PostingService posting, TxnDraft draft) =>
        SaveWithConfirm(confirm => posting.Post(draft, confirm));

    /// <summary>Runs a save; if it raises warnings, asks the user and runs it again with them confirmed.</summary>
    protected static Txn? SaveWithConfirm(Func<bool, OpResult> save)
    {
        var r = save(false);
        if (r.HasErrors)
        {
            Dialogs.Error(string.Join("\n", r.Errors.Select(e => "• " + e)));
            return null;
        }
        if (r.NeedsConfirmation)
        {
            if (!Dialogs.Confirm("Please check before saving:\n\n" + string.Join("\n", r.Warnings.Select(w => "• " + w)) +
                                 "\n\nSave anyway?")) return null;
            r = save(true);
            if (r.HasErrors)
            {
                Dialogs.Error(string.Join("\n", r.Errors.Select(e => "• " + e)));
                return null;
            }
        }
        return r.Txn;
    }

    protected static long ParseAmount(string? text, string field = "Amount", bool allowZero = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (allowZero) return 0;
            throw new BusinessRuleException($"{field} is required.");
        }
        if (!Money.TryParse(text, out var v)) throw new BusinessRuleException($"{field} is not a valid amount (use up to 2 decimals).");
        if (v < 0) throw new BusinessRuleException($"{field} cannot be negative.");
        return v;
    }

    protected static string? AmountProblem(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null
        : !Money.TryParse(text, out var v) ? "Enter a number with up to 2 decimals, e.g. 1250.50"
        : v < 0 ? "The amount cannot be negative" : null;

    protected static string? PeriodProblem(string? text) =>
        string.IsNullOrWhiteSpace(text) || DateOnly.TryParseExact(text.Trim() + "-01", "yyyy-MM-dd", out _)
            ? null : "Use year-month, e.g. 2026-09";

    protected static DateOnly D(DateTime dt) => DateOnly.FromDateTime(dt);
    protected static DateTime DT(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    protected static void Fill<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var i in items) target.Add(i);
    }
}

/// <summary>One payment portion row in the split-payment editor.</summary>
public partial class PaymentRowVM : ObservableObject
{
    [ObservableProperty] public partial PaymentMethod? Method { get; set; }
    [ObservableProperty] public partial string? AmountText { get; set; }
}

/// <summary>Payment method picker with optional split payments (FR-011, FR-110..FR-113).</summary>
public partial class PaymentEditorVM : ObservableObject
{
    public ObservableCollection<PaymentMethod> Methods { get; } = new();
    public ObservableCollection<PaymentRowVM> Rows { get; } = new();

    [ObservableProperty] public partial PaymentMethod? Method { get; set; }
    [ObservableProperty] public partial bool IsSplit { get; set; }
    [ObservableProperty] public partial string? Hint { get; set; }

    public void Load(IEnumerable<PaymentMethod> methods, bool allowCredit)
    {
        var keep = Method?.Id;
        Methods.Clear();
        foreach (var m in methods.Where(m => m.IsActive && (allowCredit || !m.IsCredit))) Methods.Add(m);
        Method = Methods.FirstOrDefault(m => m.Id == keep) ?? Methods.FirstOrDefault();
        foreach (var r in Rows) r.Method = Methods.FirstOrDefault(m => m.Id == r.Method?.Id);
    }

    partial void OnMethodChanged(PaymentMethod? value) =>
        Hint = value == null ? null : value.IsCredit ? "Unpaid — recorded as credit" : $"Affects: {value.MoneyAccount?.Name}";

    partial void OnIsSplitChanged(bool value)
    {
        if (value && Rows.Count == 0)
        {
            Rows.Add(new PaymentRowVM { Method = Method });
            Rows.Add(new PaymentRowVM { Method = Methods.FirstOrDefault(m => m.Id != Method?.Id) });
        }
    }

    [RelayCommand] private void AddRow() => Rows.Add(new PaymentRowVM { Method = Methods.FirstOrDefault() });
    [RelayCommand] private void RemoveRow(PaymentRowVM row) => Rows.Remove(row);

    public List<PaymentPart> Build(long total)
    {
        if (!IsSplit)
        {
            if (Method == null) throw new BusinessRuleException("Select a payment method.");
            return [new PaymentPart { PaymentMethodId = Method.Id, Amount = total }];
        }
        var parts = new List<PaymentPart>();
        foreach (var r in Rows)
        {
            if (string.IsNullOrWhiteSpace(r.AmountText)) continue;
            if (r.Method == null) throw new BusinessRuleException("Select a method for each split row.");
            if (!Money.TryParse(r.AmountText, out var a) || a <= 0) throw new BusinessRuleException("Split amounts must be valid positive amounts.");
            parts.Add(new PaymentPart { PaymentMethodId = r.Method.Id, Amount = a });
        }
        if (parts.Count == 0) throw new BusinessRuleException("Enter at least one split amount.");
        return parts;
    }

    /// <summary>Shows how an existing transaction was paid; any unpaid remainder goes to the credit method.</summary>
    public void LoadFrom(Txn t)
    {
        var parts = t.Lines.Where(l => l.PaymentMethodId != null)
            .GroupBy(l => l.PaymentMethodId!.Value)
            .Select(g => (Id: g.Key, Amount: Math.Abs(g.Sum(l => l.Amount)))).ToList();
        var unpaid = t.Amount - parts.Sum(p => p.Amount);
        if (unpaid > 0 && Methods.FirstOrDefault(m => m.IsCredit) is { } credit) parts.Add((credit.Id, unpaid));

        Rows.Clear();
        if (parts.Count <= 1)
        {
            IsSplit = false;
            if (parts.Count == 1) Method = Methods.FirstOrDefault(m => m.Id == parts[0].Id) ?? Method;
            return;
        }
        foreach (var p in parts)
            Rows.Add(new PaymentRowVM { Method = Methods.FirstOrDefault(m => m.Id == p.Id), AmountText = Money.Format(p.Amount, false) });
        IsSplit = true;
    }

    public void Reset(bool keepMethod)
    {
        IsSplit = false;
        Rows.Clear();
        if (!keepMethod) Method = Methods.FirstOrDefault();
    }
}

/// <summary>Shared behaviour of transaction entry forms: date, amount, notes, Save / Save &amp; New / Clear.</summary>
public abstract partial class EntryFormBase(PostingService posting, IClock clock) : ViewModelBase
{
    protected PostingService Posting { get; } = posting;
    protected IClock Clock { get; } = clock;

    [ObservableProperty] public partial DateTime Date { get; set; } = DateTime.Today;
    [ObservableProperty] public partial string? AmountText { get; set; }
    [ObservableProperty] public partial string? Description { get; set; }
    [ObservableProperty] public partial string? Reference { get; set; }
    [ObservableProperty] public partial string? Period { get; set; }

    /// <summary>Live hints under the boxes. Saving still validates everything in the services.</summary>
    [ObservableProperty] public partial string? AmountError { get; set; }
    [ObservableProperty] public partial string? PeriodError { get; set; }

    partial void OnAmountTextChanged(string? value) => AmountError = AmountProblem(value);
    partial void OnPeriodChanged(string? value) => PeriodError = PeriodProblem(value);

    /// <summary>Set while an existing transaction is open in this form; Save then updates it instead of adding one.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEditing))] public partial int? EditingId { get; set; }
    [ObservableProperty] public partial string? EditingNo { get; set; }
    public bool IsEditing => EditingId != null;

    public event Action<Txn>? Posted;

    protected abstract TxnDraft BuildDraft();

    /// <summary>Fills the form-specific fields from an existing transaction. Shared fields are already filled.</summary>
    protected abstract void LoadForEdit(TxnDetail detail);

    /// <summary>Opens an existing transaction in this form for editing (lookups must already be loaded).</summary>
    public void BeginEdit(TxnDetail detail)
    {
        var t = detail.Txn;
        EditingId = null;
        ResetFields(false);
        Date = DT(t.Date);
        Period = t.AccountingPeriod;
        Description = t.Description;
        Reference = t.Reference;
        AmountText = Money.Format(t.Amount, false);
        LoadForEdit(detail);
        EditingId = t.Id;
        EditingNo = t.TxnNo;
        Status = null;
    }

    protected virtual void ResetFields(bool keepContext)
    {
        AmountText = null;
        Description = null;
        Reference = null;
        if (!keepContext)
        {
            Date = DT(Clock.Today);
            Period = null;
        }
    }

    [RelayCommand] private void Save() => DoSave(false);
    [RelayCommand] private void SaveNew() => DoSave(true);
    [RelayCommand] private void Clear() { EndEdit(); ResetFields(false); Status = null; }
    [RelayCommand] private void CancelEntryEdit() { EndEdit(); ResetFields(false); Status = "Edit cancelled. Nothing was changed."; }

    private void EndEdit() { EditingId = null; EditingNo = null; }

    private void DoSave(bool keepContext)
    {
        Txn? t = null;
        var editing = EditingId;
        if (!Try(() =>
            {
                var d = BuildDraft();
                d.Date = D(Date);
                d.Description ??= Description;
                d.Reference ??= Reference;
                d.AccountingPeriod ??= Period;
                t = editing is int id
                    ? SaveWithConfirm(confirm => Posting.Update(id, d, confirm))
                    : PostWithConfirm(Posting, d);
            }) || t == null) return;
        if (editing != null)
        {
            EndEdit();
            keepContext = false;
        }
        Notify($"{(editing != null ? "Updated" : "Saved")} {t.TxnNo} — {Money.Format(t.Amount)}");
        ResetFields(keepContext);
        Posted?.Invoke(t);
    }
}
