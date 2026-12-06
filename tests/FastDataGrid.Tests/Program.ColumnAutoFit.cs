using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private static async Task ColumnAutoFit()
    {
        var reads = 0;
        var rows = Enumerable.Repeat("short", 150).ToArray();
        rows[120] = new string('W', 32);
        var grid = new FastDataGrid { ItemsSource = rows, RowHeight = 28 };
        var text = new FastDataGridTextColumn
        {
            Header = "Name", Width = 200,
            ValueSelector = item => { reads++; return item; }
        };
        var image = new DrawingImage(new GeometryDrawing(Brushes.Black, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        var icon = new FastDataGridImageColumn { Width = 80, ValueSelector = _ => image };
        grid.Columns.Add(text);
        grid.Columns.Add(icon);
        var window = new Window { Content = grid, Width = 650, Height = 240, ShowInTaskbar = false };

        Point Grip(int column) => new(grid.Layout.Start(column + 1) - grid.HorizontalOffset - 1, 10);

        try
        {
            await Paint(window.Show);
            grid.SelectedIndex = 0;
            Equal(false, grid.HandleColumnResizeGrip(new Point(100, 10), 2));
            Equal(200d, text.Width);

            grid.CanUserResizeColumns = false;
            Equal(false, grid.HandleColumnResizeGrip(Grip(0), 2));
            Equal(200d, text.Width);
            grid.CanUserResizeColumns = true;

            var visible = grid.Surface.VisibleRows;
            reads = 0;
            Equal(true, grid.HandleColumnResizeGrip(Grip(0), 2));
            Equal(visible.End - visible.Start, reads);
            Equal(false, grid.IsMouseCaptured);
            Equal<ListSortDirection?>(null, grid.SortDirection);
            Equal(0, grid.SelectedIndex);
            Equal(80d, icon.Width);
            var shortWidth = text.Width;
            Equal(true, shortWidth is > 24 and < 200);

            grid.SetSortIndicator(text, ListSortDirection.Ascending);
            Equal(true, grid.HandleColumnResizeGrip(Grip(0), 2));
            Equal(true, text.Width > shortWidth);
            grid.SetSortIndicator(null, null);

            await Paint(() => grid.ScrollIntoView(120, 0));
            Equal(true, grid.HandleColumnResizeGrip(Grip(0), 2));
            var longWidth = text.Width;
            Equal(true, longWidth > shortWidth * 2);
            text.LeadingImageSelector = _ => image;
            Equal(true, grid.HandleColumnResizeGrip(Grip(0), 2));
            Equal(longWidth + text.LeadingImageSize + 8, text.Width);

            Equal(true, grid.HandleColumnResizeGrip(Grip(1), 2));
            Equal(26d, icon.Width);

            await Paint(() => grid.ItemsSource = Array.Empty<string>());
            Equal(true, grid.HandleColumnResizeGrip(Grip(0), 2));
            Equal(true, text.Width > 24 && text.Width < longWidth);
            Equal(true, grid.HandleColumnResizeGrip(Grip(1), 2));
            Equal(24d, icon.Width);
        }
        finally { window.Close(); }
    }
}
