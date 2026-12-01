using System.Collections;
using System.Collections.Specialized;
using System.Windows;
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
        new FrameworkPropertyMetadata(DataGridSelectionMode.Extended, (sender, _) => ((FastDataGrid)sender).UpdateMode()),
        value => (DataGridSelectionMode)value is DataGridSelectionMode.Single or DataGridSelectionMode.Extended);

    public static readonly RoutedEvent SelectionChangedEvent = EventManager.RegisterRoutedEvent(
        nameof(SelectionChanged), RoutingStrategy.Bubble, typeof(FastDataGridSelectionChangedEventHandler), typeof(FastDataGrid));

    public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }
    public object? SelectedItem { get => GetValue(SelectedItemProperty); set => SetValue(SelectedItemProperty, value); }
    public DataGridSelectionMode SelectionMode
    {
        get => (DataGridSelectionMode)GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    // A live, read-only projection. Counting or selecting does not enumerate the source.
    public IReadOnlyList<object?> SelectedItems { get; }

    public event FastDataGridSelectionChangedEventHandler SelectionChanged
    {
        add => AddHandler(SelectionChangedEvent, value);
        remove => RemoveHandler(SelectionChangedEvent, value);
    }

    internal RowSelection SelectedRows => selection;
    internal int FocusedRow => IsKeyboardFocused ? currentIndex : -1;

    public void SelectAll()
    {
        VerifyAccess();
        if (SelectionMode != DataGridSelectionMode.Extended)
            throw new InvalidOperationException("SelectAll requires Extended selection.");
        if (RowCount == 0) return;
        var previousCount = selection.Count;
        if (currentIndex < 0) currentIndex = 0;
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
        PublishSelection(previousCount, changed, index);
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
        SelectOnly(index < RowCount ? index : -1);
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
        if (primaryIndex >= 0 && primaryIndex < RowCount && ReferenceEquals(Row(primaryIndex), item))
            return primaryIndex;
        var equalIndex = -1;
        for (var index = 0; index < RowCount; index++)
        {
            var candidate = Row(index);
            if (ReferenceEquals(candidate, item)) return index;
            if (equalIndex < 0 && Equals(candidate, item)) equalIndex = index;
        }
        return equalIndex;
    }

    private void UpdateMode()
    {
        if (SelectionMode == DataGridSelectionMode.Single && selection.Count > 1) SelectOnly(primaryIndex);
    }

    private void PublishSelection(int previousCount, bool changed, int preferredIndex)
    {
        primaryIndex = selection.Contains(preferredIndex) ? preferredIndex : selection.First;
        if (changed) selectionVersion++;
        surface.SelectionAppearanceChanged();
        updatingSelectionProperties = true;
        try
        {
            SetCurrentValue(SelectedIndexProperty, primaryIndex);
            SetCurrentValue(SelectedItemProperty, primaryIndex < 0 ? null : Row(primaryIndex));
        }
        finally { updatingSelectionProperties = false; }
        if (changed) RaiseEvent(new FastDataGridSelectionChangedEventArgs(previousCount, selection.Count));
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
        var previousCount = selection.Count;
        var previousCurrent = currentIndex;
        currentIndex = row;
        var extend = SelectionMode == DataGridSelectionMode.Extended;
        var shift = extend && modifiers.HasFlag(ModifierKeys.Shift);
        var control = extend && modifiers.HasFlag(ModifierKeys.Control);
        bool changed;
        if (shift)
        {
            if (anchorIndex < 0) anchorIndex = previousCurrent >= 0 ? previousCurrent : row;
            var range = new IndexRange(Math.Min(anchorIndex, row), Math.Max(anchorIndex, row) + 1);
            changed = control ? selection.Add(range) : selection.Replace(range);
        }
        else
        {
            anchorIndex = row;
            if (control)
            {
                selection.Toggle(row);
                changed = true;
            }
            else
            {
                changed = selection.Replace(new(row, row + 1));
            }
        }
        PublishSelection(previousCount, changed, row);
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
        var current = currentIndex < 0 ? Math.Min(visible.Start, RowCount - 1) : currentIndex;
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
            currentIndex = target;
            surface.SelectionAppearanceChanged();
        }
        else
        {
            SelectRowByInput(target, modifiers);
        }
        if (Revision == revision) ScrollIntoView(target);
        return true;
    }

    private sealed class SelectedItemList(FastDataGrid owner) : IReadOnlyList<object?>
    {
        public int Count => owner.selection.Count;
        public object? this[int index] => owner.Row(owner.selection.RowAt(index));

        public IEnumerator<object?> GetEnumerator()
        {
            var version = owner.selectionVersion;
            foreach (var range in owner.selection.Intersect(new(0, owner.RowCount)))
                for (var row = range.Start; row < range.End; row++)
                {
                    if (version != owner.selectionVersion)
                        throw new InvalidOperationException("Selection changed while enumerating selected items.");
                    yield return owner.Row(row);
                }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
