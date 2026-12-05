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
        // 次の描画までに届いた入力をまとめ、最後に要求されたスクロール位置で一度だけ更新する。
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
            // 重なっている行の描画を再利用し、表示範囲を外れた行を破棄してキャッシュの規模を抑える。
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
                    context.PushTransform(new TranslateTransform(0, grid.RowTop(row) - grid.RowTop(rows.Start)));
                    context.DrawDrawing(drawing);
                    context.Pop();
                }
        }
        // 可視範囲が変わらない間は、セルとヘッダーの描画を平行移動するだけで位置を更新できる。
        cellsOffset.X = headersOffset.X = columnOrigin - HorizontalOffset;
        cellsOffset.Y = HeaderHeight + grid.RowTop(rows.Start) - VerticalOffset;
        if (grid.RowGroups is not null || retainedGroups.Children.Count != 0)
        {
            using var context = retainedGroups.Open();
            DrawGroupHeaders(context, style);
        }
        UpdateGridLines(style);
        if (grid.RowHoverBackground is not null) UpdateHoverDrawing();
        UpdateSelectionDrawing();
        drawnRows = rows;
        drawnColumns = columns;
        drawnHorizontalOffset = HorizontalOffset;
        drawnVerticalOffset = VerticalOffset;
        retainedSceneDirty = false;
    }

    internal void HeaderAppearanceChanged()
    {
        if (!UsesRetainedScroll || !IsScrollDrawingCurrent || previousStyle is not { } style)
        {
            RequestDraw();
            return;
        }
        // 外部ソートの矢印は一覧の更新を待たず、保持済みのヘッダーだけを差し替える。
        using var context = retainedHeaders.Open();
        DrawHeaderColumns(context, style, drawnColumns, grid.Layout.Start(drawnColumns.Start));
    }

    private void DrawRetainedScene(DrawingContext context, RenderStyle style)
    {
        var region = new Rect(0, HeaderHeight, ViewportWidth, ViewportHeight);
        context.DrawRectangle(style.Background, null, region);
        context.PushClip(new RectangleGeometry(region));
        if (grid.RowHoverBackground is not null) context.DrawDrawing(hoverDrawing);
        context.DrawDrawing(selectionDrawing);
        context.DrawDrawing(retainedCells);
        if (gridLinesDrawing is { } lines) context.DrawDrawing(lines);
        context.DrawDrawing(retainedGroups);
        context.DrawDrawing(marqueeDrawing);
        context.Pop();
        context.DrawRectangle(style.Header, null, new Rect(0, 0, ViewportWidth, HeaderHeight));
        context.DrawRectangle(style.Separator, null, new Rect(0, HeaderHeight - 1, ViewportWidth, 1));
        context.DrawDrawing(retainedHeaders);
        context.DrawDrawing(columnDropIndicator);
    }
}
