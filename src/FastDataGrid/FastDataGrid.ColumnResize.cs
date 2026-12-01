using System.Windows;
using System.Windows.Input;

namespace FastDataGrid;

public sealed partial class FastDataGrid
{
    private const double ResizeGripWidth = 5;
    private const double MinimumDragWidth = 24;
    private ColumnResize? columnResize;

    public static readonly DependencyProperty CanUserResizeColumnsProperty = DependencyProperty.Register(
        nameof(CanUserResizeColumns), typeof(bool), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(true, (sender, _) =>
        {
            var grid = (FastDataGrid)sender;
            if (!grid.CanUserResizeColumns) grid.EndColumnResize();
            if (grid.IsMouseOver) Mouse.UpdateCursor();
        }));

    public bool CanUserResizeColumns
    {
        get => (bool)GetValue(CanUserResizeColumnsProperty);
        set => SetValue(CanUserResizeColumnsProperty, value);
    }

    internal int HitColumnResizeGrip(Point position)
    {
        if (!CanUserResizeColumns || !IsEnabled || position.X <= 0 || position.X >= surface.ViewportWidth ||
            position.Y < 0 || position.Y >= Math.Min(GridSurface.HeaderHeight, surface.ActualHeight)) return -1;
        var x = position.X + HorizontalOffset;
        if (x == Layout.Extent) return Columns.Count - 1;
        var column = Layout.Hit(x);
        if (column < 0) return -1;
        // At the exact edge layout resolves to the column on the right.
        if (x == Layout.Start(column)) return column - 1;
        var end = Layout.Start(column + 1);
        var grip = Math.Min(ResizeGripWidth, Columns[column].Width / 2);
        return end - HorizontalOffset <= surface.ViewportWidth && end - x <= grip ? column : -1;
    }

    private bool TryBeginColumnResize(Point position)
    {
        var index = HitColumnResizeGrip(position);
        if (index < 0) return false;
        var column = Columns[index];
        var resize = new ColumnResize(column, position.X, column.Width);
        if (CaptureMouse() && IsMouseCaptured && CanUserResizeColumns && IsEnabled &&
            index < Columns.Count && Columns[index] == column)
            columnResize = resize;
        else if (IsMouseCaptured)
            ReleaseMouseCapture();
        return true;
    }

    protected override void OnQueryCursor(QueryCursorEventArgs e)
    {
        base.OnQueryCursor(e);
        if (e.Handled || (columnResize is null && HitColumnResizeGrip(e.GetPosition(surface)) < 0)) return;
        e.Cursor = Cursors.SizeWE;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (columnResize is not { } resize) return;
        if (e.LeftButton == MouseButtonState.Pressed)
            ResizeColumn(resize, e.GetPosition(surface).X);
        else
            EndColumnResize();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (columnResize is not { } resize) return;
        try { ResizeColumn(resize, e.GetPosition(surface).X); }
        finally { EndColumnResize(); }
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!IsMouseCaptured) columnResize = null;
    }

    private static void ResizeColumn(ColumnResize resize, double x) =>
        resize.Column.Width = Math.Clamp(resize.Width + (x - resize.X),
            Math.Min(MinimumDragWidth, resize.Width), FastDataGridColumn.MaximumWidth);

    private void EndColumnResize()
    {
        if (columnResize is null) return;
        columnResize = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (IsMouseOver) Mouse.UpdateCursor();
    }

    private sealed record ColumnResize(FastDataGridColumn Column, double X, double Width);
}
