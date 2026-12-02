using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private const string UnicodeKey = "日本語/👩‍💻 +%";

    private static async Task AutomationUnindexedKeys()
    {
        var grid = new FastDataGrid
        {
            ItemsSource = new SearchRow[]
            {
                new(UnicodeKey, 30), new("before", 100), new(null, 20), new("\uD800", 10)
            },
            RowAutomationIdSelector = item => ((SearchRow)item!).Key
        };
        AutomationProperties.SetAutomationId(grid, "ProbeGrid");
        var column = new FastDataGridTextColumn { SortKeySelector = item => ((SearchRow)item!).Rank };
        grid.Columns.Add(column);
        var window = new Window { Width = 380, Height = 310, Content = grid, ShowInTaskbar = false };
        try
        {
            await Paint(window.Show);
            Equal(true, await grid.SortAsync(column, ListSortDirection.Descending));
            await External(window, "unindexed-keys");
            Equal(0d, grid.VerticalOffset);
        }
        finally { window.Close(); }
    }

    private static void RunUnindexedKeysClient(AutomationElement grid)
    {
        var container = (ItemContainerPattern)grid.GetCurrentPattern(ItemContainerPattern.Pattern);
        AutomationElement? Lookup(string id, AutomationElement? after = null) =>
            container.FindItemByProperty(after, AutomationElement.AutomationIdProperty, id);
        var first = Lookup("row-key/before")!;
        var encoded = "row-key/" + Uri.EscapeDataString(UnicodeKey);
        var unicode = Lookup(encoded, first)!;
        Equal(encoded, unicode.Current.AutomationId);
        Equal(null, Lookup("row-key/before", unicode));
        Equal(null, Lookup("row-key/%62efore"));
        Equal(null, Lookup("row-key/"));
        Equal(null, Lookup("row-key/%"));
        Equal("row/2", Lookup("row/2", unicode)!.Current.AutomationId);
        Equal("row-key/%EF%BF%BD", Lookup("row-key/%EF%BF%BD", unicode)!.Current.AutomationId);
    }

    private sealed record SearchRow(string? Key, int Rank);
}
