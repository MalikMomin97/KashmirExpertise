using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using BizAccounts.App.Infrastructure;
using BizAccounts.App.Views;
using BizAccounts.Services;
using Microsoft.Extensions.DependencyInjection;

namespace BizAccounts.App.Controls;

/// <summary>Standard transaction list. Double-click or Enter opens details / audit history / void.</summary>
public class TxnGrid : DataGrid
{
    public static readonly DependencyProperty RefreshCommandProperty = DependencyProperty.Register(
        nameof(RefreshCommand), typeof(ICommand), typeof(TxnGrid));

    public ICommand? RefreshCommand
    {
        get => (ICommand?)GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    public TxnGrid()
    {
        SetResourceReference(StyleProperty, typeof(DataGrid));
        AutoGenerateColumns = false;
        IsReadOnly = true;
        AutomationProperties.SetHelpText(this, "Double-click or press Enter for details; right-click to edit or delete; Delete key deletes");
        Ui.SetEmptyText(this, "No entries for these dates");

        // Most-used columns first, so amount and status show without scrolling on small screens.
        Columns.Add(Text("Date", nameof(TxnRow.Date), conv: "DateOnly"));
        Columns.Add(Text("No.", nameof(TxnRow.TxnNo)));
        Columns.Add(Text("Type", nameof(TxnRow.TypeLabel)));
        Columns.Add(Text("Amount", nameof(TxnRow.AmountText), right: true));
        Columns.Add(new DataGridTemplateColumn
        {
            Header = "Status", SortMemberPath = nameof(TxnRow.Status),
            CellTemplate = (DataTemplate)Application.Current.FindResource("StatusBadge")
        });
        Columns.Add(Text("Category", nameof(TxnRow.Category)));
        Columns.Add(Text("Customer / Payee", nameof(TxnRow.Party)));
        Columns.Add(Text("Supplier", nameof(TxnRow.Supplier)));
        Columns.Add(Text("Account", nameof(TxnRow.Accounts)));
        Columns.Add(Text("Description", nameof(TxnRow.Description)));

        var rowStyle = new Style(typeof(DataGridRow), (Style)Application.Current.FindResource(typeof(DataGridRow)));
        rowStyle.Triggers.Add(new DataTrigger
        {
            Binding = new Binding(nameof(TxnRow.IsVoided)), Value = true,
            Setters =
            {
                new Setter(ForegroundProperty, new DynamicResourceExtension("Muted")),
                new Setter(FontStyleProperty, FontStyles.Italic)
            }
        });
        RowStyle = rowStyle;

        ContextMenu = new ContextMenu();
        ContextMenu.Items.Add(Item("Open details", "\uE8A5", "Enter", _ => Open()));
        ContextMenu.Items.Add(Item("Edit", "\uE70F", "", r =>
        {
            if (r.IsVoided) { Dialogs.Info("A voided entry cannot be edited. Delete it, or enter it again."); return; }
            TxnActions.Edit(r.Id);
        }));
        ContextMenu.Items.Add(Item("Delete", "\uE74D", "Del", r =>
        {
            if (TxnActions.ConfirmAndDelete(App.Services.GetRequiredService<PostingService>(), r.Id, r.TxnNo, r.Amount))
                RefreshCommand?.Execute(null);
        }));
        ContextMenu.Items.Add(Item("Copy number", "\uE8C8", "", r => Clipboard.SetDataObject(r.TxnNo)));
        ContextMenu.Items.Add(Item("Copy amount", "\uE8C8", "", r => Clipboard.SetDataObject(r.AmountText)));
        ContextMenuOpening += (_, e) =>
        {
            // Right-click acts on the row under the mouse; the keyboard menu key uses the selected row.
            if (e.CursorLeft >= 0)
            {
                if (e.OriginalSource is not DependencyObject d || ItemsControl.ContainerFromElement(this, d) is not DataGridRow row) { e.Handled = true; return; }
                SelectedItem = row.Item;
            }
            if (SelectedItem == null) e.Handled = true;
        };
        MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(this, d) is DataGridRow) Open();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && SelectedItem != null) { Open(); e.Handled = true; }
            else if (e.Key == Key.Delete && SelectedItem is TxnRow r)
            {
                e.Handled = true;
                if (TxnActions.ConfirmAndDelete(App.Services.GetRequiredService<PostingService>(), r.Id, r.TxnNo, r.Amount))
                    RefreshCommand?.Execute(null);
            }
        };
    }

    private MenuItem Item(string header, string icon, string gesture, Action<TxnRow> run)
    {
        var m = new MenuItem { Header = header, Icon = icon, InputGestureText = gesture };
        m.Click += (_, _) => { if (SelectedItem is TxnRow r) run(r); };
        return m;
    }

    private static DataGridTextColumn Text(string header, string path, bool right = false, string? conv = null)
    {
        var b = new Binding(path);
        if (conv != null) b.Converter = (IValueConverter)Application.Current.Resources[conv];
        var c = new DataGridTextColumn { Header = header, Binding = b };
        if (path == nameof(TxnRow.AmountText)) c.SortMemberPath = nameof(TxnRow.Amount); // sort as a number, not as text
        if (right)
        {
            var s = new Style(typeof(TextBlock));
            s.Setters.Add(new Setter(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right));
            s.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
            c.ElementStyle = s;
            c.MinWidth = 112;
            c.HeaderStyle = (Style)Application.Current.FindResource("RightHeader");
        }
        return c;
    }

    private void Open()
    {
        if (SelectedItem is not TxnRow row) return;
        var sp = App.Services;
        if (TxnDetailWindow.ShowFor(row.Id, sp.GetRequiredService<QueryService>(), sp.GetRequiredService<PostingService>()))
            RefreshCommand?.Execute(null);
    }
}
