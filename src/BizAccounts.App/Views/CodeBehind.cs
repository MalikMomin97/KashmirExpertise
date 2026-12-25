using System.Windows;
using System.Windows.Controls;
using BizAccounts.App.Infrastructure;
using BizAccounts.App.ViewModels;
using BizAccounts.Services;

namespace BizAccounts.App.Views;

// Views are pure XAML bound to view models; code-behind is limited to InitializeComponent.
public partial class PaymentEditor : UserControl { public PaymentEditor() => InitializeComponent(); }
public partial class DashboardView : UserControl
{
    public DashboardView() => InitializeComponent();

    /// <summary>Headline cards sit in one row on wide windows and two rows on smaller ones.</summary>
    private void Kpis_Loaded(object sender, RoutedEventArgs e)
    {
        var grid = (System.Windows.Controls.Primitives.UniformGrid)sender;
        void Fit() => grid.Columns = ActualWidth >= 1300 ? 6 : 3;
        SizeChanged += (_, _) => Fit();
        Fit();
    }

    /// <summary>Opens Reports on the Savings Statement for the dashboard's dates.</summary>
    private void SavingsStatement_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ViewModels.DashboardViewModel vm) return;
        vm.ShowSavingsCommand.Execute(null);
        if (Window.GetWindow(this)?.DataContext is ViewModels.MainViewModel main) main.GoCommand.Execute("P");
    }
}
public partial class SalesView : UserControl { public SalesView() => InitializeComponent(); }
public partial class MoneyOutView : UserControl { public MoneyOutView() => InitializeComponent(); }
public partial class CreditorsView : UserControl { public CreditorsView() => InitializeComponent(); }
public partial class CashBankView : UserControl { public CashBankView() => InitializeComponent(); }
public partial class SpecialRegisterView : UserControl { public SpecialRegisterView() => InitializeComponent(); }
public partial class ClosingView : UserControl { public ClosingView() => InitializeComponent(); }
public partial class TransactionsView : UserControl { public TransactionsView() => InitializeComponent(); }
public partial class ReportsView : UserControl { public ReportsView() => InitializeComponent(); }
public partial class SettingsView : UserControl { public SettingsView() => InitializeComponent(); }

public partial class TxnDetailWindow : Window
{
    public TxnDetailWindow()
    {
        InitializeComponent();
        ThemeManager.Attach(this);
    }

    /// <summary>Shows the detail dialog; returns true if the transaction was edited or voided.</summary>
    public static bool ShowFor(int id, QueryService query, PostingService posting)
    {
        TxnDetailViewModel vm;
        try { vm = new TxnDetailViewModel(id, query, posting); }
        catch (BusinessRuleException ex) { Dialogs.Error(ex.Message); return false; }
        var w = new TxnDetailWindow { DataContext = vm, Owner = Application.Current.MainWindow };
        vm.RequestClose += w.Close;
        w.ShowDialog();
        if (vm.EditRequested) TxnActions.Edit(id);
        return vm.Changed || vm.EditRequested;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
