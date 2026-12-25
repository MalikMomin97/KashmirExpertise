using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using BizAccounts.App.Infrastructure;
using BizAccounts.Services;

namespace BizAccounts.App.Controls;

/// <summary>DataGrid that renders a <see cref="ReportTable"/>: columns are built per report, amounts right-aligned,
/// the totals row in bold. Rows are string arrays bound by index.</summary>
public class ReportGrid : DataGrid
{
    public static readonly DependencyProperty TableProperty = DependencyProperty.Register(
        nameof(Table), typeof(ReportTable), typeof(ReportGrid), new PropertyMetadata(null, (d, _) => ((ReportGrid)d).Rebuild()));

    public ReportTable? Table
    {
        get => (ReportTable?)GetValue(TableProperty);
        set => SetValue(TableProperty, value);
    }

    public ReportGrid()
    {
        AutoGenerateColumns = false;
        IsReadOnly = true;
        Ui.SetEmptyText(this, "No figures for this selection");
        CanUserSortColumns = false; // running balances only make sense in posted order
        SetResourceReference(StyleProperty, typeof(DataGrid));
        Loaded += (_, _) => TintRows();
    }

    /// <summary>Totals and highlighted rows get a tinted background (kept when hovered or selected by the base style).</summary>
    private void TintRows()
    {
        if (RowStyle != null) return;
        var row = new Style(typeof(DataGridRow), TryFindResource(typeof(DataGridRow)) as Style);
        row.Triggers.Add(new DataTrigger { Binding = new Binding("IsTotal"), Value = true,
            Setters = { new Setter(BackgroundProperty, new DynamicResourceExtension("Subtle")) } });
        row.Triggers.Add(new DataTrigger { Binding = new Binding("IsHighlight"), Value = true,
            Setters = { new Setter(BackgroundProperty, new DynamicResourceExtension("AccentSoft")) } });
        RowStyle = row;
    }

    private static readonly NegativeTextConverter Negative = new();

    private void Rebuild()
    {
        Columns.Clear();
        var t = Table;
        if (t == null) { ItemsSource = null; return; }

        for (int i = 0; i < t.Columns.Count; i++)
        {
            var col = new DataGridTextColumn
            {
                Header = t.Columns[i],
                Binding = new Binding($"Cells[{i}]"),
                Width = t.NumericColumns.Contains(i) ? new DataGridLength(1, DataGridLengthUnitType.Auto) : DataGridLength.Auto,
                MinWidth = t.NumericColumns.Contains(i) ? 96 : 60
            };
            var style = new Style(typeof(TextBlock));
            if (t.NumericColumns.Contains(i))
                style.Triggers.Add(new DataTrigger
                {
                    Binding = new Binding($"Cells[{i}]") { Converter = Negative }, Value = true,
                    Setters = { new Setter(TextBlock.ForegroundProperty, new DynamicResourceExtension("Bad")) }
                });
            if (t.NumericColumns.Contains(i)) style.Setters.Add(new Setter(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right));
            style.Triggers.Add(new DataTrigger { Binding = new Binding("IsTotal"), Value = true, Setters = { new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold) } });
            style.Triggers.Add(new DataTrigger { Binding = new Binding("IsHighlight"), Value = true, Setters = { new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold) } });
            col.ElementStyle = style;
            if (t.NumericColumns.Contains(i)) col.HeaderStyle = (Style)Application.Current.FindResource("RightHeader");
            Columns.Add(col);
        }
        var rows = t.Rows.Select((r, i) => new ReportRow(r, false, t.HighlightRows.Contains(i))).ToList();
        if (t.Totals != null) rows.Add(new ReportRow(t.Totals, true, false));
        ItemsSource = rows;
    }
}

/// <param name="IsHighlight">Opening balance or sub-total: bold on a tinted row.</param>
public record ReportRow(string[] Cells, bool IsTotal, bool IsHighlight);
