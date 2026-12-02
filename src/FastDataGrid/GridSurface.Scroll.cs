using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace FastDataGrid;

internal sealed partial class GridSurface
{
    private readonly DrawingGroup retainedCells = new();
    private readonly DrawingGroup retainedHeaders = new();
    private readonly TranslateTransform cellsOffset = new();
    private readonly TranslateTransform headersOffset = new();
    private readonly Dictionary<int, DrawingGroup> visibleRowDrawings = new();
    private IndexRange drawnRows;
    private IndexRange drawnColumns;
    private double drawnHorizontalOffset;
    private double drawnVerticalOffset;
    private bool retainedSceneDirty = true;
    private bool scrollDrawQueued;
    private bool retainScrollDrawing = true;

    internal bool RetainScrollDrawing
    {
        get => retainScrollDrawing;
        set
        {
            if (retainScrollDrawing == value) return;
            retainScrollDrawing = value;
            ClearTextCache();
            RequestDraw();
        }
    }

    private bool UsesRetainedScroll => retainScrollDrawing && !layered && selectionPreview is not { RetainBackground: false };
    internal bool IsScrollDrawingCurrent => !UsesRetainedScroll || !retainedSceneDirty &&
        drawnHorizontalOffset == HorizontalOffset && drawnVerticalOffset == VerticalOffset;
    internal IReadOnlyDictionary<int, DrawingGroup> RetainedRowDrawings => visibleRowDrawings;

    private void RequestScrollDraw()
    {
        if (!UsesRetainedScroll)
        {
            RequestDraw();
            return;
        }
        // Fold input between render passes into one update at the latest requested offsets.
        if (scrollDrawQueued) return;
        scrollDrawQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            scrollDrawQueued = false;
            if (IsLoaded && UsesRetainedScroll && !retainedSceneDirty && previousStyle is { } style)
                UpdateRetainedScene(style);
        }, DispatcherPriority.Render);
    }

    private void UpdateRetainedScene(RenderStyle style)
    {
        var columns = VisibleColumns;
        var rows = VisibleRows;
        var columnOrigin = grid.Layout.Start(columns.Start);
        var columnsChanged = retainedSceneDirty || columns != drawnColumns;
        if (columnsChanged)
        {
            visibleRowDrawings.Clear();
            using var context = retainedHeaders.Open();
            DrawHeaderColumns(context, style, columns, columnOrigin);
        }
        if (columnsChanged || rows != drawnRows)
        {
            if (IsLoaded) grid.ObserveRows(rows);
            // Keep drawings for overlapping rows. Evict departing rows to bound the cache by the viewport.
            if (!columnsChanged)
            {
                for (var row = drawnRows.Start; row < Math.Min(drawnRows.End, rows.Start); row++)
                    visibleRowDrawings.Remove(row);
                for (var row = Math.Max(drawnRows.Start, rows.End); row < drawnRows.End; row++)
                    visibleRowDrawings.Remove(row);
            }
            if (selectionPreview is { } preview) preview.BodyDraws++;
            using var context = retainedCells.Open();
            if (columns.Start != columns.End)
                for (var row = rows.Start; row < rows.End; row++)
                {
                    if (!visibleRowDrawings.TryGetValue(row, out var drawing))
                    {
                        drawing = new DrawingGroup();
                        using (var target = drawing.Open())
                            DrawRow(target, style, columns, row, columnOrigin, 0);
                        visibleRowDrawings.Add(row, drawing);
                    }
                    context.PushTransform(new TranslateTransform(0, (row - rows.Start) * grid.RowHeight));
                    context.DrawDrawing(drawing);
                    context.Pop();
                }
        }
        // When the visible ranges stay the same, translation is enough to move cell and header content.
        cellsOffset.X = headersOffset.X = columnOrigin - HorizontalOffset;
        cellsOffset.Y = HeaderHeight + rows.Start * grid.RowHeight - VerticalOffset;
        UpdateSelectionDrawing();
        drawnRows = rows;
        drawnColumns = columns;
        drawnHorizontalOffset = HorizontalOffset;
        drawnVerticalOffset = VerticalOffset;
        retainedSceneDirty = false;
    }

    private void DrawRetainedScene(DrawingContext context, RenderStyle style)
    {
        var region = new Rect(0, HeaderHeight, ViewportWidth, ViewportHeight);
        context.DrawRectangle(style.Palette.Background, null, region);
        context.PushClip(new RectangleGeometry(region));
        context.DrawDrawing(selectionDrawing);
        context.DrawDrawing(retainedCells);
        context.DrawDrawing(marqueeDrawing);
        context.Pop();
        context.DrawRectangle(style.Palette.Header, null, new Rect(0, 0, ViewportWidth, HeaderHeight));
        context.DrawDrawing(retainedHeaders);
        context.DrawRectangle(style.Palette.Separator, null, new Rect(0, HeaderHeight - 1, ViewportWidth, 1));
        context.DrawDrawing(columnDropIndicator);
    }
}
