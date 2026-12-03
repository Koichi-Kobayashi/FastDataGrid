using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FastDataGrid.Demo;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private static async Task DetailColumnRenderingTests()
    {
        var icon = new DrawingImage(new GeometryDrawing(Brushes.Lime, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        icon.Freeze();
        var name = new FastDataGridTextColumn { Width = 120, LeadingImageSelector = _ => icon, LeadingImageSize = 20 };
        var size = new FastDataGridTextColumn { Width = 110 };
        var grid = new FastDataGrid { RowHeight = 32, ItemsSource = Enumerable.Repeat("", 30).ToArray() };
        grid.Columns.Add(name);
        grid.Columns.Add(size);
        grid.Background = Brushes.White;
        grid.HeaderBackground = Brushes.White;
        grid.HorizontalGridLinesBrush = Brushes.Red;
        grid.VerticalGridLinesBrush = Brushes.Blue;
        grid.ShowHeaderColumnSeparators = false;
        var surface = grid.Surface;
        var counters = surface.EnableSelectionPreview(retainBackground: true);
        var window = new Window { Width = 360, Height = 280, Content = grid, ShowInTaskbar = false };
        try
        {
            await Paint(window.Show);
            Equal(new Rect(28, GridSurface.HeaderHeight, 92, grid.RowHeight), grid.GetVisibleCellTextBounds(0, 0));
            Equal(0xFF00FF00u, Pixel(Capture(surface), 14, 48));
            await Paint(() => grid.RowHoverBackground = Brushes.LightGray);
            var bodyDraws = counters.BodyDraws;
            await Paint(() => surface.SetHoverPosition(new Point(80, 48)));
            Equal(0xFFD3D3D3u, Pixel(Capture(surface), 255, 48));
            await Paint(() => surface.SetHoverPosition(new Point(80, 80)));
            var hoverPixels = Capture(surface);
            Equal(0xFFFFFFFFu, Pixel(hoverPixels, 255, 48));
            Equal(0xFFD3D3D3u, Pixel(hoverPixels, 255, 80));
            Equal(bodyDraws, counters.BodyDraws);
            await Paint(() => grid.SelectedIndex = 1);
            Equal(false, Pixel(Capture(surface), 255, 80) == 0xFFD3D3D3u);
            await Paint(() => grid.SelectedIndex = -1);
            Equal(0xFFD3D3D3u, Pixel(Capture(surface), 255, 80));
            await Paint(() => grid.ScrollToOffsets(0, 16));
            Equal(0xFFFFFFFFu, Pixel(Capture(surface), 255, 68));
            Equal(0xFFD3D3D3u, Pixel(Capture(surface), 255, 100));
            await Paint(() => surface.SetHoverPosition(new Point(80, 12)));
            Equal(0xFFFFFFFFu, Pixel(Capture(surface), 255, 80));
            await Paint(() =>
            {
                surface.SetHoverPosition(null);
                grid.ScrollToOffsets(0, 0);
            });
            foreach (var visibility in new[] { DataGridGridLinesVisibility.None, DataGridGridLinesVisibility.Horizontal,
                DataGridGridLinesVisibility.Vertical, DataGridGridLinesVisibility.All })
            {
                await Paint(() =>
                {
                    grid.GridLinesVisibility = visibility;
                    grid.ShowHeaderColumnSeparators = visibility is DataGridGridLinesVisibility.Vertical or DataGridGridLinesVisibility.All;
                });
                var pixels = Capture(surface);
                Equal(visibility is DataGridGridLinesVisibility.Horizontal or DataGridGridLinesVisibility.All
                    ? 0xFFFF0000u : 0xFFFFFFFFu, Pixel(pixels, 52, 63.5));
                Equal(visibility is DataGridGridLinesVisibility.Horizontal or DataGridGridLinesVisibility.All
                    ? 0xFFFF0000u : 0xFFFFFFFFu, Pixel(pixels, surface.ViewportWidth - 1.5, 63.5));
                Equal(visibility is DataGridGridLinesVisibility.Vertical or DataGridGridLinesVisibility.All
                    ? 0xFF0000FFu : 0xFFFFFFFFu, Pixel(pixels, 119.5, 44));
                var headerLines = visibility is DataGridGridLinesVisibility.Vertical or DataGridGridLinesVisibility.All;
                Equal(headerLines ? 0xFF0000FFu : 0xFFFFFFFFu, Pixel(pixels, 119.5, 0.5));
                Equal(headerLines ? 0xFF0000FFu : 0xFFFFFFFFu, Pixel(pixels, 119.5, 12));
                Equal(headerLines ? 0xFF0000FFu : Pixel(pixels, 118, GridSurface.HeaderHeight - 0.5),
                    Pixel(pixels, 119.5, GridSurface.HeaderHeight - 0.5));
            }
            await Paint(() => grid.ScrollToOffsets(0, 4.25));
            Equal(0xFFFF0000u, Pixel(Capture(surface), 52, 59.5));

            var draws = counters.BodyDraws;
            var requests = new List<ListSortDirection>();
            grid.Sorting += (_, e) =>
            {
                requests.Add(e.Direction);
                grid.SetSortIndicator(e.Column, e.Direction);
                e.Handled = true;
            };
            Equal(true, await grid.SortHeaderAsync(1));
            var ascending = Capture(surface);
            Equal(true, await grid.SortHeaderAsync(1));
            var descending = Capture(surface);
            Equal(false, ascending.SequenceEqual(descending));
            Equal(true, requests.SequenceEqual([ListSortDirection.Ascending, ListSortDirection.Descending]));
            Equal(draws, counters.BodyDraws);
            Equal(null, grid.SortColumn);
            await Paint(() => grid.Columns.Move(1, 0));
            Equal(ListSortDirection.Descending, grid.HeaderSortDirection(size));
            Equal(new Rect(138, GridSurface.HeaderHeight, 92, 27.75), grid.GetVisibleCellTextBounds(0, 1));
            grid.SetSelectedRows([4, 0, 4], primaryRow: 4);
            Equal(2, grid.SelectedItems.Count);
            Equal(4, grid.SelectedIndex);
        }
        finally { window.Close(); }

        uint Pixel(byte[] pixels, double x, double y)
        {
            var dpi = VisualTreeHelper.GetDpi(surface);
            var stride = (int)Math.Ceiling(surface.ActualWidth * dpi.DpiScaleX) * 4;
            return BitConverter.ToUInt32(pixels, (int)(y * dpi.DpiScaleY) * stride + (int)(x * dpi.DpiScaleX) * 4);
        }
    }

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
