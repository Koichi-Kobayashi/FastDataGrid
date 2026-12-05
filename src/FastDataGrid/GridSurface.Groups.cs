using System.Windows;
using System.Windows.Media;

namespace FastDataGrid;

internal sealed partial class GridSurface
{
    private readonly DrawingGroup retainedGroups = new();

    internal IndexRange RowsInArea(double top, double bottom)
    {
        if (grid.RowGroups is not { } groups)
            return IndexRange.Rows(grid.RowCount, top, bottom - top, grid.RowHeight);
        var start = SlotAt(top);
        var end = bottom > top ? (long)Math.Ceiling(bottom / grid.RowHeight) : start;
        return groups.Rows(start, end);
    }

    internal IndexRange MarqueeRows(double top, double bottom)
    {
        if (grid.RowGroups is not { } groups)
            return FastDataGrid.GetMarqueeRows(grid.RowCount, grid.RowHeight, top, bottom);
        if (bottom > top) return RowsInArea(top, bottom);
        var slot = SlotAt(top);
        return groups.Rows(slot, slot + 1);
    }

    internal IndexRange VisibleGroups => grid.RowGroups is { } groups && ViewportHeight > 0
        ? groups.Headings(SlotAt(VerticalOffset), (long)Math.Ceiling((VerticalOffset + ViewportHeight) / grid.RowHeight))
        : default;

    internal int HitGroupHeader(Point point) => grid.RowGroups is { } groups && IsBodyPoint(point)
        ? groups.HeaderAt(SlotAt(point.Y - HeaderHeight + VerticalOffset)) : -1;

    internal bool HitGroupSelection(int group, Point point) =>
        grid.RowGroups!.Headers[group].SelectionLabel is not null && GroupSelectionRect(group).Contains(point);

    internal void RevealGroupHeader(int group)
    {
        var offset = grid.RowGroups!.HeaderSlot(group) * grid.RowHeight;
        SetVerticalOffset(offset < VerticalOffset ? offset :
            Math.Max(VerticalOffset, offset + grid.RowHeight - ViewportHeight));
    }

    internal Rect GroupHeaderBounds(int group)
    {
        var bounds = Rect.Intersect(GroupHeaderRect(group), new Rect(0, HeaderHeight, ViewportWidth, ViewportHeight));
        return bounds.IsEmpty || PresentationSource.FromVisual(this) is null ? Rect.Empty :
            new Rect(PointToScreen(bounds.TopLeft), PointToScreen(bounds.BottomRight));
    }

    private long SlotAt(double offset) => (long)Math.Floor(offset / grid.RowHeight);

    private Rect GroupHeaderRect(int index) => new(0,
        HeaderHeight + grid.RowGroups!.HeaderSlot(index) * grid.RowHeight - VerticalOffset,
        ViewportWidth, grid.RowHeight);

    private Rect GroupSelectionRect(int index)
    {
        var rect = GroupHeaderRect(index);
        double width = Math.Min(96, Math.Max(0, rect.Width - 32));
        return new Rect(rect.Right - width - 4, rect.Y + 2, width, Math.Max(0, rect.Height - 4));
    }

    private void DrawGroupHeaders(DrawingContext context, RenderStyle style)
    {
        var visible = VisibleGroups;
        if (grid.RowGroups is not { } groups || ViewportWidth <= 0) return;
        for (int index = visible.Start; index < visible.End; index++)
        {
            var header = groups.Headers[index];
            var rect = GroupHeaderRect(index);
            context.DrawRectangle(style.Background, null, rect);
            context.DrawRectangle(style.Header, null, rect);
            context.DrawRectangle(style.Separator, null, new Rect(0, rect.Bottom - 1, rect.Width, 1));
            var inset = 8 + header.Depth * 14d;
            if (inset >= rect.Width) continue;
            DrawText(context, header.IsExpanded ? "▾" : "▸", inset, rect.Y, 15, rect.Height, style, false);
            var textEnd = rect.Right;
            if (header.SelectionLabel is { } label && grid.SelectionMode == System.Windows.Controls.DataGridSelectionMode.Extended)
            {
                var button = GroupSelectionRect(index);
                if (button.Width > 8)
                {
                    textEnd = button.Left - 4;
                    context.DrawRoundedRectangle(style.Separator, null, button, 3, 3);
                    DrawText(context, label, button.X + 8, button.Y, button.Width - 8, button.Height, style, false);
                }
            }
            if (inset + 15 < textEnd)
                DrawText(context, header.Title, inset + 15, rect.Y, textEnd - inset - 15, rect.Height, style, false);
            if (index == grid.FocusedGroup)
                DrawFocusOutline(context, rect);
        }
    }
}
