using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BizAccounts.Domain;
using BizAccounts.Services;

namespace BizAccounts.App.Infrastructure;

/// <summary>Prints a report through the Windows print dialog with the same structure as the PDF: letterhead, key figures,
/// the table with highlighted rows and totals, and notes. (Download PDF gives page numbers and repeated headers.)</summary>
public static class ReportPrinter
{
    private static readonly Brush Text = Hex("#573D32"), Muted = Hex("#7E695D"), Accent = Hex("#C47755"), AccentText = Hex("#9A5639"),
        Line = Hex("#E8DDD1"), Subtle = Hex("#FAF6F0"), HeaderFill = Hex("#F1E7DC"), Highlight = Hex("#F5E5DC"),
        Good = Hex("#2F7357"), Bad = Hex("#A8423B");

    private static Brush Hex(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c)!; b.Freeze(); return b; }

    public static void Print(ReportTable t)
    {
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;

        var doc = new FlowDocument
        {
            FontFamily = Application.Current.TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI"), FontSize = 10,
            Foreground = Text, PageWidth = dlg.PrintableAreaWidth, PageHeight = dlg.PrintableAreaHeight,
            PagePadding = new Thickness(44), ColumnWidth = double.PositiveInfinity
        };
        Paragraph P(string text, double size, Brush? color = null, bool bold = false, double after = 0) =>
            new(new Run(text)) { FontSize = size, Foreground = color ?? Text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 0, 0, after) };

        // Letterhead
        doc.Blocks.Add(P(string.IsNullOrEmpty(t.BusinessName) ? AppInfo.Name : t.BusinessName, 17, bold: true));
        foreach (var line in t.BusinessDetails) doc.Blocks.Add(P(line, 8.5, Muted));
        doc.Blocks.Add(new Paragraph { BorderBrush = Accent, BorderThickness = new Thickness(0, 0, 0, 1.5), Margin = new Thickness(0, 4, 0, 10), FontSize = 1 });
        if (!string.IsNullOrEmpty(t.Group)) doc.Blocks.Add(P(t.Group.ToUpperInvariant(), 8, AccentText, true));
        doc.Blocks.Add(P(t.Title, 15, bold: true));
        doc.Blocks.Add(P(t.Subtitle, 10));
        if (!string.IsNullOrEmpty(t.Description)) doc.Blocks.Add(P(t.Description, 9, Muted, after: 8));

        // Key figures
        if (t.Summary.Count > 0)
        {
            var figs = new Table { CellSpacing = 6, Margin = new Thickness(-6, 0, -6, 6) };
            foreach (var _ in t.Summary) figs.Columns.Add(new TableColumn());
            var row = new TableRow();
            foreach (var f in t.Summary)
            {
                var cell = new TableCell { Background = Subtle, BorderBrush = Accent, BorderThickness = new Thickness(0, 1.5, 0, 0), Padding = new Thickness(7, 5, 7, 5) };
                cell.Blocks.Add(P(f.Label, 8, Muted));
                cell.Blocks.Add(P(f.Value, f.Value.Length > 16 ? 10 : 12.5, f.Tone == "Bad" ? Bad : f.Tone == "Good" ? Good : Text, true));
                if (f.Note != null) cell.Blocks.Add(P(f.Note, 7.5, Muted));
                row.Cells.Add(cell);
            }
            figs.RowGroups.Add(new TableRowGroup { Rows = { row } });
            doc.Blocks.Add(figs);
        }

        // Table
        var table = new Table { CellSpacing = 0, FontSize = t.Columns.Count >= ReportPdf.LandscapeFromColumns ? 8.5 : 9.5 };
        foreach (var _ in t.Columns) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        table.RowGroups.Add(group);

        TableRow Row(IEnumerable<string> cells, bool bold, Brush? bg)
        {
            var row = new TableRow { Background = bg };
            int i = 0;
            foreach (var c in cells)
            {
                bool numeric = t.NumericColumns.Contains(i);
                row.Cells.Add(new TableCell(new Paragraph(new Run(c))
                {
                    TextAlignment = numeric ? TextAlignment.Right : TextAlignment.Left, Margin = new Thickness(0),
                    Foreground = numeric && (c.StartsWith('-') || c.StartsWith('(')) ? Bad : Text
                })
                {
                    Padding = new Thickness(4, 3, 4, 3), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                    BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 0.5)
                });
                i++;
            }
            return row;
        }

        group.Rows.Add(Row(t.Columns, true, HeaderFill));
        for (int r = 0; r < t.Rows.Count; r++)
        {
            bool hl = t.HighlightRows.Contains(r);
            group.Rows.Add(Row(t.Rows[r], hl, hl ? Highlight : r % 2 == 1 ? Subtle : null));
        }
        if (t.Totals != null) group.Rows.Add(Row(t.Totals, true, HeaderFill));
        if (t.Rows.Count == 0 && t.Totals == null) doc.Blocks.Add(P("No figures for this selection.", 10, Muted));
        else doc.Blocks.Add(table);

        // Notes and footer
        if (t.Notes.Count > 0)
        {
            var notes = P("Notes", 10, bold: true, after: 2);
            notes.Margin = new Thickness(0, 12, 0, 2);
            doc.Blocks.Add(notes);
            foreach (var n in t.Notes) doc.Blocks.Add(new Paragraph(new Run("•  " + n)) { FontSize = 8.5, Foreground = Muted, Margin = new Thickness(0, 2, 0, 0) });
        }
        doc.Blocks.Add(P($"Generated by {AppInfo.Name} on {t.GeneratedAt:d MMM yyyy, h:mm tt}", 8, Muted));
        doc.Blocks.LastBlock.Margin = new Thickness(0, 14, 0, 0);

        dlg.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, t.Title);
    }
}
