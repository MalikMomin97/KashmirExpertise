using BizAccounts.Domain;
using BizAccounts.Services;

namespace BizAccounts.App.Infrastructure;

/// <summary>Edit and delete, shared by the details window and the right-click menu of transaction lists.</summary>
public static class TxnActions
{
    /// <summary>Opens a transaction in its entry form. Set by <c>MainViewModel</c>, which owns the pages.</summary>
    public static Action<int>? EditHandler { get; set; }

    public static void Edit(int id) => EditHandler?.Invoke(id);

    /// <summary>Asks, then erases the transaction permanently. Returns true when it was deleted.</summary>
    public static bool ConfirmAndDelete(PostingService posting, int id, string txnNo, long amount)
    {
        if (!Dialogs.ConfirmDanger(
                $"Delete {txnNo} for {Money.Format(amount)} permanently?\n\n" +
                "It is removed from all lists, balances and reports, together with its history. This cannot be undone " +
                "(only by restoring a backup made before now).",
                "Delete transaction", "Delete")) return false;
        OpResult? r = null;
        try { r = posting.Delete(id); }
        catch (Exception ex)
        {
            Log.Error(ex);
            Dialogs.Error("Something went wrong and nothing was deleted.\n\n" + ex.Message, "Error");
            return false;
        }
        if (r.HasErrors) { Dialogs.Error(string.Join("\n", r.Errors)); return false; }
        Toasts.Show($"Deleted {txnNo}");
        return true;
    }
}
