using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using BizAccounts.App.Infrastructure;
using BizAccounts.Data;
using BizAccounts.Domain;
using BizAccounts.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BizAccounts.App.ViewModels;

/// <summary>Business profile, accounts, payment methods, categories, policies, backup &amp; restore.</summary>
public partial class SettingsViewModel(MasterDataService master, SettingsService settings, BackupService backup,
    BalanceService balances, QueryService query, Db db, IClock clock, AppUpdater updater) : ViewModelBase
{
    public AppUpdater Updater => updater;
    [ObservableProperty] public partial bool AutoUpdate { get; set; }
    private bool _loadingAutoUpdate;

    partial void OnAutoUpdateChanged(bool value)
    {
        if (_loadingAutoUpdate) return;
        Try(() => settings.AutoUpdateCheck = value);
        Notify(value ? "The app will check for updates when it opens." : "Automatic update checks are off.");
    }

    [RelayCommand]
    private Task CheckUpdates() => updater.CheckAsync(quiet: false);

    [RelayCommand]
    private void OpenReleases() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppUpdater.ReleasesUrl) { UseShellExecute = true });

    /// <summary>Runs Connect-OpenCode.cmd, which ships next to the exe, in its own window.</summary>
    [RelayCommand]
    private void ConnectOpenCode()
    {
        var script = System.IO.Path.Combine(AppContext.BaseDirectory, "Connect-OpenCode.cmd");
        if (!System.IO.File.Exists(script))
        {
            Dialogs.Info("Connect-OpenCode.cmd was not found next to the app. It comes with the installed app and in the zip on the releases page.");
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(script)
            { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory });
    }

    public AccountType[] AccountTypes { get; } = Enum.GetValues<AccountType>();
    public CategoryKind[] CategoryKinds { get; } = Enum.GetValues<CategoryKind>();
    public Treatment[] Treatments { get; } = Enum.GetValues<Treatment>();
    public NegativeBalancePolicy[] NegativePolicies { get; } = Enum.GetValues<NegativeBalancePolicy>();
    public OverpaymentPolicy[] OverpaymentPolicies { get; } = Enum.GetValues<OverpaymentPolicy>();

    public ObservableCollection<AccountBalance> Accounts { get; } = new();
    public ObservableCollection<MoneyAccount> ActiveAccounts { get; } = new();
    public ObservableCollection<PaymentMethod> Methods { get; } = new();
    public ObservableCollection<Category> Categories { get; } = new();
    public ObservableCollection<BackupInfo> Backups { get; } = new();
    public ObservableCollection<AuditView> AuditLog { get; } = new();
    public string DbPath => db.DbPath;
    public string BackupFolder => backup.BackupFolder;

    // Profile
    [ObservableProperty] public partial string? BusinessName { get; set; }
    [ObservableProperty] public partial string? Address { get; set; }
    [ObservableProperty] public partial string? Phone { get; set; }
    [ObservableProperty] public partial string? Email { get; set; }
    [ObservableProperty] public partial string? CurrencyCode { get; set; }
    [ObservableProperty] public partial string? CurrencySymbol { get; set; }
    [ObservableProperty] public partial DateTime FyStart { get; set; }
    [ObservableProperty] public partial DateTime FyEnd { get; set; }

    // Account editor
    [ObservableProperty] public partial AccountBalance? SelectedAccount { get; set; }
    [ObservableProperty] public partial int AccId { get; set; }
    [ObservableProperty] public partial string? AccName { get; set; }
    [ObservableProperty] public partial AccountType AccType { get; set; }
    [ObservableProperty] public partial string? AccOpening { get; set; }
    [ObservableProperty] public partial DateTime AccOpeningDate { get; set; } = DateTime.Today;
    [ObservableProperty] public partial bool AccActive { get; set; } = true;

    // Payment method editor
    [ObservableProperty] public partial PaymentMethod? SelectedMethod { get; set; }
    [ObservableProperty] public partial int PmId { get; set; }
    [ObservableProperty] public partial string? PmName { get; set; }
    [ObservableProperty] public partial MoneyAccount? PmAccount { get; set; }
    [ObservableProperty] public partial bool PmIsCredit { get; set; }
    [ObservableProperty] public partial bool PmActive { get; set; } = true;
    [ObservableProperty] public partial int PmSort { get; set; }

    // Category editor
    [ObservableProperty] public partial Category? SelectedCategory { get; set; }
    [ObservableProperty] public partial int CatId { get; set; }
    [ObservableProperty] public partial string? CatName { get; set; }
    [ObservableProperty] public partial CategoryKind CatKind { get; set; }
    [ObservableProperty] public partial Treatment CatTreatment { get; set; }
    [ObservableProperty] public partial bool CatActive { get; set; } = true;

    // Policies & backup
    [ObservableProperty] public partial NegativeBalancePolicy NegativePolicy { get; set; }
    [ObservableProperty] public partial OverpaymentPolicy OverpayPolicy { get; set; }
    [ObservableProperty] public partial string? BackdateDays { get; set; }
    [ObservableProperty] public partial bool AutoBackup { get; set; }
    [ObservableProperty] public partial bool DailyBackup { get; set; }
    [ObservableProperty] public partial string? DailyBackupStatus { get; set; }

    /// <summary>Raised after Restore or Delete all data replaced the whole database, so every page reloads.</summary>
    public static event Action? DataReplaced;
    [ObservableProperty] public partial string? Retention { get; set; }
    [ObservableProperty] public partial string? ExternalFolder { get; set; }
    [ObservableProperty] public partial DateTime AuditFrom { get; set; } = DateTime.Today.AddDays(-7);
    [ObservableProperty] public partial DateTime AuditTo { get; set; } = DateTime.Today;

    public override void OnActivated()
    {
        var p = master.GetProfile();
        BusinessName = p.BusinessName; Address = p.Address; Phone = p.Phone; Email = p.Email;
        CurrencyCode = p.CurrencyCode; CurrencySymbol = p.CurrencySymbol;
        FyStart = DT(p.FinancialYearStart); FyEnd = DT(p.FinancialYearEnd);

        NegativePolicy = settings.NegativeBalancePolicy;
        OverpayPolicy = settings.OverpaymentPolicy;
        BackdateDays = settings.BackdateWarnDays.ToString();
        AutoBackup = settings.AutoBackupOnExit;
        DailyBackup = settings.DailyBackupEnabled;
        _loadingAutoUpdate = true;
        AutoUpdate = settings.AutoUpdateCheck;
        _loadingAutoUpdate = false;
        UpdateDailyStatus();
        Retention = settings.BackupRetention.ToString();
        ExternalFolder = settings.ExternalBackupFolder;
        ReloadLists();
        NewAccount(); NewMethod(); NewCategory();
    }

    private void ReloadLists()
    {
        Fill(Accounts, balances.GetAccountBalances(includeInactive: true));
        Fill(ActiveAccounts, master.GetAccounts(activeOnly: true));
        Fill(Methods, master.GetPaymentMethods());
        Fill(Categories, master.GetCategories());
        Fill(Backups, backup.ListBackups());
        LoadAudit();
    }

    [RelayCommand]
    private void SaveProfile()
    {
        if (Try(() => master.SaveProfile(new BusinessProfile
            {
                BusinessName = BusinessName ?? "", Address = Address, Phone = Phone, Email = Email,
                CurrencyCode = CurrencyCode ?? "INR", CurrencySymbol = CurrencySymbol ?? "",
                FinancialYearStart = D(FyStart), FinancialYearEnd = D(FyEnd)
            })))
        {
            Notify("Business profile saved.");
            if (Application.Current.MainWindow?.DataContext is MainViewModel m) m.BusinessName = BusinessName ?? "";
            ReloadLists();
        }
    }

    // ---- Accounts --------------------------------------------------------

    partial void OnSelectedAccountChanged(AccountBalance? value)
    {
        if (value == null) return;
        var a = master.GetAccounts().First(x => x.Id == value.AccountId);
        AccId = a.Id; AccName = a.Name; AccType = a.AccountType; AccOpening = Money.Format(a.OpeningBalance, false);
        AccOpeningDate = DT(a.OpeningDate); AccActive = a.IsActive;
    }

    [RelayCommand]
    private void NewAccount()
    {
        SelectedAccount = null;
        AccId = 0; AccName = null; AccType = AccountType.Bank; AccOpening = null; AccOpeningDate = DT(clock.Today); AccActive = true;
    }

    [RelayCommand]
    private void SaveAccount()
    {
        if (AccId != 0 && !Dialogs.Confirm("Changing an opening balance or date changes all running balances for this account. " +
                                           "The change is recorded in the audit log. Continue?")) return;
        if (Try(() => master.SaveAccount(new MoneyAccount
            {
                Id = AccId, Name = AccName ?? "", AccountType = AccType,
                OpeningBalance = Money.TryParse(AccOpening, out var v) ? v : string.IsNullOrWhiteSpace(AccOpening) ? 0
                    : throw new BusinessRuleException("Opening balance is not a valid amount."),
                OpeningDate = D(AccOpeningDate), IsActive = AccActive
            })))
        {
            Notify($"Account '{AccName}' saved.");
            ReloadLists();
            NewAccount();
        }
    }

    // ---- Payment methods -------------------------------------------------

    partial void OnSelectedMethodChanged(PaymentMethod? value)
    {
        if (value == null) return;
        PmId = value.Id; PmName = value.Name; PmIsCredit = value.IsCredit;
        PmAccount = ActiveAccounts.FirstOrDefault(a => a.Id == value.MoneyAccountId);
        PmActive = value.IsActive; PmSort = value.SortOrder;
    }

    [RelayCommand]
    private void NewMethod()
    {
        SelectedMethod = null;
        PmId = 0; PmName = null; PmAccount = ActiveAccounts.FirstOrDefault(); PmIsCredit = false; PmActive = true; PmSort = Methods.Count + 1;
    }

    [RelayCommand]
    private void SaveMethod()
    {
        if (Try(() => master.SavePaymentMethod(new PaymentMethod
            {
                Id = PmId, Name = PmName ?? "", MoneyAccountId = PmIsCredit ? null : PmAccount?.Id ??
                    throw new BusinessRuleException("Choose the money account this method pays from/into, or tick 'Credit (unpaid)'."),
                IsActive = PmActive, SortOrder = PmSort
            })))
        {
            Notify($"Payment method '{PmName}' saved.");
            ReloadLists();
            NewMethod();
        }
    }

    // ---- Categories ------------------------------------------------------

    partial void OnSelectedCategoryChanged(Category? value)
    {
        if (value == null) return;
        CatId = value.Id; CatName = value.Name; CatKind = value.Kind; CatTreatment = value.Treatment; CatActive = value.IsActive;
    }

    [RelayCommand]
    private void NewCategory()
    {
        SelectedCategory = null;
        CatId = 0; CatName = null; CatKind = CategoryKind.Expense; CatTreatment = Treatment.BusinessExpense; CatActive = true;
    }

    [RelayCommand]
    private void SaveCategory()
    {
        if (Try(() => master.SaveCategory(new Category { Id = CatId, Name = CatName ?? "", Kind = CatKind, Treatment = CatTreatment, IsActive = CatActive })))
        {
            Notify($"Category '{CatName}' saved.");
            ReloadLists();
            NewCategory();
        }
    }

    // ---- Policies --------------------------------------------------------

    [RelayCommand]
    private void SavePolicies()
    {
        if (!int.TryParse(BackdateDays, out var days) || days < 0) { Dialogs.Error("Backdate warning days must be a whole number."); return; }
        if (!int.TryParse(Retention, out var keep) || keep < 1) { Dialogs.Error("Backups to keep must be 1 or more."); return; }
        if (!Try(() =>
            {
                settings.NegativeBalancePolicy = NegativePolicy;
                settings.OverpaymentPolicy = OverpayPolicy;
                settings.BackdateWarnDays = days;
                settings.AutoBackupOnExit = AutoBackup;
                if (settings.DailyBackupEnabled != DailyBackup)
                {
                    settings.DailyBackupEnabled = DailyBackup;
                    if (!App.UsesCustomFolder) App.ApplyMorningBackupSetting(DailyBackup);
                }
                settings.BackupRetention = keep;
                settings.ExternalBackupFolder = string.IsNullOrWhiteSpace(ExternalFolder) ? null : ExternalFolder.Trim();
            })) return;
        Notify("Settings saved.");
        UpdateDailyStatus();
    }

    private void UpdateDailyStatus()
    {
        var last = backup.ListBackups().FirstOrDefault(b => System.IO.Path.GetFileName(b.Path).StartsWith("daily_"));
        DailyBackupStatus = !settings.DailyBackupEnabled ? "Morning backup is off."
            : App.UsesCustomFolder ? "Morning backup covers the main books only, not this separate folder."
            : last == null ? $"First one: tomorrow at {BackupScheduler.At:h:mm tt}, or today when the app is opened after that time."
            : $"Last morning backup: {last.CreatedAt:d MMM yyyy, h:mm tt}.";
    }

    // ---- Backup & restore (NFR-011..NFR-014) ------------------------------

    [RelayCommand]
    private void BackupNow()
    {
        string? file = null;
        if (Try(() => file = backup.CreateBackup()))
        {
            Fill(Backups, backup.ListBackups());
            Dialogs.Info($"Backup created and verified:\n{file}");
        }
    }

    [RelayCommand]
    private void BackupToFolder()
    {
        var folder = Dialogs.PickFolder("Choose a folder or removable drive for the backup", ExternalFolder);
        if (folder == null) return;
        string? file = null;
        if (Try(() => file = backup.CreateBackup(folder)))
            Dialogs.Info($"Backup created and verified:\n{file}\n\nTip: keep at least one backup on a separate drive.");
    }

    [RelayCommand]
    private void ChooseExternal()
    {
        var folder = Dialogs.PickFolder("Folder for an extra automatic backup copy (e.g. USB drive)", ExternalFolder);
        if (folder != null) ExternalFolder = folder;
    }

    [RelayCommand]
    private void Restore(BackupInfo? info)
    {
        var file = info?.Path ?? Dialogs.OpenFile("Choose a backup to restore", "Database backup (*.db)|*.db", backup.BackupFolder);
        if (file == null) return;
        if (!Dialogs.ConfirmDanger($"Restore this backup?\n\n{file}\n\nAll current data will be replaced by the backup. " +
                             "A safety backup of the current data is made first.", "Restore backup", "Restore")) return;
        string? safety = null;
        if (!Try(() => safety = backup.Restore(file))) return;
        Dialogs.Info($"Backup restored and verified.\n\nYour previous data was saved as:\n{safety}");
        Money.Symbol = master.GetProfile().CurrencySymbol;
        OnActivated();
        DataReplaced?.Invoke();
    }

    /// <summary>Erases all books and settings after two warnings; a safety backup is made first.</summary>
    [RelayCommand]
    private void DeleteAllData()
    {
        if (!Dialogs.ConfirmDanger(
                "This deletes ALL your data:\n\n" +
                "• every sale, expense, receipt, payment and transfer\n" +
                "• suppliers, customers' balances, loans and daily closings\n" +
                "• your business profile, accounts, payment methods, categories and settings\n\n" +
                $"{AppInfo.Name} then starts empty, as on the first day. A safety backup is made first, and your " +
                "existing backups are kept, so it can be undone with Restore.",
                "Delete all data?", "Continue")) return;
        var typed = Dialogs.Prompt("To confirm, type DELETE in capital letters:", "Delete all data", danger: "Delete everything");
        if (typed == null) return;
        if (typed.Trim() != "DELETE") { Dialogs.Error("Nothing was deleted. Type DELETE exactly to confirm."); return; }

        string? safety = null;
        if (!Try(() => safety = backup.EraseAllData(clock.Today))) return;
        Money.Symbol = master.GetProfile().CurrencySymbol;
        OnActivated();
        DataReplaced?.Invoke();
        Fill(Backups, backup.ListBackups());
        Dialogs.Info($"All data has been deleted. {AppInfo.Name} is now empty.\n\n" +
                     $"A copy of the deleted data was saved, in case you need it back (Settings → Backup & restore → Restore):\n{safety}",
                     "Data deleted");
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        System.IO.Directory.CreateDirectory(backup.BackupFolder);
        Process.Start(new ProcessStartInfo { FileName = backup.BackupFolder, UseShellExecute = true });
    }

    [RelayCommand]
    private void LoadAudit() => Fill(AuditLog, query.GetAuditLog(D(AuditFrom), D(AuditTo)));
}
