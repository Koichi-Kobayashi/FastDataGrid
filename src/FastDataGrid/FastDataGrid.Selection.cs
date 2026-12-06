using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;

namespace FastDataGrid;

public delegate void FastDataGridSelectionChangedEventHandler(object sender, FastDataGridSelectionChangedEventArgs e);

public sealed class FastDataGridSelectionChangedEventArgs : RoutedEventArgs
{
    internal FastDataGridSelectionChangedEventArgs(int previousCount, int selectedCount)
        : base(FastDataGrid.SelectionChangedEvent)
    {
        PreviousCount = previousCount;
        SelectedCount = selectedCount;
    }

    public int PreviousCount { get; }
    public int SelectedCount { get; }

    protected override void InvokeEventHandler(Delegate handler, object target) =>
        ((FastDataGridSelectionChangedEventHandler)handler)(target, this);
}

public sealed partial class FastDataGrid
{
    public static readonly DependencyProperty HighlightSelectionByColumnProperty = DependencyProperty.Register(
        nameof(HighlightSelectionByColumn), typeof(bool), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(false, (sender, _) => ((FastDataGrid)sender).surface.SelectionAppearanceChanged()));

    public bool HighlightSelectionByColumn
    {
        get => (bool)GetValue(HighlightSelectionByColumnProperty);
        set => SetValue(HighlightSelectionByColumnProperty, value);
    }

