using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using FastDataGrid.Demo;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private static async Task MarqueeSelectionTests()
    {
        const int total = 1_000_000;
        var items = new VirtualRows();
        var grid = new FastDataGrid { ItemsSource = items };
        var name = new FastDataGridTextColumn { AutomationId = "name", Width = 120 };
        var details = new FastDataGridTextColumn { AutomationId = "details", Width = 120, CanStartMarqueeSelection = true };
        grid.Columns.Add(name);
        grid.Columns.Add(details);
        var window = new Window { Width = 380, Height = 310, Content = grid, ShowInTaskbar = false };
        try
        {
            await Paint(window.Show);
            var surface = grid.Surface;
            Equal(false, grid.IsMarqueeStart(new(140, 39), 0));
            grid.CanUserMarqueeSelect = true;
            Equal(false, grid.IsMarqueeStart(new(30, 39), 0));
            Equal(true, grid.IsMarqueeStart(new(140, 39), 0));
            Equal(true, grid.IsMarqueeStart(new(270, 39), 0));
            Equal(false, grid.IsMarqueeStart(new(140, 12), -1));
            Equal(false, grid.IsMarqueeStart(new(surface.ViewportWidth, 39), -1));
            grid.Columns.Move(1, 0);
            Equal(true, grid.IsMarqueeStart(new(30, 39), 0));
            Equal(false, grid.IsMarqueeStart(new(140, 39), 0));
            grid.SelectionMode = DataGridSelectionMode.Single;
            Equal(false, grid.IsMarqueeStart(new(30, 39), 0));
            grid.SelectionMode = DataGridSelectionMode.Extended;

            Equal(new IndexRange(0, 1), FastDataGrid.GetMarqueeRows(total, 28, 2, 28));
            Equal(new IndexRange(1, 2), FastDataGrid.GetMarqueeRows(total, 28, 28, 28));
            Equal(new IndexRange(total, total), FastDataGrid.GetMarqueeRows(total, 28, total * 28d, total * 28d + 10));
            var upperEdge = new Point(160, GridSurface.HeaderHeight + 2);
            var lowerEdge = new Point(160, GridSurface.HeaderHeight + surface.ViewportHeight - 2);
            grid.ScrollMarqueeAt(upperEdge);
            Equal(0d, grid.VerticalOffset);
            grid.ScrollMarqueeAt(lowerEdge);
            Equal(28d, grid.VerticalOffset);
            grid.ScrollMarqueeAt(lowerEdge);
            Equal(56d, grid.VerticalOffset);
            grid.ScrollMarqueeAt(upperEdge);
            Equal(28d, grid.VerticalOffset);
            await Paint(() => grid.ScrollToOffsets(0, 0));

            await Paint(() => grid.SelectedIndex = 0);
            var drawings = surface.RetainedRowDrawings.ToDictionary();
            var baseline = Capture(surface);
            var visualCount = Comparison.VisualCount(grid);
            var reads = items.Reads;
            await Paint(() => surface.ShowMarquee(new(140, 48, 142, 82), new(1, total - 1), append: false));
            Equal(false, baseline.SequenceEqual(Capture(surface)));
            Equal(1, grid.SelectedItems.Count);
            Equal(0, grid.SelectedIndex);
            Equal(visualCount, Comparison.VisualCount(grid));
            foreach (var pair in drawings)
                Equal(pair.Value, surface.RetainedRowDrawings[pair.Key]);
            await Paint(surface.ClearMarquee);
            Equal(true, baseline.SequenceEqual(Capture(surface)));

            await Paint(() => grid.ApplyMarqueeSelection(new(1, total - 1), append: false, towardsStart: false));
            Equal(total - 2, grid.SelectedItems.Count);
            Equal(total - 2, grid.SelectedIndex);
            Equal(true, items.Reads - reads < 100);
            grid.ApplyMarqueeSelection(new(0, 3), append: true, towardsStart: true);
            Equal(total - 1, grid.SelectedItems.Count);
            Equal(0, grid.SelectedIndex);

            grid.ItemsSource = new[] { "e", "a", "d", "b", "c" };
            Equal(true, await grid.SortAsync(details, ListSortDirection.Ascending));
            grid.SelectedIndex = 4;
            grid.ApplyMarqueeSelection(new(1, 3), append: true, towardsStart: false);
            Equal(true, grid.SelectedItems.SequenceEqual(new[] { "b", "c", "e" }));
            Equal(2, grid.SelectedIndex);
            grid.ApplyMarqueeSelection(new(1, 2), append: false, towardsStart: true);
            Equal("b", grid.SelectedItem);
        }
        finally { window.Close(); }
    }
}
