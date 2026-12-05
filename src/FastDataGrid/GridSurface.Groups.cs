using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FastDataGrid;

internal sealed partial class GridSurface
{
    private readonly DrawingGroup retainedGroups = new();
    private Dictionary<(string Text, bool IsTitle), double>? groupTextWidths;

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
        GroupSelectionRect(grid.RowGroups!.Headers[group], GroupHeaderRect(group), GetStyle()).Contains(point);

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

    private static double GroupTitleStart(FastDataGridGroupHeader header) => 23 + header.Depth * 14d;

    private Rect GroupSelectionRect(FastDataGridGroupHeader header, Rect row, RenderStyle style)
    {
        if (header.SelectionLabel is not { Length: > 0 } label ||
            grid.SelectionMode != DataGridSelectionMode.Extended || row.Height <= 4) return Rect.Empty;
        var titleStart = GroupTitleStart(header);
        double width = GroupTextWidth(label, style, isTitle: false) + 18;
        double lastStart = row.Right - width - 8;
        if (lastStart <= titleStart + 16) return Rect.Empty;
        // 見出しの表示幅でボタンの位置を決め、幅が足りないときは見出しを省略表示する。
        double start = Math.Min(titleStart + GroupTextWidth(header.Title, style, isTitle: true) + 16, lastStart);
        return new Rect(start, row.Y + 2, width, row.Height - 4);
    }

    private double GroupTextWidth(string text, RenderStyle style, bool isTitle)
    {
        var key = (text, isTitle);
        var widths = groupTextWidths ??= new();
        if (widths.TryGetValue(key, out var width)) return width;
        var formatted = new FormattedText(text, style.Culture, style.Direction, TextTypeface(style, isTitle),
            style.Size, style.Foreground, null, style.FormattingMode, style.PixelsPerDip) { MaxLineCount = 1 };
        width = Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
        if (widths.Count >= 256) widths.Clear();
        widths.Add(key, width);
        return width;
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
            var titleStart = GroupTitleStart(header);
            var inset = titleStart - 15;
            if (inset >= rect.Width) continue;
            DrawText(context, header.IsExpanded ? "▾" : "▸", inset, rect.Y, 15, rect.Height, style, false);
            var textEnd = rect.Right;
            var button = GroupSelectionRect(header, rect, style);
            if (!button.IsEmpty)
            {
                textEnd = button.Left;
                context.DrawRoundedRectangle(style.Separator, null, button, 3, 3);
                DrawText(context, header.SelectionLabel!, button.X, button.Y, button.Width, button.Height, style, false);
            }
            if (titleStart < textEnd)
                DrawText(context, header.Title, titleStart, rect.Y, textEnd - titleStart, rect.Height, style, true);
            if (index == grid.FocusedGroup)
                DrawFocusOutline(context, rect);
        }
    }
}
