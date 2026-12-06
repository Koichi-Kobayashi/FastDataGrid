using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace FastDataGrid;

public readonly record struct FastDataGridHit(int Row, int Column);

/// <summary>表示範囲の行と列を描画する、固定行高の WPF データグリッドです。</summary>
public sealed partial class FastDataGrid : Decorator
{
    private IIndexedItems items = IndexedItems.Create(null);
    private readonly HashSet<FastDataGridColumn> observedColumns = [];
    private readonly HashSet<INotifyPropertyChanged> observedRows = new(ReferenceEqualityComparer.Instance);
    private readonly GridSurface surface;
    private readonly ScrollViewer scroll;
    internal ColumnLayout Layout { get; } = new();
    internal long Revision { get; private set; }

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(null, (sender, e) => ((FastDataGrid)sender).ChangeSource((IEnumerable?)e.NewValue)));
    public static readonly DependencyProperty RowHeightProperty = DependencyProperty.Register(
        nameof(RowHeight), typeof(double), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(28d, (sender, _) => ((FastDataGrid)sender).Refresh()),
        value => value is double height && double.IsFinite(height) && height >= 1 && height <= 1_000_000);
    public static readonly DependencyProperty RowAutomationIdSelectorProperty = DependencyProperty.Register(
        nameof(RowAutomationIdSelector), typeof(Func<object?, string?>), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(null, (sender, _) => ((FastDataGrid)sender).InvalidateIdentity()));
    public static readonly DependencyProperty RowAutomationIdLookupProperty = DependencyProperty.Register(
        nameof(RowAutomationIdLookup), typeof(Func<string, int>), typeof(FastDataGrid), new FrameworkPropertyMetadata(null));

    /// <summary>行として表示するコレクションを取得または設定します。</summary>
    /// <remarks>インデックス付きのコレクションは、表示する行を直接読み取ります。</remarks>
    public IEnumerable? ItemsSource { get => (IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }

    /// <summary>データ行の固定の高さを DIP 単位で取得または設定します。</summary>
    public double RowHeight { get => (double)GetValue(RowHeightProperty); set => SetValue(RowHeightProperty, value); }
    public Func<object?, string?>? RowAutomationIdSelector
    {
        get => (Func<object?, string?>?)GetValue(RowAutomationIdSelectorProperty);
        set => SetValue(RowAutomationIdSelectorProperty, value);
    }
    public Func<string, int>? RowAutomationIdLookup
    {
        get => (Func<string, int>?)GetValue(RowAutomationIdLookupProperty);
        set => SetValue(RowAutomationIdLookupProperty, value);
    }
    /// <summary>表示順で並んだ列定義のコレクションを取得します。</summary>
    public ObservableCollection<FastDataGridColumn> Columns { get; } = [];

    /// <summary>データ行の件数を取得します。</summary>
    public int RowCount => items.Count;
    public double HorizontalOffset => surface.HorizontalOffset;
    public double VerticalOffset => surface.VerticalOffset;

    public FastDataGrid()
    {
        Focusable = true;
        ClipToBounds = true;
        surface = new(this);
        SelectedItems = new SelectedItemList(this);
        // スクロールバーと入力処理には WPF を使い、スクロール位置や表示範囲の情報は描画面から渡す。
        scroll = new()
        {
            CanContentScroll = true, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = surface, Focusable = false
        };
        scroll.ScrollChanged += (_, change) =>
        {
            if (UIElementAutomationPeer.FromElement(this) is FastDataGridAutomationPeer peer)
                peer.NotifyScrollChanged(change);
        };
        Child = scroll;
        AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnMarqueeMouseUp), handledEventsToo: true);
        IsEnabledChanged += (_, _) => { if (!IsEnabled) CancelMarquee(); };
        Columns.CollectionChanged += ColumnsChanged;
        Loaded += (_, _) =>
        {
            if (UIElementAutomationPeer.FromElement(this) is FastDataGridAutomationPeer peer) peer.Attach();
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            CancelMarquee();
            if (UIElementAutomationPeer.FromElement(this) is FastDataGridAutomationPeer peer)
            {
                Revision++;
                peer.Detach();
            }
            EndColumnResize();
            CancelColumnHeaderPress();
            ObserveRows(new(0, 0));
            CancelPendingSort();
        };
        IsKeyboardFocusedChanged += (_, _) =>
        {
            surface.SelectionAppearanceChanged();
            if (keyboardGroup >= 0) surface.RequestDraw();
        };
    }

    internal bool LayeredDrawing { get => surface.LayeredDrawing; set => surface.LayeredDrawing = value; }
    internal GridSurface Surface => surface;
    internal object? Row(int index) => items[SourceIndex(index)];
    internal CultureInfo Culture
    {
        get
        {
            try { return Language.GetSpecificCulture(); }
            catch (InvalidOperationException) { return CultureInfo.CurrentCulture; }
        }
    }
    internal string CellText(int row, int column)
    {
        var definition = Columns[column];
        return definition is FastDataGridImageColumn image ? image.ImageName : definition.Text(Row(row), Culture);
    }

    public void ScrollToOffsets(double horizontal, double vertical)
    {
        if (!double.IsNaN(horizontal)) surface.SetHorizontalOffset(horizontal);
        if (!double.IsNaN(vertical)) surface.SetVerticalOffset(vertical);
    }

    public void ScrollIntoView(int rowIndex, int? columnIndex = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(rowIndex, RowCount);
        if (columnIndex is int column)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(column);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, Columns.Count);
            surface.SetHorizontalOffset(Reveal(Layout.Start(column), Columns[column].Width,
                HorizontalOffset, surface.ViewportWidth));
        }
        surface.SetVerticalOffset(Reveal(RowTop(rowIndex), RowHeight, VerticalOffset, surface.ViewportHeight));
    }

    private static double Reveal(double start, double length, double offset, double viewport)
    {
        if (start < offset || length > viewport) return start;
        return Math.Max(offset, start + length - viewport);
    }

    public FastDataGridHit? HitTestCell(Point position)
    {
        var surfacePoint = TranslatePoint(position, surface);
        return surface.Hit(surfacePoint);
    }

    /// <summary>グリッド座標の点が、余白を含む一覧本文にあるかを返します。</summary>
    public bool IsBodyPoint(Point position) => surface.IsBodyPoint(TranslatePoint(position, surface));

    /// <summary>セルの可視部分をグリッド座標の DIP で返します。画面外のセルは空の矩形を返します。</summary>
    public Rect GetVisibleCellBounds(int rowIndex, int columnIndex)
        => GetVisibleCellBoundsCore(rowIndex, columnIndex, textOnly: false);

    /// <summary>先頭画像の領域を除いたセルの可視部分をグリッド座標の DIP で返します。</summary>
    public Rect GetVisibleCellTextBounds(int rowIndex, int columnIndex)
        => GetVisibleCellBoundsCore(rowIndex, columnIndex, textOnly: true);

    private Rect GetVisibleCellBoundsCore(int rowIndex, int columnIndex, bool textOnly)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(rowIndex, RowCount);
        ArgumentOutOfRangeException.ThrowIfNegative(columnIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(columnIndex, Columns.Count);
        var inset = textOnly && Columns[columnIndex] is FastDataGridTextColumn text ? text.LeadingImageSlot : 0;
        var bounds = surface.ViewportBounds(rowIndex, columnIndex, inset);
        return bounds.IsEmpty ? bounds :
            new Rect(surface.TranslatePoint(bounds.TopLeft, this), surface.TranslatePoint(bounds.BottomRight, this));
    }

    private void ChangeSource(IEnumerable? source)
    {
        if (subscribedSource is not null)
            CollectionChangedEventManager.RemoveHandler(subscribedSource, SourceChanged);
        items = IndexedItems.Create(source);
        UpdateRowGroups();
        subscribedSource = source as INotifyCollectionChanged;
        if (subscribedSource is not null)
            CollectionChangedEventManager.AddHandler(subscribedSource, SourceChanged);
        ResetSortForSource();
        InvalidateIdentity();
        ScrollToOffsets(0, 0);
        Refresh();
        ResetSelectionForSource();
    }

    private INotifyCollectionChanged? subscribedSource;

    private void SourceChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        VerifyAccess();
        if (ItemsSource is not IList && ItemsSource is { } source &&
            !source.GetType().GetInterfaces().Any(type => type.IsGenericType &&
                type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)))
            items = IndexedItems.Create(source);
        ResetSortForSource();
        UpdateRowGroups();
        InvalidateIdentity();
        Refresh();
        RemapSelection(e);
    }

    private void ColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var column in observedColumns)
                PropertyChangedEventManager.RemoveHandler(column, ColumnChanged, "");
            observedColumns.Clear();
            foreach (var column in Columns) ObserveColumn(column);
        }
        else if (e.Action != NotifyCollectionChangedAction.Move)
        {
            if (e.OldItems is { } removed)
                foreach (FastDataGridColumn column in removed)
                    if (!Columns.Contains(column) && observedColumns.Remove(column))
                        PropertyChangedEventManager.RemoveHandler(column, ColumnChanged, "");
            if (e.NewItems is { } added)
                foreach (FastDataGridColumn column in added) ObserveColumn(column);
        }

        if (e.Action == NotifyCollectionChangedAction.Add &&
            e.NewItems is { Count: 1 } && e.NewStartingIndex == Columns.Count - 1)
            Layout.Append(Columns[^1].Width);
        else
            Layout.Reset(Columns);
        surface.InvalidateSelectionColumns();
        CheckSortColumns();
        InvalidateIdentity();
        Refresh();
        EndColumnResize();
        CancelColumnHeaderPress();
    }

    private void ObserveColumn(FastDataGridColumn column)
    {
        if (observedColumns.Add(column))
            PropertyChangedEventManager.AddHandler(column, ColumnChanged, "");
    }

    private void ColumnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FastDataGridTextColumn.TextOpacitySelector))
        {
            surface.RequestDraw();
            return;
        }
        if (e.PropertyName == nameof(FastDataGridColumn.ShowSelectionHighlight))
        {
            // Changing the highlighted columns affects only the selection layer.
            surface.InvalidateSelectionColumns();
            surface.SelectionAppearanceChanged();
            return;
        }
        if (e.PropertyName == nameof(FastDataGridColumn.Width))
        {
            Layout.Reset(Columns);
            surface.InvalidateSelectionColumns();
            AutomationViewportChanged();
        }
        if (sender is FastDataGridColumn column && e.PropertyName is nameof(FastDataGridColumn.Binding)
            or nameof(FastDataGridColumn.ValueSelector) or nameof(FastDataGridColumn.SortKeySelector) or nameof(FastDataGridColumn.CanUserSort))
            InvalidateSortKey(column);
        if (e.PropertyName == nameof(FastDataGridColumn.AutomationId)) InvalidateIdentity();
        Refresh();
    }

    private void Refresh() => surface.RefreshMetrics();
    private void InvalidateIdentity()
    {
        Revision++;
        CancelMarquee();
        AutomationViewportChanged();
    }

    internal void AutomationViewportChanged()
    {
        if (UIElementAutomationPeer.FromElement(this) is FastDataGridAutomationPeer peer) peer.ResetViewport();
    }

    internal void ObserveRows(IndexRange range)
    {
        // 現在の描画に影響する可視行だけ、値の変更通知を購読する。
        if (range.Start == range.End)
        {
            foreach (var item in observedRows) PropertyChangedEventManager.RemoveHandler(item, ItemChanged, "");
            observedRows.Clear();
            return;
        }

        nextObservedRows.Clear();
        for (var row = range.Start; row < range.End; row++)
            if (Row(row) is INotifyPropertyChanged item) nextObservedRows.Add(item);
        foreach (var item in observedRows)
            if (!nextObservedRows.Contains(item)) PropertyChangedEventManager.RemoveHandler(item, ItemChanged, "");
        foreach (var item in nextObservedRows)
            if (observedRows.Add(item)) PropertyChangedEventManager.AddHandler(item, ItemChanged, "");
        observedRows.RemoveWhere(IsOutsideViewport);
        nextObservedRows.Clear();
    }

    private readonly HashSet<INotifyPropertyChanged> nextObservedRows = new(ReferenceEqualityComparer.Instance);
    private bool IsOutsideViewport(INotifyPropertyChanged item) => !nextObservedRows.Contains(item);
    private void ItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(surface.RequestDraw);
            return;
        }
        surface.RequestDraw();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FastDataGridAutomationPeer(this);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape && marquee is not null)
        {
            CancelMarquee();
            e.Handled = true;
            return;
        }
        var modifiers = Keyboard.Modifiers;
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Enter &&
            keyboardGroup >= 0 && SelectGroupRows(keyboardGroup))
        {
            e.Handled = true;
            return;
        }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && RowGroups is { } groups &&
            e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var group = keyboardGroup >= 0 ? keyboardGroup : currentIndex >= 0
                ? Math.Max(0, groups.LastHeaderBeforeRow(ViewIndex(currentIndex))) : 0;
            if (e.Key is Key.Up or Key.Down)
            {
                keyboardGroup = Math.Clamp(group + (e.Key == Key.Up ? -1 : 1), 0, groups.Headers.Length - 1);
                surface.RevealGroupHeader(keyboardGroup);
            }
            else
            {
                keyboardGroup = group;
                SetGroupExpanded(group, e.Key == Key.Right);
            }
            surface.RequestDraw();
            e.Handled = true;
            return;
        }
        if (keyboardGroup >= 0)
        {
            keyboardGroup = -1;
            surface.RequestDraw();
        }
        if (HandleSelectionKey(e.Key, modifiers))
        {
            e.Handled = true;
            return;
        }
        if (modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Up: surface.LineUp(); break;
            case Key.Down: surface.LineDown(); break;
            case Key.Left: surface.LineLeft(); break;
            case Key.Right: surface.LineRight(); break;
            case Key.PageUp: surface.PageUp(); break;
            case Key.PageDown: surface.PageDown(); break;
            case Key.Home: surface.SetVerticalOffset(0); break;
            case Key.End: surface.SetVerticalOffset(double.PositiveInfinity); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.Handled) return;
        var position = e.GetPosition(surface);
        var group = surface.HitGroupHeader(position);
        if (group >= 0)
        {
            keyboardGroup = group;
            Focus();
            if (e.ClickCount == 1 && RowGroups is { } groups && group < groups.Headers.Length)
            {
                if (!surface.HitGroupSelection(group, position) || !SelectGroupRows(group))
                    SetGroupExpanded(group, !groups.Headers[group].IsExpanded);
            }
            e.Handled = true;
            return;
        }
        keyboardGroup = -1;
        if (HandleColumnResizeGrip(position, e.ClickCount) || TryBeginColumnHeaderPress(position))
        {
            e.Handled = true;
            return;
        }
        var row = surface.HitBodyRow(position);
        if (e.ClickCount == 1 && TryBeginMarquee(position, row, Keyboard.Modifiers))
        {
            e.Handled = true;
            return;
        }
        if (row < 0) return;
        var revision = Revision;
        Focus();
        if (Revision == revision) SelectRowByInput(row, Keyboard.Modifiers);
        e.Handled = true;
    }
}





