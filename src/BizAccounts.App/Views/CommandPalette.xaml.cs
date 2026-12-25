using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BizAccounts.App.Infrastructure;
using BizAccounts.App.ViewModels;

namespace BizAccounts.App.Views;

/// <summary>Ctrl+K search. A separate modal window, so Enter can never reach the Save button of the form behind it.</summary>
public partial class CommandPalette : Window
{
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private SearchHit? _chosen;
    private bool _closing;

    private CommandPalette(Window owner, MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        Owner = owner;
        Height = Math.Clamp(owner.ActualHeight - 130, 320, 540);
        var at = PresentationSource.FromVisual(owner)!.CompositionTarget.TransformFromDevice
            .Transform(owner.PointToScreen(new Point(owner.ActualWidth / 2, 60)));
        Left = at.X - Width / 2;
        Top = at.Y;
        _delay.Tick += (_, _) => { _delay.Stop(); Fill(); };
        Loaded += (_, _) => { Fill(); Box.Focus(); Motion.Enter((UIElement)Content, -6, 120); };
        Closing += (_, _) => { _closing = true; _delay.Stop(); };
        Deactivated += (_, _) => { if (!_closing) Close(); };
        PreviewKeyDown += OnKey;
    }

    public static void ShowFor(Window owner, MainViewModel vm)
    {
        var w = new CommandPalette(owner, vm);
        w.ShowDialog();
        w._chosen?.Run(); // after closing, so a page or detail window opens over the main window
    }

    private void Fill()
    {
        var hits = _vm.Search(Box.Text);
        List.ItemsSource = hits;
        List.SelectedIndex = hits.Count > 0 ? 0 : -1;
        None.Visibility = hits.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Box_TextChanged(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _delay.Stop();
        _delay.Start();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Enter:
                if (_delay.IsEnabled) { _delay.Stop(); Fill(); }
                Choose(List.SelectedItem as SearchHit);
                break;
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Move(int by)
    {
        if (List.Items.Count == 0) return;
        List.SelectedIndex = Math.Clamp(List.SelectedIndex + by, 0, List.Items.Count - 1);
        List.ScrollIntoView(List.SelectedItem);
    }

    private void Item_Click(object sender, MouseButtonEventArgs e) => Choose((sender as ListBoxItem)?.DataContext as SearchHit);

    private void Choose(SearchHit? hit)
    {
        if (hit == null) return;
        _chosen = hit;
        Close();
    }
}
