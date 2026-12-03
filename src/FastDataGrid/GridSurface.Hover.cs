using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace FastDataGrid;

internal sealed partial class GridSurface
{
    private readonly DrawingGroup hoverDrawing = new();
    private Point? hoverPosition;
    private (Rect Bounds, Brush Brush)? drawnHover;

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (grid.RowHoverBackground is not null) SetHoverPosition(e.GetPosition(this));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (grid.RowHoverBackground is not null) SetHoverPosition(e.GetPosition(this));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (hoverPosition is not null) SetHoverPosition(null);
    }

    internal void HoverBrushChanged()
    {
        SetHoverPosition(grid.RowHoverBackground is not null && IsMouseOver ? Mouse.GetPosition(this) : null);
        RequestDraw();
    }

    internal void SetHoverPosition(Point? position)
    {
        hoverPosition = position;
        UpdateHoverDrawing();
    }

    private void UpdateHoverDrawing()
    {
        (Rect Bounds, Brush Brush)? next = null;
        if (grid.RowHoverBackground is { } brush && hoverPosition is { } position && IsEnabled && marqueeRows is null)
        {
            var row = HitBodyRow(position);
            if (row >= 0 && !grid.IsRowSelected(row)) next = (RowBounds(row, row + 1), brush);
        }
        if (drawnHover == next) return;
        drawnHover = next;
        // ホバーだけを更新し、文字やアイコンの描画はそのまま使う。
        using var context = hoverDrawing.Open();
        if (next is { } hover) context.DrawRectangle(hover.Brush, null, hover.Bounds);
    }
}
