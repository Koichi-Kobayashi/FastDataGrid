using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FastDataGrid;

public sealed partial class FastDataGrid
{
    public static readonly DependencyProperty GridLinesVisibilityProperty = DependencyProperty.Register(
        nameof(GridLinesVisibility), typeof(DataGridGridLinesVisibility), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(DataGridGridLinesVisibility.None, PaletteBrushChanged),
        value => Enum.IsDefined((DataGridGridLinesVisibility)value));
    public static readonly DependencyProperty HorizontalGridLinesBrushProperty =
        RegisterBrush(nameof(HorizontalGridLinesBrush), PaletteBrushChanged);
    public static readonly DependencyProperty VerticalGridLinesBrushProperty =
        RegisterBrush(nameof(VerticalGridLinesBrush), PaletteBrushChanged);
    public static readonly DependencyProperty ShowHeaderColumnSeparatorsProperty = DependencyProperty.Register(
        nameof(ShowHeaderColumnSeparators), typeof(bool), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(true, (sender, _) => ((FastDataGrid)sender).surface.HeaderAppearanceChanged()));

    public DataGridGridLinesVisibility GridLinesVisibility
    {
        get => (DataGridGridLinesVisibility)GetValue(GridLinesVisibilityProperty);
        set => SetValue(GridLinesVisibilityProperty, value);
    }
    public Brush? HorizontalGridLinesBrush
    {
        get => (Brush?)GetValue(HorizontalGridLinesBrushProperty);
        set => SetValue(HorizontalGridLinesBrushProperty, value);
    }
    public Brush? VerticalGridLinesBrush
    {
        get => (Brush?)GetValue(VerticalGridLinesBrushProperty);
        set => SetValue(VerticalGridLinesBrushProperty, value);
    }
    public bool ShowHeaderColumnSeparators
    {
        get => (bool)GetValue(ShowHeaderColumnSeparatorsProperty);
        set => SetValue(ShowHeaderColumnSeparatorsProperty, value);
    }
}

internal sealed partial class GridSurface
{
    private DrawingGroup? gridLinesDrawing;

    private void UpdateGridLines(RenderStyle style)
    {
        var visibility = grid.GridLinesVisibility;
        if (visibility == DataGridGridLinesVisibility.None)
        {
            gridLinesDrawing = null;
            return;
        }

        // 罫線は可視範囲だけ別に描き、行の文字や画像の描画を再利用できるようにする。
        using var context = (gridLinesDrawing ??= new()).Open();
        DrawGridLines(context, style, visibility);
    }

    private void DrawGridLines(DrawingContext context, RenderStyle style, DataGridGridLinesVisibility visibility)
    {
        if (visibility == DataGridGridLinesVisibility.None) return;
        var height = Math.Min(ViewportHeight, ExtentHeight - VerticalOffset);
        if (ViewportWidth <= 0 || height <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        if (visibility is DataGridGridLinesVisibility.Horizontal or DataGridGridLinesVisibility.All)
        {
            var brush = grid.HorizontalGridLinesBrush ?? style.Separator;
            var rows = VisibleRows;
            var thickness = 1 / dpi.DpiScaleY;
            for (var row = rows.Start; row < rows.End; row++)
            {
                var edge = HeaderHeight + grid.RowTop(row) + grid.RowHeight - VerticalOffset;
                var y = SnapLineEnd(edge, dpi.DpiScaleY);
                if (y - thickness < HeaderHeight || edge > HeaderHeight + ViewportHeight) continue;
                // 列の右に余白がある場合も、行の境界は一覧の右端まで続ける。
                context.DrawRectangle(brush, null, new Rect(0, y - thickness, ViewportWidth, thickness));
            }
        }
        if (visibility is DataGridGridLinesVisibility.Vertical or DataGridGridLinesVisibility.All)
        {
            var brush = grid.VerticalGridLinesBrush ?? style.Separator;
            var columns = VisibleColumns;
            var thickness = 1 / dpi.DpiScaleX;
            for (var column = columns.Start; column < columns.End; column++)
            {
                var edge = grid.Layout.Start(column + 1) - HorizontalOffset;
                var x = SnapLineEnd(edge, dpi.DpiScaleX);
                if (x - thickness < 0 || edge > ViewportWidth) continue;
                context.DrawRectangle(brush, null, new Rect(x - thickness, HeaderHeight, thickness, height));
            }
        }
    }

    // 小数のスクロール位置でも線が隣接ピクセルに分散しないよう、右端・下端を物理ピクセルに揃える。
    private static double SnapLineEnd(double edge, double scale) => Math.Round(edge * scale) / scale;
}
