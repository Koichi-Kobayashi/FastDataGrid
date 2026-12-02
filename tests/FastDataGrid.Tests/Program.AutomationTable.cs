using System.Windows.Automation;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private static void RunTableClient(AutomationElement grid)
    {
        var table = (TablePattern)grid.GetCurrentPattern(TablePattern.Pattern);
        var gridPattern = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
        var scroll = (ScrollPattern)grid.GetCurrentPattern(ScrollPattern.Pattern);
        Equal(RowOrColumnMajor.RowMajor, table.Current.RowOrColumnMajor);
        Equal(0, table.Current.GetRowHeaders().Length);

        var item = gridPattern.GetItem(0, 1);
        var tableItem = (TableItemPattern)item.GetCurrentPattern(TableItemPattern.Pattern);
        var gridItem = (GridItemPattern)item.GetCurrentPattern(GridItemPattern.Pattern);
        var header = tableItem.Current.GetColumnHeaderItems().Single();
        Equal("Header 1", header.Current.Name);
        Equal(1, gridItem.Current.Column);
        Equal(0, tableItem.Current.GetRowHeaderItems().Length);
        Equal(ControlType.Header, TreeWalker.ControlViewWalker.GetParent(header).Current.ControlType);
        Equal(true, header.Current.IsControlElement);
        Equal(false, header.Current.IsContentElement);

        var all = table.Current.GetColumnHeaders();
        Equal(400, all.Length);
        Equal(header, all[1]);
        Equal("column-key/c399", all[^1].Current.AutomationId);
        Equal("Header 399", all[^1].Current.Name);
        Equal(ControlType.HeaderItem, all[^1].Current.ControlType);
        Equal(true, all[^1].Current.IsOffscreen);
        Equal(0d, scroll.Current.HorizontalScrollPercent);
        Equal(0d, scroll.Current.VerticalScrollPercent);
    }
}
