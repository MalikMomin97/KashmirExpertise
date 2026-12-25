using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BizAccounts.App.Infrastructure;
using BizAccounts.App.ViewModels;
using BizAccounts.App.Views;

namespace BizAccounts.App;

public partial class MainWindow : Window
{
    public static readonly RoutedCommand SearchCommand = new();
    public static readonly RoutedCommand SidebarCommand = new();
    public static readonly RoutedCommand ShortcutsCommand = new();

    private const double Wide = 224, Narrow = 70, AutoCollapseBelow = 1120;
    private bool? _wasSmall;

    public static readonly DependencyProperty IsCollapsedProperty = DependencyProperty.Register(
        nameof(IsCollapsed), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    public bool IsCollapsed { get => (bool)GetValue(IsCollapsedProperty); private set => SetValue(IsCollapsedProperty, value); }

    private MainViewModel Vm => (MainViewModel)DataContext;

    public MainWindow()
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        // Keep the preferred size on large screens, but never open bigger than a small laptop's desktop.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        ToastList.ItemsSource = Toasts.Items;
        CommandBindings.Add(new CommandBinding(SearchCommand, (_, _) => CommandPalette.ShowFor(this, Vm)));
        CommandBindings.Add(new CommandBinding(SidebarCommand, (_, _) => ToggleSidebar()));
        CommandBindings.Add(new CommandBinding(ShortcutsCommand, (_, _) => ShowShortcuts()));
    }

    private void Search_Click(object sender, RoutedEventArgs e) => CommandPalette.ShowFor(this, Vm);
    private void Sidebar_Click(object sender, RoutedEventArgs e) => ToggleSidebar();

    /// <summary>Small windows start collapsed; wide ones use the remembered choice.</summary>
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var small = ActualWidth < AutoCollapseBelow;
        if (small == _wasSmall) return;
        var first = _wasSmall == null;
        _wasSmall = small;
        SetSidebar(small || Vm.SidebarCollapsed, animate: !first);
    }

    private void ToggleSidebar()
    {
        SetSidebar(!IsCollapsed, animate: true);
        if (_wasSmall != true) Vm.SidebarCollapsed = IsCollapsed;
    }

    private void SetSidebar(bool collapsed, bool animate)
    {
        IsCollapsed = collapsed;
        Sidebar.BeginAnimation(WidthProperty, Motion.Ease(collapsed ? Narrow : Wide, animate ? 160 : 0));
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = NewButton, Placement = PlacementMode.Left, HorizontalOffset = NewButton.ActualWidth + 12, VerticalOffset = NewButton.ActualHeight };
        foreach (var a in Vm.QuickActions)
        {
            var item = new MenuItem { Header = a.Title, Icon = a.Icon, InputGestureText = a.Shortcut };
            item.Click += (_, _) => a.Run();
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void ShowShortcuts() => Dialogs.Info(
        "Ctrl+K   Search everything\nCtrl+1 … Ctrl+0   Open a page, in menu order\nCtrl+N   New sale\nCtrl+E   New expense\n" +
        "Ctrl+B   Show or hide menu names\nF5   Refresh the dashboard, a list or a report\n" +
        "Alt+S   Save the open form\nEnter   Open the selected row in a list", "Keyboard shortcuts");
}
