using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FastDataGrid;

internal sealed partial class GridSurface : FrameworkElement, IScrollInfo
{
    internal const double HeaderHeight = 32;
    internal const double HorizontalLineSize = 32;
    private const double TextPadding = 8;
    private const double SortIndicatorWidth = 16;
    private const double MinimumSortIndicatorColumnWidth = 28;
    private const double DefaultImageSize = 18;
    private const double ImageHorizontalPadding = 8;
    private const double ImageVerticalPadding = 4;
    private readonly FastDataGrid grid;
    private readonly DrawingVisual header = new();
    private readonly DrawingGroup columnDropIndicator = new();
    private double? columnDropIndicatorX;
    private readonly DrawingVisual body = new();
    private bool layered;
    private RenderStyle? previousStyle;
    private readonly Dictionary<(string Text, double Width, bool Header), TextDrawing> textCache = new();
    private readonly Queue<(string Text, double Width, bool Header)> textCacheOrder = new();
    private bool drawQueued;
    private SelectionPreview? selectionPreview;
    private readonly DrawingGroup selectionDrawing = new();
    private List<(double Left, double Width)>? selectionSpans;
    private (double Offset, double Width)? selectionSpanViewport;
    private readonly DrawingGroup marqueeDrawing = new();
    private IndexRange? marqueeRows;
    private Rect? marqueeBounds;
    private bool marqueeAppend;
    private static readonly SolidColorBrush DefaultSelectionBrush = CreateSelectionBrush();
    private static readonly Pen DefaultFocusPen = CreateFocusPen(SystemColors.HighlightBrush);
    private Pen focusPen = DefaultFocusPen;

    internal GridSurface(FastDataGrid grid)
    {
        this.grid = grid;
        retainedCells.Transform = cellsOffset;
        retainedHeaders.Transform = headersOffset;
        ClipToBounds = true;
    }

    internal bool LayeredDrawing
    {
        get => layered;
        set
        {
            if (layered == value) return;
            layered = value;
            if (value) { AddVisualChild(body); AddVisualChild(header); }
            else { RemoveVisualChild(body); RemoveVisualChild(header); }
            RequestDraw();
        }
    }

