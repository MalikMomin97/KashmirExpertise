using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BizAccounts.App.Infrastructure;
using BizAccounts.Domain;

namespace BizAccounts.App.Controls;

/// <summary>Attached properties that the themed templates read.</summary>
public static class Ui
{
    private static DependencyProperty Attach<T>(string name, T fallback, PropertyChangedCallback? changed = null) =>
        DependencyProperty.RegisterAttached(name, typeof(T), typeof(Ui), new PropertyMetadata(fallback, changed));

    // ---- Text boxes ------------------------------------------------------

    public static readonly DependencyProperty PlaceholderProperty = Attach("Placeholder", "");
    public static string GetPlaceholder(DependencyObject o) => (string)o.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject o, string v) => o.SetValue(PlaceholderProperty, v);

    public static readonly DependencyProperty HasErrorProperty = Attach("HasError", false);
    public static bool GetHasError(DependencyObject o) => (bool)o.GetValue(HasErrorProperty);
    public static void SetHasError(DependencyObject o, bool v) => o.SetValue(HasErrorProperty, v);

    /// <summary>Inline message under the box; null or empty means valid.</summary>
    public static readonly DependencyProperty ErrorProperty = Attach<string?>("Error", null,
        (o, e) => SetHasError(o, !string.IsNullOrEmpty(e.NewValue as string)));
    public static string? GetError(DependencyObject o) => (string?)o.GetValue(ErrorProperty);
    public static void SetError(DependencyObject o, string? v) => o.SetValue(ErrorProperty, v);

    /// <summary>Shows the currency symbol, and tidies the amount (1234.5 becomes 1,234.50) when focus leaves.</summary>
    public static readonly DependencyProperty IsMoneyProperty = Attach("IsMoney", false, (o, e) =>
    {
        if (o is not TextBox t) return;
        t.LostKeyboardFocus -= TidyAmount;
        if (e.NewValue is true) t.LostKeyboardFocus += TidyAmount;
    });
    public static bool GetIsMoney(DependencyObject o) => (bool)o.GetValue(IsMoneyProperty);
    public static void SetIsMoney(DependencyObject o, bool v) => o.SetValue(IsMoneyProperty, v);

    private static void TidyAmount(object sender, KeyboardFocusChangedEventArgs e)
    {
        var t = (TextBox)sender;
        if (t.IsReadOnly || !Money.TryParse(t.Text, out var v)) return;
        var tidy = Money.Format(v, withSymbol: false);
        if (tidy != t.Text) t.SetCurrentValue(TextBox.TextProperty, tidy);
    }

    // ---- Grids -----------------------------------------------------------

    public static readonly DependencyProperty EmptyTextProperty = Attach("EmptyText", "");
    public static string GetEmptyText(DependencyObject o) => (string)o.GetValue(EmptyTextProperty);
    public static void SetEmptyText(DependencyObject o, string v) => o.SetValue(EmptyTextProperty, v);

    /// <summary>A grid with nothing left to scroll passes the mouse wheel to the page instead of swallowing it.</summary>
    public static void RegisterWheelPassThrough() => EventManager.RegisterClassHandler(typeof(DataGrid), UIElement.PreviewMouseWheelEvent,
        new MouseWheelEventHandler((s, e) =>
        {
            var grid = (DataGrid)s;
            if (e.Handled || Find<ScrollViewer>(grid) is not { } inner) return;
            var stuck = e.Delta > 0 ? inner.VerticalOffset <= 0 : inner.VerticalOffset >= inner.ScrollableHeight;
            if (!stuck || VisualTreeHelper.GetParent(grid) is not UIElement parent) return;
            e.Handled = true;
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = grid });
        }));

    private static T? Find<T>(DependencyObject o) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is T hit) return hit;
            if (Find<T>(c) is { } deeper) return deeper;
        }
        return null;
    }

    // ---- Charts ----------------------------------------------------------

    /// <summary>Fills a legend swatch from a palette key held in data, so it follows the theme.</summary>
    public static readonly DependencyProperty SwatchProperty = Attach<string?>("Swatch", null, (o, e) =>
    {
        if (o is Shape s && e.NewValue is string key) s.SetResourceReference(Shape.FillProperty, key);
    });
    public static string? GetSwatch(DependencyObject o) => (string?)o.GetValue(SwatchProperty);
    public static void SetSwatch(DependencyObject o, string? v) => o.SetValue(SwatchProperty, v);
}

/// <summary>Hosts the current page and eases each new one in.</summary>
public class PageHost : ContentControl
{
    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        Motion.Enter(this);
    }
}
