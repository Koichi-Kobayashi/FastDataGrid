using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FastDataGrid.Demo;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private static async Task AppearanceBrushTests()
    {
        var grid = new FastDataGrid { ItemsSource = new[] { "", "", "", "", "" } };
        grid.Columns.Add(new FastDataGridTextColumn { Width = 120 });
        var surface = grid.Surface;
        var counters = surface.EnableSelectionPreview(retainBackground: true);
        var window = new Window { Width = 360, Height = 280, Content = grid, ShowInTaskbar = false };
        GridPalette.SetPalette(grid, GridPalette.Dark);
        grid.SetResourceReference(FastDataGrid.BackgroundProperty, "body");
        grid.SetResourceReference(FastDataGrid.HeaderBackgroundProperty, "header");
        grid.SetResourceReference(FastDataGrid.SeparatorBrushProperty, "divider");
        grid.SetResourceReference(FastDataGrid.SelectionBackgroundProperty, "selection");
        grid.SetResourceReference(FastDataGrid.FocusBorderBrushProperty, "outline");
        grid.SetResourceReference(FastDataGrid.MarqueeBackgroundProperty, "marquee");
        try
        {
            await Paint(window.Show);
            var pixels = Capture(surface);
            Equal(0xFF141D2Au, Pixel(pixels, 85, 96));
            await Paint(() =>
            {
                window.Resources["body"] = Brushes.White;
                window.Resources["header"] = Brushes.LightGray;
                window.Resources["divider"] = Brushes.Black;
                window.Resources["selection"] = Brushes.Red;
                window.Resources["outline"] = Brushes.Green;
                window.Resources["marquee"] = Brushes.Yellow;
            });
            pixels = Capture(surface);
            Equal(0xFFFFFFFFu, Pixel(pixels, 85, 96));
            Equal(0xFFD3D3D3u, Pixel(pixels, 85, 10));
            Equal(0xFF000000u, Pixel(pixels, 85, GridSurface.HeaderHeight - 0.5));

            var draws = counters.BodyDraws;
            var formats = counters.TextFormats;
            await Paint(() =>
            {
                grid.Focus();
                grid.SelectedIndex = 0;
            });
            Equal(true, grid.IsKeyboardFocused);
            pixels = Capture(surface);
            Equal(0xFFFF0000u, Pixel(pixels, 85, 45));
            Equal(0xFF008000u, Pixel(pixels, 0.4, 45));
            await Paint(() => surface.ShowMarquee(new(160, 96, 90, 50), new(1, 2), append: false));
            pixels = Capture(surface);
            Equal(0xFFFF0000u, Pixel(pixels, 85, 72));
            Equal(0xFFFFFF00u, Pixel(pixels, 200, 112));
            await Paint(() =>
            {
                window.Resources["selection"] = Brushes.Blue;
                window.Resources["outline"] = Brushes.Purple;
                window.Resources["marquee"] = Brushes.Cyan;
            });
            pixels = Capture(surface);
            Equal(0xFF0000FFu, Pixel(pixels, 85, 72));
            Equal(0xFF00FFFFu, Pixel(pixels, 200, 112));
            await Paint(surface.ClearMarquee);
            pixels = Capture(surface);
            Equal(0xFF800080u, Pixel(pixels, 0.4, 45));
            Equal(0xFF0000FFu, Pixel(pixels, 85, 45));
            Equal(draws, counters.BodyDraws);
            Equal(formats, counters.TextFormats);
        }
        finally { window.Close(); }

        uint Pixel(byte[] pixels, double x, double y)
        {
            var dpi = VisualTreeHelper.GetDpi(surface);
            var stride = (int)Math.Ceiling(surface.ActualWidth * dpi.DpiScaleX) * 4;
            return BitConverter.ToUInt32(pixels, (int)(y * dpi.DpiScaleY) * stride + (int)(x * dpi.DpiScaleX) * 4);
        }
    }

    private static async Task ColumnSelectionHighlightTests()
    {
        var grid = new FastDataGrid { ItemsSource = new[] { "a", "b", "c" } };
        var icon = new FastDataGridImageColumn { Width = 48, ShowSelectionHighlight = true };
        var name = new FastDataGridTextColumn { Width = 110, ShowSelectionHighlight = true };
        var details = new FastDataGridTextColumn { Width = 120 };
        grid.Columns.Add(icon);
        grid.Columns.Add(name);
        grid.Columns.Add(details);
        grid.Columns.Add(new FastDataGridTextColumn { Width = 360 });
        var surface = grid.Surface;
        var counters = surface.EnableSelectionPreview(retainBackground: true);
        var window = new Window { Width = 360, Height = 280, Content = grid, ShowInTaskbar = false };
        try
        {
            await Paint(window.Show);
            var background = Pixel(Capture(surface), 22, 0);
            var draws = counters.BodyDraws;
            var formats = counters.TextFormats;
            await Paint(() => grid.SelectedIndex = 0);
            var pixels = Capture(surface);
            var selected = Pixel(pixels, 22, 0);
            Equal(false, background == selected);
            Equal(selected, Pixel(pixels, 195, 0));
            await Paint(() => grid.HighlightSelectionByColumn = true);
            pixels = Capture(surface);
            Equal(selected, Pixel(pixels, 22, 0));
            Equal(selected, Pixel(pixels, 95, 0));
            Equal(background, Pixel(pixels, 195, 0));
            await Paint(() => name.ShowSelectionHighlight = false);
            Equal(background, Pixel(Capture(surface), 95, 0));
            await Paint(() => name.ShowSelectionHighlight = true);
            Equal(draws, counters.BodyDraws);
            Equal(formats, counters.TextFormats);

            await Paint(() => grid.Columns.Move(1, 2));
            pixels = Capture(surface);
            Equal(selected, Pixel(pixels, 22, 0));
            Equal(background, Pixel(pixels, 95, 0));
            Equal(selected, Pixel(pixels, 195, 0));
            await Paint(() => grid.ScrollToOffsets(70, 0));
            pixels = Capture(surface);
            Equal(background, Pixel(pixels, 25, 0));
            Equal(selected, Pixel(pixels, 130, 0));
            Equal(background, Pixel(pixels, 225, 0));
            await Paint(() => name.Width = 150);
            Equal(selected, Pixel(Capture(surface), 225, 0));

            draws = counters.BodyDraws;
            formats = counters.TextFormats;
            await Paint(() => surface.ShowMarquee(new(270, 61, 30, 30), new(1, 2), append: false));
            pixels = Capture(surface);
            Equal(background, Pixel(pixels, 130, 0));
            Equal(selected, Pixel(pixels, 130, 1));
            Equal(background, Pixel(pixels, 25, 1));
            Equal(0, grid.SelectedIndex);
            await Paint(() =>
            {
                surface.ClearMarquee();
                grid.ApplyMarqueeSelection(new(1, 2), append: false, towardsStart: false);
            });
            Equal(selected, Pixel(Capture(surface), 130, 1));
            Equal(1, grid.SelectedIndex);
            Equal(draws, counters.BodyDraws);
            Equal(formats, counters.TextFormats);
        }
        finally { window.Close(); }

        uint Pixel(byte[] pixels, double x, int row)
        {
            var dpi = VisualTreeHelper.GetDpi(surface);
            var stride = (int)Math.Ceiling(surface.ActualWidth * dpi.DpiScaleX) * 4;
            var y = (int)((GridSurface.HeaderHeight + row * grid.RowHeight + 4) * dpi.DpiScaleY);
            return BitConverter.ToUInt32(pixels, y * stride + (int)(x * dpi.DpiScaleX) * 4);
        }
    }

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
            Equal(true, grid.IsBodyPoint(new(270, 39)));
            Equal(null, grid.HitTestCell(new(270, 39)));
            Equal(false, grid.IsBodyPoint(new(270, 12)));
            Equal(false, grid.IsBodyPoint(new(surface.ViewportWidth, 39)));
            Equal(new Rect(120, GridSurface.HeaderHeight, 120, grid.RowHeight), grid.GetVisibleCellBounds(0, 1));
            Equal(Rect.Empty, grid.GetVisibleCellBounds(total - 1, 0));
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
            Equal(false, grid.IsRowSelected(0));
            Equal(true, grid.IsRowSelected(total - 2));
            Equal(false, grid.IsRowSelected(total - 1));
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
            Equal(false, grid.IsRowSelected(0));
            Equal(true, grid.IsRowSelected(1));
            Equal(2, grid.SelectedIndex);
            grid.ApplyMarqueeSelection(new(1, 2), append: false, towardsStart: true);
            Equal("b", grid.SelectedItem);
        }
        finally { window.Close(); }
    }
}