    protected override int VisualChildrenCount => layered ? 2 : 0;
    protected override Visual GetVisualChild(int index) => layered switch
    {
        true when index == 0 => body,
        true when index == 1 => header,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    internal IndexRange VisibleRows => RowsInArea(VerticalOffset, VerticalOffset + ViewportHeight);
    internal IndexRange VisibleColumns => grid.Layout.Visible(HorizontalOffset, ViewportWidth);

    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public ScrollViewer? ScrollOwner { get; set; }
    public double ExtentWidth => grid.Layout.Extent;
    public double ExtentHeight => (grid.RowGroups?.SlotCount ?? grid.RowCount) * grid.RowHeight;
    public double ViewportWidth { get; private set; }
    public double ViewportHeight { get; private set; }
    public double HorizontalOffset { get; private set; }
    public double VerticalOffset { get; private set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : Math.Min(720, ExtentWidth);
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : Math.Min(480, ExtentHeight + HeaderHeight);
        SetViewport(new(width, height));
        return new(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        SetViewport(finalSize);
        return finalSize;
    }

    private void SetViewport(Size size)
    {
        var height = Math.Max(0, size.Height - HeaderHeight);
        if (ViewportWidth == size.Width && ViewportHeight == height) return;
        ViewportWidth = size.Width;
        ViewportHeight = height;
        grid.AutomationViewportChanged();
        RefreshMetrics();
    }

    internal void RefreshMetrics()
    {
        SetOffsets(HorizontalOffset, VerticalOffset);
        ScrollOwner?.InvalidateScrollInfo();
        RequestDraw();
    }

    public void SetHorizontalOffset(double offset) => SetOffsets(offset, VerticalOffset);
    public void SetVerticalOffset(double offset) => SetOffsets(HorizontalOffset, offset);

    internal void SetOffsets(double horizontal, double vertical)
    {
        horizontal = Math.Clamp(horizontal, 0, Math.Max(0, ExtentWidth - ViewportWidth));
        vertical = Math.Clamp(vertical, 0, Math.Max(0, ExtentHeight - ViewportHeight));
        if (double.IsNaN(horizontal) || double.IsNaN(vertical)) throw new ArgumentOutOfRangeException();
        if (HorizontalOffset == horizontal && VerticalOffset == vertical) return;
        HorizontalOffset = horizontal;
        VerticalOffset = vertical;
        grid.AutomationViewportChanged();
        RequestScrollDraw();
        ScrollOwner?.InvalidateScrollInfo();
    }

    public void LineUp() => SetVerticalOffset(VerticalOffset - grid.RowHeight);
    public void LineDown() => SetVerticalOffset(VerticalOffset + grid.RowHeight);
    public void LineLeft() => SetHorizontalOffset(HorizontalOffset - HorizontalLineSize);
    public void LineRight() => SetHorizontalOffset(HorizontalOffset + HorizontalLineSize);
    public void MouseWheelUp() => Wheel(-1);
    public void MouseWheelDown() => Wheel(1);
    private void Wheel(int direction)
    {
        var lines = SystemParameters.WheelScrollLines;
        SetVerticalOffset(VerticalOffset + direction * (lines < 0 ? ViewportHeight : lines * grid.RowHeight));
    }
    public void MouseWheelLeft() => SetHorizontalOffset(HorizontalOffset - 96);
    public void MouseWheelRight() => SetHorizontalOffset(HorizontalOffset + 96);
    public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight);
    public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight);
    public void PageLeft() => SetHorizontalOffset(HorizontalOffset - ViewportWidth);
    public void PageRight() => SetHorizontalOffset(HorizontalOffset + ViewportWidth);
    public Rect MakeVisible(Visual visual, Rect rectangle) => visual == this
        ? Rect.Intersect(rectangle, new Rect(RenderSize)) : Rect.Empty;

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        RequestDraw();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsEnabledProperty && hoverPosition is not null) UpdateHoverDrawing();
        if (e.Property == Control.ForegroundProperty || e.Property == Control.FontFamilyProperty ||
            e.Property == Control.FontSizeProperty || e.Property == Control.FontWeightProperty ||
            e.Property == Control.FontStyleProperty || e.Property == Control.FontStretchProperty ||
            e.Property == LanguageProperty || e.Property == FlowDirectionProperty ||
            e.Property == TextOptions.TextFormattingModeProperty)
            RequestDraw();
    }

    internal void RequestDraw()
    {
        retainedSceneDirty = true;
        if (!layered)
        {
            InvalidateVisual();
            return;
        }
        if (drawQueued) return;
        drawQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            drawQueued = false;
            if (layered && IsLoaded) DrawLayers();
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    protected override void OnRender(DrawingContext context)
    {
        if (layered)
        {
            DrawLayers();
            return;
        }
        var style = GetStyle();
        if (UsesRetainedScroll)
        {
            UpdateRetainedScene(style);
            DrawRetainedScene(context, style);
            return;
        }
        DrawBody(context, style);
        DrawHeader(context, style);
    }

    private void DrawLayers()
    {
        var style = GetStyle();
        using (var context = body.RenderOpen()) DrawBody(context, style);
        using (var context = header.RenderOpen()) DrawHeader(context, style);
    }

    private RenderStyle GetStyle()
    {
        var palette = GridPalette.GetPalette(this) ?? GridPalette.Light;
        var style = new RenderStyle(new Typeface(
            (FontFamily)GetValue(Control.FontFamilyProperty), (FontStyle)GetValue(Control.FontStyleProperty),
            (FontWeight)GetValue(Control.FontWeightProperty), (FontStretch)GetValue(Control.FontStretchProperty)),
            grid.Culture, FlowDirection, (double)GetValue(Control.FontSizeProperty),
            (Brush?)GetValue(Control.ForegroundProperty) ?? Brushes.Transparent,
            grid.Background ?? palette.Background, grid.HeaderBackground ?? palette.Header,
            grid.SeparatorBrush ?? palette.Separator,
            VisualTreeHelper.GetDpi(this).PixelsPerDip, TextOptions.GetTextFormattingMode(this));
        if (style != previousStyle)
        {
            ClearTextCache();
            groupTextWidths?.Clear();
            previousStyle = style;
            retainedSceneDirty = true;
        }
        return style;
    }

    internal double? MeasureColumnContentWidth(FastDataGridColumn column)
    {
        var revision = grid.Revision;
        var style = GetStyle();
        var width = MeasuredTextWidth(column.Header, style, isHeader: true);
        if (grid.HeaderSortDirection(column).HasValue)
            width = Math.Max(MinimumSortIndicatorColumnWidth, width + SortIndicatorWidth);

        // 画面外の行の値や画像を取得せず、行仮想化を維持する。
        var rows = VisibleRows;
        var leadingImageSlot = (column as FastDataGridTextColumn)?.DesiredLeadingImageSlot ?? 0;
        for (var row = rows.Start; row < rows.End && grid.Revision == revision; row++)
        {
            var item = grid.Row(row);
            if (column is FastDataGridImageColumn)
            {
                if (grid.RowHeight > ImageVerticalPadding &&
                    column.Read(item, style.Culture, typeof(ImageSource)) is ImageSource { Width: > 0, Height: > 0 })
                    width = Math.Max(width, Math.Min(DefaultImageSize, grid.RowHeight - ImageVerticalPadding) + ImageHorizontalPadding);
            }
            else
            {
                width = Math.Max(width, leadingImageSlot + MeasuredTextWidth(column.Text(item, style.Culture), style, isHeader: false));
            }
        }
        return grid.Revision == revision ? width : null;
    }

    private static double MeasuredTextWidth(string text, RenderStyle style, bool isHeader) =>
        string.IsNullOrEmpty(text) ? 0 : FormatText(text, style, isHeader).WidthIncludingTrailingWhitespace + TextPadding * 2;

    private void DrawBody(DrawingContext context, RenderStyle style)
    {
        if (selectionPreview is { } preview) preview.BodyDraws++;
        var region = new Rect(0, HeaderHeight, ViewportWidth, ViewportHeight);
        context.DrawRectangle(style.Background, null, region);
        var rows = VisibleRows;
        var columns = VisibleColumns;
        if (IsLoaded) grid.ObserveRows(rows);
        context.PushClip(new RectangleGeometry(region));
        if (grid.RowHoverBackground is not null)
        {
            UpdateHoverDrawing();
            context.DrawDrawing(hoverDrawing);
        }
        if (selectionPreview is { RetainBackground: false })
        {
            DrawSelection(context);
        }
        else
        {
            UpdateSelectionDrawing();
            context.DrawDrawing(selectionDrawing);
        }
        for (var row = rows.Start; row < rows.End; row++)
            DrawRow(context, style, columns, row, HorizontalOffset, HeaderHeight + grid.RowTop(row) - VerticalOffset);
        DrawGridLines(context, style, grid.GridLinesVisibility);
        DrawGroupHeaders(context, style);
        context.DrawDrawing(marqueeDrawing);
        context.Pop();
    }

    private void DrawRow(DrawingContext context, RenderStyle style, IndexRange columns, int row, double origin, double y)
    {
        var item = grid.Row(row);
        for (var column = columns.Start; column < columns.End; column++)
        {
            var definition = grid.Columns[column];
            var x = grid.Layout.Start(column) - origin;
            if (definition is FastDataGridImageColumn)
            {
                if (definition.Read(item, style.Culture, typeof(ImageSource)) is ImageSource image)
                    DrawImage(context, image, new Rect(x, y, definition.Width, grid.RowHeight));
            }
            else
            {
                var inset = 0d;
                if (definition is FastDataGridTextColumn text && text.LeadingImageSelector is { } icon)
                {
                    inset = text.LeadingImageSlot;
                    if (inset > 8 && icon(item) is { } image)
                        DrawImage(context, image, new Rect(x, y, inset, grid.RowHeight), text.LeadingImageSize);
                }
                // 文字のキャッシュは共有し、色の濃さだけをこのセルの描画に適用する。
                var opacity = (definition as FastDataGridTextColumn)?.TextOpacitySelector?.Invoke(item) ?? 1;
                if (opacity < 1) context.PushOpacity(Math.Max(0, opacity));
                DrawText(context, definition.Text(item, style.Culture), x + inset, y,
                    definition.Width - inset, grid.RowHeight, style, false);
                if (opacity < 1) context.Pop();
            }
        }
    }

    internal SelectionPreview EnableSelectionPreview(bool retainBackground)
    {
        VerifyAccess();
        selectionPreview = new SelectionPreview(retainBackground);
        RequestDraw();
        return selectionPreview;
    }

    internal void SelectionAppearanceChanged()
    {
        if (grid.RowHoverBackground is not null) UpdateHoverDrawing();
        // シーンに追加済みの描画グループを更新することで、セルの値を読み直さずに選択表示を変えられる。
        if (selectionPreview is { RetainBackground: false })
            RequestDraw();
        else if (IsScrollDrawingCurrent)
            UpdateSelectionDrawing();
    }

    internal void SelectionBrushesChanged(bool outlineChanged)
    {
        if (outlineChanged)
            focusPen = grid.FocusBorderBrush is { } brush ? CreateFocusPen(brush) : DefaultFocusPen;
        // ドラッグ中のテーマ変更も、本文の描画を捨てずに現在の矩形へ反映する。
        if (marqueeBounds is { } bounds) DrawMarquee(bounds);
        SelectionAppearanceChanged();
    }

    internal void InvalidateSelectionColumns() => selectionSpanViewport = null;

    private List<(double Left, double Width)> VisibleSelectionSpans()
    {
        var viewport = (HorizontalOffset, ViewportWidth);
        var spans = selectionSpans ??= [];
        if (selectionSpanViewport == viewport) return spans;
        selectionSpanViewport = viewport;
        spans.Clear();

        // Dragging and selection changes reuse the same horizontal geometry. Merge adjacent
        // columns so a contiguous highlight needs only one drawing per selected row range.
        var columns = VisibleColumns;
        for (var column = columns.Start; column < columns.End;)
        {
            if (!grid.Columns[column].ShowSelectionHighlight)
            {
                column++;
                continue;
            }
            var start = column++;
            while (column < columns.End && grid.Columns[column].ShowSelectionHighlight) column++;
            var left = Math.Max(0, grid.Layout.Start(start) - HorizontalOffset);
            var right = Math.Min(ViewportWidth, grid.Layout.Start(column) - HorizontalOffset);
            if (right > left) spans.Add((left, right - left));
        }
        return spans;
    }

    private void UpdateSelectionDrawing()
    {
        if (marqueeRows is null && grid.SelectedRows.Count == 0 && grid.FocusedRow < 0 &&
            selectionDrawing.Children.Count == 0) return;
        using var context = selectionDrawing.Open();
        DrawSelection(context);
    }

    internal void ShowMarquee(Rect bounds, IndexRange rows, bool append)
    {
        marqueeBounds = bounds;
        DrawMarquee(bounds);
        if (marqueeRows == rows && marqueeAppend == append) return;
        marqueeRows = rows;
        marqueeAppend = append;
        SelectionAppearanceChanged();
    }

    private void DrawMarquee(Rect bounds)
    {
        using var context = marqueeDrawing.Open();
        context.DrawRectangle(grid.MarqueeBackground ?? DefaultSelectionBrush, focusPen, bounds);
    }

    internal void ClearMarquee()
    {
        if (marqueeRows is null) return;
        using (marqueeDrawing.Open()) { }
        marqueeRows = null;
        marqueeBounds = null;
        SelectionAppearanceChanged();
    }

    private void DrawSelection(DrawingContext context)
    {
        var rows = VisibleRows;
        if (rows.Start == rows.End || ViewportWidth <= 0) return;
        // Keep the full-width path independent of column layout and use the same spans
        // for the committed selection, marquee preview and keyboard focus outline.
        var spans = grid.HighlightSelectionByColumn ? VisibleSelectionSpans() : null;
        if (spans is { Count: 0 }) return;
        var brush = grid.SelectionBackground ?? DefaultSelectionBrush;
        var preview = marqueeRows is { } drag ? new IndexRange(Math.Max(rows.Start, drag.Start), Math.Min(rows.End, drag.End)) : default;
        var hasPreview = preview.Start < preview.End;
        if ((marqueeRows is null || marqueeAppend) && grid.SelectedRows.Count > 0)
            foreach (var range in grid.SelectedViewRanges(rows))
            {
                if (hasPreview)
                {
                    DrawSelectedRows(context, range.Start, Math.Min(range.End, preview.Start), spans, brush);
                    DrawSelectedRows(context, Math.Max(range.Start, preview.End), range.End, spans, brush);
                }
                else
                    DrawSelectedRows(context, range.Start, range.End, spans, brush);
            }
        if (hasPreview) DrawSelectedRows(context, preview.Start, preview.End, spans, brush);
        if (marqueeRows is not null) return;
        var focused = grid.FocusedRow;
        if (focused < rows.Start || focused >= rows.End) return;
        var focusBounds = RowBounds(focused, focused + 1);
        if (spans is null)
            DrawFocusOutline(context, focusBounds);
        else
            foreach (var (left, width) in spans)
                DrawFocusOutline(context, new Rect(left, focusBounds.Y, width, focusBounds.Height));
    }

    private void DrawFocusOutline(DrawingContext context, Rect focusBounds)
    {
        if (focusBounds.Height > 1 && focusBounds.Width > 1)
        {
            focusBounds.Inflate(-0.5, -0.5);
            context.DrawRectangle(null, focusPen, focusBounds);
        }
    }

    private void DrawSelectedRows(DrawingContext context, int start, int end, List<(double Left, double Width)>? spans, Brush brush)
    {
        if (start >= end) return;
        if (grid.RowGroups is not null)
        {
            for (var row = start; row < end; row++) DrawSelectionBounds(context, RowBounds(row, row + 1), spans, brush);
            return;
        }
        DrawSelectionBounds(context, RowBounds(start, end), spans, brush);
    }

    private static void DrawSelectionBounds(DrawingContext context, Rect bounds, List<(double Left, double Width)>? spans, Brush brush)
    {
        if (spans is null)
            context.DrawRectangle(brush, null, bounds);
        else
            foreach (var (left, width) in spans)
                context.DrawRectangle(brush, null, new Rect(left, bounds.Y, width, bounds.Height));
    }

    private Rect RowBounds(int start, int end)
    {
        var top = Math.Max(HeaderHeight, HeaderHeight + grid.RowTop(start) - VerticalOffset);
        var bottom = Math.Min(HeaderHeight + ViewportHeight, HeaderHeight + grid.RowTop(end - 1) + grid.RowHeight - VerticalOffset);
        return new Rect(0, top, ViewportWidth, Math.Max(0, bottom - top));
    }

    private static SolidColorBrush CreateSelectionBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(70, 91, 151, 227));
        brush.Freeze();
        return brush;
    }

    private static Pen CreateFocusPen(Brush brush)
    {
        var pen = new Pen(brush, 1);
        if (brush.IsFrozen) pen.Freeze();
        return pen;
    }

    private void DrawHeader(DrawingContext context, RenderStyle style)
    {
        context.DrawRectangle(style.Header, null, new Rect(0, 0, ViewportWidth, HeaderHeight));
        context.DrawRectangle(style.Separator, null, new Rect(0, HeaderHeight - 1, ViewportWidth, 1));
        DrawHeaderColumns(context, style, VisibleColumns, HorizontalOffset);
        context.DrawDrawing(columnDropIndicator);
    }

    internal void ShowColumnDropIndicator(double? x)
    {
        if (x == columnDropIndicatorX) return;
        columnDropIndicatorX = x;
        using var context = columnDropIndicator.Open();
        if (x is double position)
            context.DrawRectangle(SystemColors.HighlightBrush, null, new Rect(position - 1, 0, 2, HeaderHeight));
    }

    private void DrawHeaderColumns(DrawingContext context, RenderStyle style, IndexRange columns, double origin)
    {
        var columnSeparator = grid.ShowHeaderColumnSeparators ? grid.VerticalGridLinesBrush ?? style.Separator : null;
        for (var column = columns.Start; column < columns.End; column++)
        {
            var x = grid.Layout.Start(column) - origin;
            var definition = grid.Columns[column];
            var width = definition.Width;
            var direction = width >= MinimumSortIndicatorColumnWidth ? grid.HeaderSortDirection(definition) : null;
            DrawText(context, definition.Header, x, 0, width - (direction.HasValue ? SortIndicatorWidth : 0), HeaderHeight, style, true);
            if (direction is { } sort)
            {
                context.PushTransform(new TranslateTransform(x + width - SortIndicatorWidth, HeaderHeight / 2 - 3));
                context.DrawGeometry(style.Foreground, null, sort == System.ComponentModel.ListSortDirection.Ascending
                    ? ascendingArrow : descendingArrow);
                context.Pop();
            }
            if (columnSeparator is not null)
                context.DrawRectangle(columnSeparator, null, new Rect(x + width - 1, 0, 1, HeaderHeight));
        }
    }

    private static readonly Geometry ascendingArrow = SortArrow(6, 0);
    private static readonly Geometry descendingArrow = SortArrow(0, 6);

    private static Geometry SortArrow(double baseY, double tipY)
    {
        var shape = new StreamGeometry();
        using (var context = shape.Open())
        {
            context.BeginFigure(new Point(0, baseY), true, true);
            context.LineTo(new Point(4, tipY), true, false);
            context.LineTo(new Point(8, baseY), true, false);
        }
        shape.Freeze();
        return shape;
    }

    private static void DrawImage(DrawingContext context, ImageSource image, Rect cell, double maximumSize = DefaultImageSize)
    {
        var size = Math.Min(maximumSize, Math.Min(cell.Width - ImageHorizontalPadding, cell.Height - ImageVerticalPadding));
        if (size <= 0 || !(image.Width > 0 && image.Height > 0)) return;
        var scale = size / Math.Max(image.Width, image.Height);
        var width = image.Width * scale;
        var height = image.Height * scale;
        context.DrawImage(image, new Rect(cell.X + (cell.Width - width) / 2, cell.Y + (cell.Height - height) / 2, width, height));
    }

    private void DrawText(DrawingContext context, string text, double x, double y, double width,
        double height, RenderStyle style, bool isHeader)
    {
        if (width <= TextPadding * 2 || string.IsNullOrEmpty(text)) return;
        var key = (text, width, isHeader);
        var position = new Point(x + TextPadding, y + height / 2);
        if (!textCache.TryGetValue(key, out var textDrawing))
        {
            if (selectionPreview is { } preview) preview.TextFormats++;
            var formatted = FormatText(text, style, isHeader);
            formatted.MaxTextWidth = width - TextPadding * 2;
            formatted.Trimming = TextTrimming.CharacterEllipsis;
            // Retain shaped text, including fallback and bidi, instead of formatting it again on every scroll.
            var drawing = new DrawingGroup();
            var optimizeText = retainScrollDrawing && !layered;
            using (var target = drawing.Open())
            {
                if (optimizeText)
                {
                    // DrawText populates FormattedText's metrics. Reading Height first formats an extra time.
                    target.DrawText(formatted, new Point());
                }
                else
                {
                    target.DrawText(formatted, new Point(0, -formatted.Height / 2));
                }
            }
            // 保持描画では文字の位置も描画グループに持たせ、セルごとの平行移動用グループを省く。
            if (optimizeText)
                drawing.Transform = new TranslateTransform(position.X, position.Y - formatted.Height / 2);
            textDrawing = new TextDrawing(drawing, optimizeText ? position : default);
            if (drawing.CanFreeze && style.Foreground.IsFrozen)
            {
                drawing.Freeze();
                if (text.Length <= 2048)
                {
                    if (textCache.Count >= 4096)
                    {
                        if (optimizeText) textCache.Remove(textCacheOrder.Dequeue());
                        else ClearTextCache();
                    }
                    textCache.Add(key, textDrawing);
                    textCacheOrder.Enqueue(key);
                }
            }
        }
        // 同じ文字列を異なる列で使うときは、キャッシュした位置との差だけを移動する。
        var offset = position - textDrawing.Position;
        if (offset.X == 0 && offset.Y == 0)
        {
            context.DrawDrawing(textDrawing.Drawing);
            return;
        }
        context.PushTransform(new TranslateTransform(offset.X, offset.Y));
        context.DrawDrawing(textDrawing.Drawing);
        context.Pop();
    }

    private static Typeface TextTypeface(RenderStyle style, bool isHeader) => isHeader
        ? new Typeface(style.Face.FontFamily, style.Face.Style, FontWeights.SemiBold, style.Face.Stretch)
        : style.Face;

    private static FormattedText FormatText(string text, RenderStyle style, bool isHeader) =>
        new(text, style.Culture, style.Direction, TextTypeface(style, isHeader), style.Size,
            style.Foreground, null, style.FormattingMode, style.PixelsPerDip) { MaxLineCount = 1 };

    private void ClearTextCache()
    {
        textCache.Clear();
        textCacheOrder.Clear();
    }

    internal FastDataGridHit? Hit(Point point)
    {
        if (point.X < 0 || point.X >= ViewportWidth || point.Y < 0 || point.Y >= RenderSize.Height) return null;
        var column = grid.Layout.Hit(point.X + HorizontalOffset);
        if (column < 0) return null;
        if (point.Y < HeaderHeight) return new(-1, column);
        var row = HitBodyRow(point);
        return row < 0 ? null : new(row, column);
    }

    internal int HitBodyRow(Point point)
    {
        if (!IsBodyPoint(point)) return -1;
        var row = (long)((point.Y - HeaderHeight + VerticalOffset) / grid.RowHeight);
        if (grid.RowGroups is { } groups) return groups.RowAt(row);
        return row < grid.RowCount ? (int)row : -1;
    }

    internal bool IsBodyPoint(Point point) =>
        point.X >= 0 && point.X < ViewportWidth && point.Y >= HeaderHeight && point.Y < HeaderHeight + ViewportHeight;

    internal Rect ViewportBounds(int row, int column, double leftInset = 0)
    {
        var x = column < 0 ? 0 : grid.Layout.Start(column) - HorizontalOffset;
        var width = column < 0 ? ViewportWidth : grid.Columns[column].Width;
        var y = row < 0 ? 0 : HeaderHeight + grid.RowTop(row) - VerticalOffset;
        var clip = row < 0 ? new Rect(0, 0, ViewportWidth, Math.Min(HeaderHeight, ActualHeight)) :
            new Rect(0, HeaderHeight, ViewportWidth, ViewportHeight);
        var bounds = Rect.Intersect(new Rect(x + leftInset, y, width - leftInset, row < 0 ? HeaderHeight : grid.RowHeight), clip);
        return bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0 ? Rect.Empty : bounds;
    }

    internal Rect Bounds(int row, int column)
    {
        // 編集用の位置は DIP、UI Automation の位置は画面座標で扱う。
        var bounds = ViewportBounds(row, column);
        if (bounds.IsEmpty || PresentationSource.FromVisual(this) is null)
            return Rect.Empty;
        return new Rect(PointToScreen(bounds.TopLeft), PointToScreen(bounds.BottomRight));
    }

    internal static readonly DependencyProperty PaletteProperty = DependencyProperty.RegisterAttached(
        "Palette", typeof(GridPalette), typeof(GridSurface),
        new FrameworkPropertyMetadata(GridPalette.Light, FrameworkPropertyMetadataOptions.Inherits,
            (sender, _) => (sender as GridSurface)?.RequestDraw()));

    private sealed record RenderStyle(Typeface Face, CultureInfo Culture, FlowDirection Direction, double Size,
        Brush Foreground, Brush Background, Brush Header, Brush Separator, double PixelsPerDip, TextFormattingMode FormattingMode);
    private readonly record struct TextDrawing(DrawingGroup Drawing, Point Position);
}

internal sealed class SelectionPreview(bool retainBackground)
{
    internal bool RetainBackground { get; } = retainBackground;
    internal int BodyDraws { get; set; }
    internal int TextFormats { get; set; }
}



