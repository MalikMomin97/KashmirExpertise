using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BizAccounts.Services;

namespace BizAccounts.App.Infrastructure;

/// <summary>Prints a report table through the Windows print dialog (choose "Microsoft Print to PDF" for a PDF).</summary>
public static class ReportPrinter
{
    public static void Print(ReportTable t)
    {
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;

        var doc = new FlowDocument
        {
            FontFamily = Application.Current.TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI"), FontSize = 10,
            PageWidth = dlg.PrintableAreaWidth, PageHeight = dlg.PrintableAreaHeight,
            PagePadding = new Thickness(40), ColumnWidth = double.PositiveInfinity
        };
        doc.Blocks.Add(new Paragraph(new Run(t.Title)) { FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0) });
        doc.Blocks.Add(new Paragraph(new Run(t.Subtitle)) { Foreground = Brushes.DimGray, Margin = new Thickness(0, 2, 0, 10) });

        var table = new Table { CellSpacing = 0, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0, 0, 0, 1) };
        foreach (var _ in t.Columns) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        table.RowGroups.Add(group);

        TableRow Row(IEnumerable<string> cells, bool bold, Brush? bg = null)
        {
            var row = new TableRow { Background = bg };
            int i = 0;
            foreach (var c in cells)
            {
                row.Cells.Add(new TableCell(new Paragraph(new Run(c))
                {
                    TextAlignment = t.NumericColumns.Contains(i) ? TextAlignment.Right : TextAlignment.Left, Margin = new Thickness(0)
                })
                {
                    Padding = new Thickness(4, 3, 4, 3), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                    BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 0.5)
                });
                i++;
            }
            return row;
        }

        group.Rows.Add(Row(t.Columns, true, new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6))));
        foreach (var r in t.Rows) group.Rows.Add(Row(r, false));
        if (t.Totals != null) group.Rows.Add(Row(t.Totals, true));
        doc.Blocks.Add(table);
        foreach (var n in t.Notes) doc.Blocks.Add(new Paragraph(new Run(n)) { Foreground = Brushes.DimGray, Margin = new Thickness(0, 6, 0, 0) });
        doc.Blocks.Add(new Paragraph(new Run($"Printed {DateTime.Now:g}")) { Foreground = Brushes.Gray, FontSize = 8, Margin = new Thickness(0, 12, 0, 0) });

        dlg.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, t.Title);
    }
}