    private readonly RowSelection selection = new();
    private int primaryIndex = -1;
    private int currentIndex = -1;
    private int anchorIndex = -1;
    private int selectionSourceCount;
    private int selectionVersion;
    private bool updatingSelectionProperties;
    private int deferredIndex = -1;
    private object? deferredItem;

    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(
        nameof(SelectedIndex), typeof(int), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (sender, e) => ((FastDataGrid)sender).SelectIndexFromProperty((int)e.NewValue)),
        value => (int)value >= -1);

    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem), typeof(object), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (sender, e) => ((FastDataGrid)sender).SelectItemFromProperty(e.NewValue)));

    public static readonly DependencyProperty SelectionModeProperty = DependencyProperty.Register(
        nameof(SelectionMode), typeof(DataGridSelectionMode), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(DataGridSelectionMode.Extended, (sender, e) =>
            ((FastDataGrid)sender).UpdateMode((DataGridSelectionMode)e.OldValue)),
        value => (DataGridSelectionMode)value is DataGridSelectionMode.Single or DataGridSelectionMode.Extended);

    public static readonly RoutedEvent SelectionChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(SelectionChanged), RoutingStrategy.Bubble, typeof(FastDataGridSelectionChangedEventHandler), typeof(FastDataGrid));

    public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }
    /// <summary>主選択項目を取得または設定します。選択がない場合は null です。</summary>
    public object? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
    public DataGridSelectionMode SelectionMode
    {
        get => (DataGridSelectionMode)GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    /// <summary>現在の選択項目を読み取り専用のリストとして取得します。</summary>
    /// <remarks>このリストは選択の変更を反映します。件数の取得は行データを列挙しません。</remarks>
    public IReadOnlyList<object?> SelectedItems { get; }

    /// <summary>表示順で指定した行が選択されているか、選択項目を列挙せずに調べます。</summary>
    public bool IsRowSelected(int rowIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(rowIndex, RowCount);
        return IsViewRowSelected(rowIndex);
    }

    /// <summary>表示順で指定した行をまとめて選択します。</summary>
    public void SetSelectedRows(IEnumerable<int> rowIndices, int primaryRow = -1)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(rowIndices);
        ArgumentOutOfRangeException.ThrowIfLessThan(primaryRow, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(primaryRow, RowCount);
        var sources = new List<int>();
        var ordered = true;
        var previousSource = -1;
        foreach (var row in rowIndices)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(row);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, RowCount);
            var source = SourceIndex(row);
            ordered &= previousSource <= source;
            sources.Add(source);
            previousSource = source;
        }
        if (!ordered) sources.Sort();
        var ranges = new List<IndexRange>();
        foreach (var source in sources)
        {
            if (ranges.Count == 0 || ranges[^1].End < source)
                ranges.Add(new(source, source + 1));
            else if (ranges[^1].End == source)
                ranges[^1] = new(ranges[^1].Start, source + 1);
        }
        if (SelectionMode == DataGridSelectionMode.Single &&
            (ranges.Count > 1 || ranges.Count == 1 && ranges[0].End - ranges[0].Start > 1))
            throw new InvalidOperationException("Multiple rows require Extended selection.");

        var previous = selection.Count;
        var changed = selection.ApplyMappedRanges(ranges, union: false);
        var primary = SourceIndex(primaryRow);
        currentIndex = anchorIndex = selection.Contains(primary) ? primary : selection.First;
        PublishSelection(previous, changed, currentIndex);
    }

    public event FastDataGridSelectionChangedEventHandler SelectionChanged
    {
        add => AddHandler(SelectionChangedEvent, value);
        remove => RemoveHandler(SelectionChangedEvent, value);
    }

    internal RowSelection SelectedRows => selection;
    internal int FocusedRow => IsKeyboardFocused ? ViewIndex(currentIndex) : -1;
    internal bool IsViewRowSelected(int row) => selection.Contains(SourceIndex(row));

    public void SelectAll()
    {
        VerifyAccess();
        if (SelectionMode != DataGridSelectionMode.Extended)
            throw new InvalidOperationException("SelectAll requires Extended selection.");
        if (RowCount == 0) return;
        var previousCount = selection.Count;
        if (currentIndex < 0) currentIndex = SourceIndex(0);
        if (anchorIndex < 0) anchorIndex = currentIndex;
        var changed = selection.Replace(new(0, RowCount));
        PublishSelection(previousCount, changed, primaryIndex >= 0 ? primaryIndex : currentIndex);
    }

    public void ClearSelection()
    {
        VerifyAccess();
        deferredIndex = -1;
        deferredItem = null;
        SelectOnly(-1);
    }

    private void SelectOnly(int index)
    {
        var previousCount = selection.Count;
        currentIndex = anchorIndex = index;
        var changed = selection.Replace(index < 0 ? default : new(index, index + 1));
        PublishSelection(previousCount, changed, index, index >= 0 ? index : previousCount == 1 ? primaryIndex : -1,
            removed: index < 0);
    }

    private void SelectIndexFromProperty(int index)
    {
        if (updatingSelectionProperties) return;
        if (ItemsSource is null)
        {
            deferredIndex = index;
            deferredItem = null;
            return;
        }
        SelectOnly(index < RowCount ? SourceIndex(index) : -1);
    }

    private void SelectItemFromProperty(object? item)
    {
        if (updatingSelectionProperties) return;
        if (ItemsSource is null)
        {
            deferredItem = item;
            deferredIndex = -1;
            return;
        }
        SelectOnly(FindRow(item));
    }

    private int FindRow(object? item)
    {
        if (item is null) return -1;
        if (primaryIndex >= 0 && primaryIndex < RowCount && ReferenceEquals(items[primaryIndex], item))
            return primaryIndex;
        var equalIndex = -1;
        for (var index = 0; index < RowCount; index++)
        {
            var candidate = items[index];
            if (ReferenceEquals(candidate, item)) return index;
            if (equalIndex < 0 && Equals(candidate, item)) equalIndex = index;
        }
        return equalIndex;
    }

    private void UpdateMode(DataGridSelectionMode previousMode)
    {
        if (SelectionMode != DataGridSelectionMode.Extended) CancelMarquee();
        if (SelectionMode == DataGridSelectionMode.Single && selection.Count > 1) SelectOnly(primaryIndex);
        if (UIElementAutomationPeer.FromElement(this) is FastDataGridAutomationPeer peer)
            peer.NotifySelectionModeChanged(previousMode == DataGridSelectionMode.Extended);
    }

    private void PublishSelection(int previousCount, bool changed, int preferredIndex, int changedSource = -1, bool removed = false)
    {
        CancelMarquee();
        primaryIndex = selection.Contains(preferredIndex) ? preferredIndex :
            rowOrder is null || selection.Count == 0 ? selection.First : SelectedSourcesInViewOrder().First();
        if (changed) selectionVersion++;
        var revision = Revision;
        var version = selectionVersion;
        surface.SelectionAppearanceChanged();
        updatingSelectionProperties = true;
        try
        {
            SetCurrentValue(SelectedIndexProperty, ViewIndex(primaryIndex));
            SetCurrentValue(SelectedItemProperty, primaryIndex < 0 ? null : items[primaryIndex]);
        }
        finally { updatingSelectionProperties = false; }
        if (changed)
        {
            if (Revision == revision && selectionVersion == version &&
                UIElementAutomationPeer.FromElement(this) is FastDataGridAutomationPeer peer)
                peer.NotifySelectionChanged(previousCount, ViewIndex(primaryIndex), ViewIndex(changedSource), removed);
            RaiseEvent(new FastDataGridSelectionChangedEventArgs(previousCount, selection.Count));
        }
    }

    private void ResetSelectionForSource()
    {
        selectionSourceCount = RowCount;
        selectionVersion++;
        var previousCount = selection.Count;
        selection.Replace(default);
        var index = deferredItem is { } item ? FindRow(item) : deferredIndex;
        deferredItem = null;
        deferredIndex = -1;
        currentIndex = anchorIndex = index >= 0 && index < RowCount ? index : -1;
        if (currentIndex >= 0) selection.Replace(new(currentIndex, currentIndex + 1));
        PublishSelection(previousCount, previousCount != 0 || selection.Count != 0, currentIndex);
    }

    private void RemapSelection(NotifyCollectionChangedEventArgs e)
    {
        var oldCount = selectionSourceCount;
        selectionSourceCount = RowCount;
        selectionVersion++;
        if (selection.Count == 0 && currentIndex < 0 && anchorIndex < 0) return;
        var removed = e.OldItems?.Count ?? 0;
        var inserted = e.NewItems?.Count ?? 0;
        var previousCount = selection.Count;
        var start = e.Action == NotifyCollectionChangedAction.Add ? e.NewStartingIndex : e.OldStartingIndex;
        var primary = primaryIndex;
        if (e.Action is NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace &&
            start >= 0 && start <= oldCount - removed && oldCount - removed + inserted == RowCount &&
            (e.Action != NotifyCollectionChangedAction.Replace || e.NewStartingIndex == start))
        {
            selection.Splice(start, removed, inserted, oldCount);
            currentIndex = RemapSplice(currentIndex, start, removed, inserted);
            anchorIndex = RemapSplice(anchorIndex, start, removed, inserted);
            primary = RemapSplice(primaryIndex, start, removed, inserted);
        }
        else if (e.Action == NotifyCollectionChangedAction.Move && removed > 0 && removed == inserted &&
                 RowCount == oldCount && start >= 0 && start <= oldCount - removed &&
                 e.NewStartingIndex >= 0 && e.NewStartingIndex <= oldCount - removed)
        {
            var destination = e.NewStartingIndex;
            selection.Move(start, destination, removed, oldCount);
            currentIndex = RemapMove(currentIndex, start, destination, removed);
            anchorIndex = RemapMove(anchorIndex, start, destination, removed);
            primary = RemapMove(primaryIndex, start, destination, removed);
        }
        else
        {
            selection.Replace(default);
            currentIndex = anchorIndex = primary = -1;
        }
        PublishSelection(previousCount, previousCount != selection.Count, primary);
    }

    private static int RemapSplice(int index, int start, int removed, int inserted) =>
        index < start ? index : index < start + removed ? -1 : index - removed + inserted;

    private static int RemapMove(int index, int start, int destination, int count)
    {
        if (index >= start && index < start + count) return destination + (index - start);
        if (start < destination && index >= start + count && index < destination + count) return index - count;
        if (destination < start && index >= destination && index < start) return index + count;
        return index;
    }

    internal void SelectRowByInput(int row, ModifierKeys modifiers)
    {
        var source = SourceIndex(row);
        var previousCount = selection.Count;
        var previousCurrent = currentIndex;
        currentIndex = source;
        var extend = SelectionMode == DataGridSelectionMode.Extended;
        var shift = extend && modifiers.HasFlag(ModifierKeys.Shift);
        var control = extend && modifiers.HasFlag(ModifierKeys.Control);
        bool changed;
        var removed = false;
        if (shift)
        {
            if (anchorIndex < 0) anchorIndex = previousCurrent >= 0 ? previousCurrent : source;
            var anchorView = ViewIndex(anchorIndex);
            var range = new IndexRange(Math.Min(anchorView, row), Math.Max(anchorView, row) + 1);
            changed = rowOrder is { } order && range.End - range.Start != RowCount
                ? selection.ApplyMappedRanges(order.SourceRanges(range), control)
                : control ? selection.Add(range) : selection.Replace(range);
        }
        else
        {
            anchorIndex = source;
            if (control)
            {
                removed = selection.Remove(source);
                if (!removed) selection.Add(new(source, source + 1));
                changed = true;
            }
            else
            {
                changed = selection.Replace(new(source, source + 1));
            }
        }
        PublishSelection(previousCount, changed, source, shift ? -1 : source, removed);
    }

    internal void SelectFromAutomation(int row) => SelectOnly(SourceIndex(row));

    internal void AddToSelectionFromAutomation(int row)
    {
        var source = SourceIndex(row);
        if (selection.Contains(source)) return;
        var previous = selection.Count;
        if (SelectionMode == DataGridSelectionMode.Single && previous > 0)
            throw new InvalidOperationException("Another row is already selected in Single selection mode.");
        if (currentIndex < 0) currentIndex = anchorIndex = source;
        if (selection.Add(new(source, source + 1)))
            PublishSelection(previous, true, primaryIndex >= 0 ? primaryIndex : source, source);
    }

    internal void RemoveFromSelectionFromAutomation(int row)
    {
        var source = SourceIndex(row);
        var previous = selection.Count;
        if (selection.Remove(source)) PublishSelection(previous, true, primaryIndex, source, removed: true);
    }

    internal bool HandleSelectionKey(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return false;
        var control = modifiers.HasFlag(ModifierKeys.Control);
        var shift = modifiers.HasFlag(ModifierKeys.Shift);
        if (key == Key.A && control && !shift && SelectionMode == DataGridSelectionMode.Extended)
        {
            SelectAll();
            return true;
        }
        if (RowCount == 0) return false;
        var visible = surface.VisibleRows;
        var current = currentIndex < 0 ? Math.Min(visible.Start, RowCount - 1) : ViewIndex(currentIndex);
        var revision = Revision;
        if (key == Key.Space)
        {
            SelectRowByInput(current, modifiers);
            if (Revision == revision) ScrollIntoView(current);
            return true;
        }
        var page = Math.Max(1, (int)(surface.ViewportHeight / RowHeight));
        var target = key switch
        {
            Key.Up => currentIndex < 0 ? current : Math.Max(current - 1, 0),
            Key.Down => currentIndex < 0 ? current : Math.Min(current + 1, RowCount - 1),
            Key.Home => 0,
            Key.End => RowCount - 1,
            Key.PageUp => Math.Max(current - page, 0),
            Key.PageDown => (int)Math.Min((long)current + page, RowCount - 1),
            _ => -1
        };
        if (target < 0) return false;
        if (control && !shift && SelectionMode == DataGridSelectionMode.Extended)
        {
            currentIndex = SourceIndex(target);
            surface.SelectionAppearanceChanged();
        }
        else
        {
            SelectRowByInput(target, modifiers);
        }
        if (Revision == revision) ScrollIntoView(target);
        return true;
    }

    internal IEnumerable<IndexRange> SelectedViewRanges(IndexRange viewport)
    {
        // ソートで表示順が変わっても、元データ上の同じ項目を選択したままにする。
        // 描画や画面内の選択状態の照会では、可視行に絞って表示インデックスを変換する。
        if (rowOrder is null || selection.Count == RowCount) return selection.Intersect(viewport);
        return SortedSelectionInViewport(viewport);
    }

    private IEnumerable<IndexRange> SortedSelectionInViewport(IndexRange viewport)
    {
        var start = -1;
        for (var row = viewport.Start; row < viewport.End; row++)
        {
            if (selection.Contains(SourceIndex(row)))
            {
                if (start < 0) start = row;
            }
            else if (start >= 0)
            {
                yield return new(start, row);
                start = -1;
            }
        }
        if (start >= 0) yield return new(start, viewport.End);
    }

    private IEnumerable<int> SelectedSourcesInViewOrder()
    {
        if (selection.Count == 0) yield break;
        var count = RowCount;
        if (rowOrder is null)
        {
            foreach (var range in selection.Intersect(new(0, count)))
                for (var row = range.Start; row < range.End; row++) yield return row;
        }
        else if (selection.Count < count / 8)
        {
            var views = new int[selection.Count];
            var index = 0;
            foreach (var range in selection.Intersect(new(0, count)))
                for (var row = range.Start; row < range.End; row++) views[index++] = ViewIndex(row);
            Array.Sort(views);
            foreach (var view in views) yield return SourceIndex(view);
        }
        else
        {
            for (var view = 0; view < count; view++)
            {
                var source = SourceIndex(view);
                if (selection.Contains(source)) yield return source;
            }
        }
    }

    private sealed class SelectedItemList(FastDataGrid owner) : IReadOnlyList<object?>
    {
        public int Count => owner.selection.Count;
        public object? this[int index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfNegative(index);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
                if (owner.rowOrder is null || Count == 1) return owner.items[owner.selection.RowAt(index)];
                if (Count == owner.RowCount) return owner.Row(index);
                return owner.items[owner.SelectedSourcesInViewOrder().ElementAt(index)];
            }
        }

        public IEnumerator<object?> GetEnumerator()
        {
            var version = owner.selectionVersion;
            foreach (var source in owner.SelectedSourcesInViewOrder())
            {
                if (version != owner.selectionVersion)
                    throw new InvalidOperationException("Selection changed while enumerating selected items.");
                yield return owner.items[source];
                if (version != owner.selectionVersion)
                    throw new InvalidOperationException("Selection changed while enumerating selected items.");
            }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
