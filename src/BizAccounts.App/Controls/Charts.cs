using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BizAccounts.App.Infrastructure;
using BizAccounts.Domain;

namespace BizAccounts.App.Controls;

/// <summary>One position on the horizontal axis. B is null for single-series charts. Amounts are in paise.</summary>
public record ChartPoint(string Label, string Title, long A, long? B = null)
{
    public string AText => Money.Format(A);
    public string BText => B is long b ? Money.Format(b) : "";
}

/// <summary>One part of a whole. ColorKey is a palette key, so colours follow the theme.</summary>
public record ChartSlice(string Label, long Amount, string Share, string ColorKey)
{
    public string AmountText => Money.Format(Amount);
}

/// <summary>Shared theming, tooltip, hover and draw-in animation for the dashboard charts.</summary>
public abstract class ChartBase : FrameworkElement
{
    protected static DependencyProperty Dp<TOwner, T>(string name, T fallback, PropertyChangedCallback? changed = null) =>
        DependencyProperty.Register(name, typeof(T), typeof(TOwner),
            new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender, changed));

    private static readonly DependencyProperty ProgressProperty = Dp<ChartBase, double>("Progress", 1d);
    private static readonly DependencyProperty LabelBrushProperty = Dp<ChartBase, Brush>("LabelBrush", Brushes.Gray);
    private static readonly DependencyProperty TextBrushProperty = Dp<ChartBase, Brush>("TextBrush", Brushes.Black);
    private static readonly DependencyProperty GridBrushProperty = Dp<ChartBase, Brush>("GridBrush", Brushes.LightGray);
    private static readonly DependencyProperty AxisBrushProperty = Dp<ChartBase, Brush>("AxisBrush", Brushes.Gray);
    private static readonly DependencyProperty SurfaceBrushProperty = Dp<ChartBase, Brush>("SurfaceBrush", Brushes.White);

    protected double Progress => (double)GetValue(ProgressProperty);
    protected Brush LabelBrush => (Brush)GetValue(LabelBrushProperty);
    protected Brush TextBrush => (Brush)GetValue(TextBrushProperty);
    protected Brush GridBrush => (Brush)GetValue(GridBrushProperty);
    protected Brush AxisBrush => (Brush)GetValue(AxisBrushProperty);
    protected Brush SurfaceBrush => (Brush)GetValue(SurfaceBrushProperty);

    protected int Hover { get; private set; } = -1;
    protected abstract int Count { get; }
    protected abstract int HitIndex(Point p);

    /// <summary>Tooltip for one position: where it points, its heading, and (palette key, value, name) rows.</summary>
    protected abstract (Point Anchor, string Title, List<(string Key, string Value, string Name)> Rows) Describe(int index);

    private readonly StackPanel _tip = new() { Margin = new Thickness(12, 9, 14, 9) };
    private readonly Popup _popup;

    protected ChartBase()
    {
        Focusable = true;
        SetResourceReference(LabelBrushProperty, "Muted");
        SetResourceReference(TextBrushProperty, "Text");
        SetResourceReference(GridBrushProperty, "GridLine");
        SetResourceReference(AxisBrushProperty, "InputBorder");
        SetResourceReference(SurfaceBrushProperty, "CardBg");
        SetResourceReference(FocusVisualStyleProperty, "FocusRing");
        var box = new Border { CornerRadius = new CornerRadius(8), Child = _tip };
        box.SetResourceReference(Border.BackgroundProperty, "TooltipBg");
        _popup = new Popup { PlacementTarget = this, Placement = PlacementMode.Relative, AllowsTransparency = true, IsHitTestVisible = false, Child = box };
        Unloaded += (_, _) => SetHover(-1);
    }

    protected Brush Paint(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

    /// <summary>Called when the data changes.</summary>
    protected void Restart()
    {
        SetHover(-1);
        BeginAnimation(ProgressProperty, Motion.Enabled ? Motion.Ease(1, 450, 0) : null);
    }

    protected FormattedText Write(string s, double size, Brush brush, bool bold = false) => new(s, CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface(TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI"), FontStyles.Normal,
            bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnMouseMove(MouseEventArgs e) => SetHover(HitIndex(e.GetPosition(this)));
    protected override void OnMouseLeave(MouseEventArgs e) => SetHover(-1);
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => SetHover(-1);

    /// <summary>Arrow keys read the chart point by point, with the same tooltip as the mouse.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = e.Key switch { Key.Right => 1, Key.Left => -1, _ => 0 };
        if (step == 0 || Count == 0) { base.OnKeyDown(e); return; }
        SetHover(Hover < 0 ? (step > 0 ? 0 : Count - 1) : Math.Clamp(Hover + step, 0, Count - 1));
        e.Handled = true;
    }

    private void SetHover(int index)
    {
        if (index == Hover) return;
        Hover = index;
        InvalidateVisual();
        if (index < 0) { _popup.IsOpen = false; return; }

        var (anchor, title, rows) = Describe(index);
        _tip.Children.Clear();
        _tip.Children.Add(Line(title, "TooltipMuted", 12, new Thickness(0, 0, 0, 3)));
        foreach (var (key, value, name) in rows)
        {
            var mark = new Border { Width = 12, Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            mark.SetResourceReference(Border.BackgroundProperty, key);
            var amount = Line(value, "TooltipFg", 13, new Thickness(0, 0, 8, 0));
            amount.FontWeight = FontWeights.SemiBold;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
            row.Children.Add(mark);
            row.Children.Add(amount);
            row.Children.Add(Line(name, "TooltipMuted", 12, default));
            _tip.Children.Add(row);
        }
        _popup.Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _popup.Child.DesiredSize;
        _popup.HorizontalOffset = anchor.X + 14 + size.Width > ActualWidth ? anchor.X - 14 - size.Width : anchor.X + 14;
        _popup.VerticalOffset = Math.Max(0, anchor.Y - size.Height / 2);
        _popup.IsOpen = true;
    }

    private static TextBlock Line(string text, string brush, double size, Thickness margin)
    {
        var t = new TextBlock { Text = text, FontSize = size, Margin = margin };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        t.SetResourceReference(TextBlock.FontFamilyProperty, "UiFont");
        return t;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}

/// <summary>Grouped bars (two series) or a filled line (one series) over time, on a single axis that includes zero.</summary>
public class TrendChart : ChartBase
{
    public static readonly DependencyProperty PointsProperty =
        Dp<TrendChart, IReadOnlyList<ChartPoint>?>(nameof(Points), null, (d, _) => ((TrendChart)d).Restart());
    public static readonly DependencyProperty IsAreaProperty = Dp<TrendChart, bool>(nameof(IsArea), false);
    public static readonly DependencyProperty NameAProperty = Dp<TrendChart, string>(nameof(NameA), "");
    public static readonly DependencyProperty NameBProperty = Dp<TrendChart, string>(nameof(NameB), "");
    public static readonly DependencyProperty UseLakhsProperty = Dp<TrendChart, bool>(nameof(UseLakhs), false);

    public IReadOnlyList<ChartPoint>? Points { get => (IReadOnlyList<ChartPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public bool IsArea { get => (bool)GetValue(IsAreaProperty); set => SetValue(IsAreaProperty, value); }
    public string NameA { get => (string)GetValue(NameAProperty); set => SetValue(NameAProperty, value); }
    public string NameB { get => (string)GetValue(NameBProperty); set => SetValue(NameBProperty, value); }

    /// <summary>Axis labels use L and Cr (Indian grouping) instead of M.</summary>
    public bool UseLakhs { get => (bool)GetValue(UseLakhsProperty); set => SetValue(UseLakhsProperty, value); }

    private Rect _plot;
    private double _low, _high;

    protected override int Count => Points?.Count ?? 0;
    private double Band => _plot.Width / Math.Max(1, Count);
    private double X(int i) => _plot.Left + Band * (i + 0.5);
    private double Y(double v) => _plot.Bottom - (v - _low) / (_high - _low) * _plot.Height;

    protected override int HitIndex(Point p) =>
        Count == 0 || p.X < _plot.Left || p.X >= _plot.Right ? -1 : Math.Clamp((int)((p.X - _plot.Left) / Band), 0, Count - 1);

    protected override (Point, string, List<(string, string, string)>) Describe(int i)
    {
        var p = Points![i];
        var rows = new List<(string, string, string)> { ("Series1", p.AText, NameA) };
        if (p.B != null) rows.Add(("Series2", p.BText, NameB));
        return (new Point(X(i), Y(Math.Max(p.A, p.B ?? 0))), p.Title, rows);
    }

    private string Tick(double paise)
    {
        var v = paise / 100;
        var a = Math.Abs(v);
        var (div, unit) = a < 1e4 ? (1d, "")
            : UseLakhs ? (a >= 1e7 ? (1e7, "Cr") : a >= 1e5 ? (1e5, "L") : (1e3, "K"))
            : (a >= 1e6 ? (1e6, "M") : (1e3, "K"));
        return (v / div).ToString("#,##0.##", CultureInfo.CurrentCulture) + unit;
    }

    protected override void OnRender(DrawingContext g)
    {
        g.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // the whole surface takes the mouse
        var pts = Points;
        if (pts == null || pts.Count == 0 || ActualWidth < 80 || ActualHeight < 60) return;

        // Clean axis steps of 1, 2, 2.5 or 5 × 10ⁿ.
        double max = Math.Max(400, pts.Max(p => Math.Max(p.A, p.B ?? 0)));
        double min = Math.Min(0, pts.Min(p => Math.Min(p.A, p.B ?? 0)));
        var raw = (max - min) / 400;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var unit = raw / mag;
        var step = (unit <= 1 ? 1 : unit <= 2 ? 2 : unit <= 2.5 ? 2.5 : unit <= 5 ? 5 : 10) * mag * 100;
        _low = Math.Floor(min / step) * step;
        _high = Math.Ceiling(max / step) * step;

        var ticks = new List<(double Value, FormattedText Text)>();
        for (var v = _low; v <= _high + step / 2; v += step) ticks.Add((v, Write(Tick(v), 11, LabelBrush)));
        var left = ticks.Max(t => t.Text.Width) + 10;
        _plot = new Rect(left, 8, Math.Max(1, ActualWidth - left - 4), Math.Max(1, ActualHeight - 34));

        void HLine(double v, Brush b) => g.DrawRectangle(b, null, new Rect(_plot.Left, Math.Round(Y(v)), _plot.Width, 1));
        foreach (var (v, t) in ticks)
        {
            HLine(v, GridBrush);
            g.DrawText(t, new Point(left - 10 - t.Width, Y(v) - t.Height / 2));
        }
        if (Hover >= 0 && !IsArea) g.DrawRoundedRectangle(GridBrush, null, new Rect(X(Hover) - Band / 2, _plot.Top, Band, _plot.Height), 6, 6);

        if (IsArea) DrawArea(g, pts); else DrawBars(g, pts);
        HLine(0, AxisBrush);

        var labels = pts.Select(p => Write(p.Label, 11, LabelBrush)).ToList();
        var every = Math.Max(1, (int)Math.Ceiling((labels.Max(l => l.Width) + 12) / Band));
        for (var i = 0; i < pts.Count; i++)
            if ((pts.Count - 1 - i) % every == 0) // counted from the end, so the latest date is always labelled
                g.DrawText(labels[i], new Point(Math.Min(X(i) - labels[i].Width / 2, ActualWidth - labels[i].Width), _plot.Bottom + 8));
    }

    private void DrawBars(DrawingContext g, IReadOnlyList<ChartPoint> pts)
    {
        var width = Math.Clamp((Band - 8) / 2, 2, 20);
        for (var i = 0; i < pts.Count; i++)
        {
            Bar(g, Paint("Series1"), X(i) - 1 - width, width, pts[i].A * Progress);
            Bar(g, Paint("Series2"), X(i) + 1, width, (pts[i].B ?? 0) * Progress);
        }
    }

    private void Bar(DrawingContext g, Brush brush, double x, double width, double value)
    {
        if (value == 0) return;
        double zero = Y(0), tip = Y(value);
        if (Math.Abs(tip - zero) < 2) tip = zero - 2 * Math.Sign(value); // tiny amounts stay visible
        var r = Math.Min(4, Math.Min(width / 2, Math.Abs(tip - zero)));
        var up = tip < zero ? 1 : -1;
        var sweep = up > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
        var shape = new StreamGeometry(); // rounded at the data end, square on the baseline
        using (var c = shape.Open())
        {
            c.BeginFigure(new Point(x, zero), true, true);
            c.LineTo(new Point(x, tip + r * up), false, false);
            c.ArcTo(new Point(x + r, tip), new Size(r, r), 0, false, sweep, false, false);
            c.LineTo(new Point(x + width - r, tip), false, false);
            c.ArcTo(new Point(x + width, tip + r * up), new Size(r, r), 0, false, sweep, false, false);
            c.LineTo(new Point(x + width, zero), false, false);
        }
        g.DrawGeometry(brush, null, shape);
    }

    private void DrawArea(DrawingContext g, IReadOnlyList<ChartPoint> pts)
    {
        var brush = Paint("Series1");
        var last = pts.Count - 1;
        StreamGeometry Trace(bool filled)
        {
            var s = new StreamGeometry();
            using var c = s.Open();
            c.BeginFigure(filled ? new Point(X(0), Y(0)) : new Point(X(0), Y(pts[0].A)), filled, filled);
            for (var i = filled ? 0 : 1; i <= last; i++) c.LineTo(new Point(X(i), Y(pts[i].A)), true, true);
            if (filled) c.LineTo(new Point(X(last), Y(0)), false, false);
            return s;
        }
        g.PushClip(new RectangleGeometry(new Rect(_plot.Left, 0, _plot.Width * Progress, ActualHeight)));
        g.PushOpacity(0.12);
        g.DrawGeometry(brush, null, Trace(true));
        g.Pop();
        g.DrawGeometry(null, new Pen(brush, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Trace(false));
        g.Pop();
        if (Hover >= 0) g.DrawRectangle(AxisBrush, null, new Rect(Math.Round(X(Hover)), _plot.Top, 1, _plot.Height));
        var dot = Hover >= 0 ? Hover : last;
        if (Progress >= 1 || Hover >= 0) g.DrawEllipse(brush, new Pen(SurfaceBrush, 2), new Point(X(dot), Y(pts[dot].A)), 5, 5);
    }
}

/// <summary>Ring chart with the total in the middle. Pair it with a legend that lists names and amounts.</summary>
public class DonutChart : ChartBase
{
    public static readonly DependencyProperty SlicesProperty =
        Dp<DonutChart, IReadOnlyList<ChartSlice>?>(nameof(Slices), null, (d, _) => ((DonutChart)d).Restart());
    public static readonly DependencyProperty CenterTextProperty = Dp<DonutChart, string?>(nameof(CenterText), null);
    public static readonly DependencyProperty CenterLabelProperty = Dp<DonutChart, string?>(nameof(CenterLabel), null);

    public IReadOnlyList<ChartSlice>? Slices { get => (IReadOnlyList<ChartSlice>?)GetValue(SlicesProperty); set => SetValue(SlicesProperty, value); }
    public string? CenterText { get => (string?)GetValue(CenterTextProperty); set => SetValue(CenterTextProperty, value); }
    public string? CenterLabel { get => (string?)GetValue(CenterLabelProperty); set => SetValue(CenterLabelProperty, value); }

    private const double Ring = 20;
    protected override int Count => Slices?.Count ?? 0;
    private Point Middle => new(ActualWidth / 2, ActualHeight / 2);
    private double Radius => Math.Max(10, Math.Min(ActualWidth, ActualHeight) / 2 - Ring / 2 - 3);

    private static Point On(Point c, double r, double turn) =>
        new(c.X + r * Math.Sin(turn * 2 * Math.PI), c.Y - r * Math.Cos(turn * 2 * Math.PI));

    /// <summary>Start and end of a slice, in turns from twelve o'clock.</summary>
    private (double From, double To) Span(int i)
    {
        double total = Slices!.Sum(s => s.Amount), before = Slices!.Take(i).Sum(s => s.Amount);
        return (before / total, (before + Slices![i].Amount) / total);
    }

    protected override int HitIndex(Point p)
    {
        var v = p - Middle;
        if (Count == 0 || Math.Abs(v.Length - Radius) > Ring / 2 + 5) return -1;
        var turn = Math.Atan2(v.X, -v.Y) / (2 * Math.PI);
        if (turn < 0) turn++;
        for (var i = 0; i < Count; i++) if (turn <= Span(i).To) return i;
        return Count - 1;
    }

    protected override (Point, string, List<(string, string, string)>) Describe(int i)
    {
        var (from, to) = Span(i);
        var s = Slices![i];
        return (On(Middle, Radius, (from + to) / 2), s.Label, [(s.ColorKey, s.AmountText, s.Share)]);
    }

    protected override void OnRender(DrawingContext g)
    {
        g.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        Pen Stroke(int i) => new(Paint(Slices![i].ColorKey), Hover == i ? Ring + 5 : Ring);
        if (Count == 0) g.DrawEllipse(null, new Pen(GridBrush, Ring), Middle, Radius, Radius);
        else if (Count == 1 && Progress >= 1) g.DrawEllipse(null, Stroke(0), Middle, Radius, Radius);
        else
        {
            var gap = 1 / (2 * Math.PI * Radius); // 2px of surface between neighbours
            for (var i = 0; i < Count; i++)
            {
                var (from, to) = Span(i);
                from = from * Progress + gap;
                to = Math.Max(to * Progress - gap, from + gap);
                var arc = new StreamGeometry();
                using (var c = arc.Open())
                {
                    c.BeginFigure(On(Middle, Radius, from), false, false);
                    c.ArcTo(On(Middle, Radius, to), new Size(Radius, Radius), 0, to - from > 0.5, SweepDirection.Clockwise, true, false);
                }
                g.DrawGeometry(null, Stroke(i), arc);
            }
        }
        double size = 17, room = (Radius - Ring / 2) * 2 - 14;
        var value = Write(CenterText ?? "", size, TextBrush, true);
        while (value.Width > room && size > 9) value = Write(CenterText ?? "", --size, TextBrush, true);
        var label = Write(CenterLabel ?? "", 11, LabelBrush);
        g.DrawText(value, new Point(Middle.X - value.Width / 2, Middle.Y - value.Height / 2 - 7));
        g.DrawText(label, new Point(Middle.X - label.Width / 2, Middle.Y + value.Height / 2 - 5));
    }
}
