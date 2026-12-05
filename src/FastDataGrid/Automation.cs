using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace FastDataGrid;

internal sealed partial class FastDataGridAutomationPeer(FastDataGrid grid)
    : FrameworkElementAutomationPeer(grid), ITableProvider, ISelectionProvider, IItemContainerProvider, IScrollProvider
{
    private Dictionary<(int Row, int Column), GridPartPeer> parts = [];
    private long revision = -1;
    private IndexRange rows;
    private IndexRange columns;
    private IndexRange groups;

    internal FastDataGrid Grid => grid;
    protected override string GetClassNameCore() => nameof(FastDataGrid);
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.DataGrid;
    public override object? GetPattern(PatternInterface patternInterface) =>
        !detached && patternInterface is (PatternInterface.Grid or PatternInterface.Selection or
            PatternInterface.ItemContainer or PatternInterface.Scroll or PatternInterface.Table)
            ? this : base.GetPattern(patternInterface);
    int IGridProvider.RowCount { get { CheckAttached(); return grid.RowCount; } }
    int IGridProvider.ColumnCount { get { CheckAttached(); return grid.Columns.Count; } }
    bool ISelectionProvider.CanSelectMultiple { get { CheckAttached(); return grid.SelectionMode == DataGridSelectionMode.Extended; } }
    bool ISelectionProvider.IsSelectionRequired { get { CheckAttached(); return false; } }

    IRawElementProviderSimple[] ISelectionProvider.GetSelection()
    {
        CheckAttached();
        if (grid.SelectedRows.Count == 0) return [];
        List<IRawElementProviderSimple>? providers = null;
        // 選択済みの可視行だけにプロバイダーを返し、大量の行を全選択したときも処理を表示範囲に収める。
        var visible = grid.Surface.VisibleRows;
        foreach (var range in grid.SelectedViewRanges(visible))
        {
            if (providers is null)
            {
                GetChildren();
                providers = [];
            }
            for (var row = range.Start; row < range.End; row++)
                if (ProviderFromPeer(Part(row, -1)) is { } provider) providers.Add(provider);
        }
        return providers?.ToArray() ?? [];
    }

    internal void NotifySelectionModeChanged(bool previouslyMultiple)
    {
        if (detached) return;
        if (ListenerExists(AutomationEvents.PropertyChanged))
            RaisePropertyChangedEvent(SelectionPatternIdentifiers.CanSelectMultipleProperty,
                previouslyMultiple, ((ISelectionProvider)this).CanSelectMultiple);
    }

    internal void NotifySelectionChanged(int previousCount, int primaryRow, int changedRow, bool removed)
    {
        if (detached) return;
        var invalidated = ListenerExists(AutomationEvents.SelectionPatternOnInvalidated);
        var count = grid.SelectedRows.Count;
        if (changedRow < 0 && count != 1)
        {
            if (invalidated) RaiseAutomationEvent(AutomationEvents.SelectionPatternOnInvalidated);
            return;
        }

        var itemEvent = count == 1 ? AutomationEvents.SelectionItemPatternOnElementSelected :
            removed ? AutomationEvents.SelectionItemPatternOnElementRemovedFromSelection :
            AutomationEvents.SelectionItemPatternOnElementAddedToSelection;
        var eventRow = count == 1 ? primaryRow : changedRow;
        var visible = grid.Surface.VisibleRows;
        var rowIsVisible = eventRow >= visible.Start && eventRow < visible.End;
        if (rowIsVisible && ListenerExists(itemEvent))
        {
            GetChildren();
            Part(eventRow, -1).RaiseAutomationEvent(itemEvent);
        }
        if (invalidated && (changedRow < 0 || !rowIsVisible || count == 1 && previousCount > 1))
            RaiseAutomationEvent(AutomationEvents.SelectionPatternOnInvalidated);
    }

    IRawElementProviderSimple IGridProvider.GetItem(int row, int column)
    {
        CheckAttached();
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, grid.RowCount);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(column, grid.Columns.Count);
        var visibleRows = grid.Surface.VisibleRows;
        var visibleColumns = grid.Surface.VisibleColumns;
        if (row < visibleRows.Start || row >= visibleRows.End ||
            column < visibleColumns.Start || column >= visibleColumns.End)
        {
            grid.ScrollIntoView(row, column);
            grid.UpdateLayout();
        }
        GetChildren();
        Part(row, -1).GetChildren();
        return ProviderFromPeer(Part(row, column));
    }

    protected override List<AutomationPeer>? GetChildrenCore()
    {
        if (detached) return null;
        UpdateParts();
        PromoteVisiblePlaceholder();
        var children = new List<AutomationPeer>();
        if (grid.Columns.Count != 0) children.Add(HeaderGroup());
        var group = groups.Start;
        for (var row = rows.Start; row < rows.End; row++)
        {
            while (group < groups.End && grid.RowGroups!.Headers[group].FirstRow <= row)
                children.Add(new GroupHeaderPeer(this, group++, revision));
            children.Add(Part(row, -1));
        }
        while (group < groups.End) children.Add(new GroupHeaderPeer(this, group++, revision));
        if (placeholder is { } virtualRow) children.Add(virtualRow);
        return children;
    }

    internal List<AutomationPeer> Cells(int row)
    {
        UpdateParts();
        var children = new List<AutomationPeer>();
        if (row >= rows.Start && row < rows.End)
            for (var column = columns.Start; column < columns.End; column++)
                children.Add(Part(row, column));
        return children;
    }

    private GridPartPeer Part(int row, int column)
    {
        UpdateParts();
        var key = (row, column);
        if (parts.TryGetValue(key, out var peer)) return peer;
        peer = column < 0 ? new GridRowPeer(this, row, revision) : new GridCellPeer(this, row, column, revision);
        Track(peer);
        if ((row < 0 || row >= rows.Start && row < rows.End) &&
            (column < 0 || column >= columns.Start && column < columns.End))
            parts.Add(key, peer);
        return peer;
    }

    internal void ResetViewport()
    {
        if (detached) return;
        // WPF owns the cached child list. Leave viewport peers lazy when no provider is active.
        if (revision == grid.Revision && rows == grid.Surface.VisibleRows && columns == grid.Surface.VisibleColumns &&
            groups == grid.Surface.VisibleGroups)
            return;
        foreach (var part in parts.Values)
            if (part.IsRow) part.ResetChildrenCache();
        if (columns != grid.Surface.VisibleColumns) headerGroup?.ResetChildrenCache();
        ResetChildrenCache();
    }

    private void UpdateParts()
    {
        var nextRows = grid.Surface.VisibleRows;
        var nextColumns = grid.Surface.VisibleColumns;
        var nextGroups = grid.Surface.VisibleGroups;
        if (revision == grid.Revision && rows == nextRows && columns == nextColumns && groups == nextGroups) return;
        var retained = new Dictionary<(int, int), GridPartPeer>();
        // 表示範囲の移動では重なるピアを再利用できる。リビジョンが変わると、同じインデックスが別の要素を指すことがある。
        if (revision == grid.Revision)
            foreach (var (key, peer) in parts)
            {
                if ((key.Row < 0 || key.Row >= nextRows.Start && key.Row < nextRows.End) &&
                    (key.Column < 0 || key.Column >= nextColumns.Start && key.Column < nextColumns.End))
                    retained.Add(key, peer);
            }
        parts = retained;
        if (revision != grid.Revision) headerGroup = null;
        if (revision != grid.Revision && placeholder is { } obsolete)
        {
            obsolete.Expire();
            placeholder = null;
        }
        revision = grid.Revision;
        rows = nextRows;
        columns = nextColumns;
        groups = nextGroups;
    }

    private sealed class GroupHeaderPeer(FastDataGridAutomationPeer owner, int index, long revision)
        : GridPartPeer(owner, -1, 0, revision), IExpandCollapseProvider, IInvokeProvider
    {
        private FastDataGridGroupHeader Header
        {
            get
            {
                Owner.CheckAttached();
                CheckAvailable();
                return Grid.RowGroups!.Headers[index];
            }
        }

        protected override string GetNameCore() => Header.Title;
        protected override string GetClassNameCore() => "FastDataGridGroupHeader";
        protected override string GetAutomationIdCore() => $"group/{index}";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.HeaderItem;
        protected override Rect GetBoundingRectangleCore()
        {
            _ = Header;
            return Grid.Surface.GroupHeaderBounds(index);
        }
        protected override bool IsContentElementCore() => true;
        public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
        {
            PatternInterface.ExpandCollapse => this,
            PatternInterface.Invoke when Header.SelectionLabel is not null &&
                Grid.SelectionMode == DataGridSelectionMode.Extended => this,
            _ => base.GetPattern(patternInterface)
        };

        ExpandCollapseState IExpandCollapseProvider.ExpandCollapseState =>
            Header.IsExpanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        void IExpandCollapseProvider.Expand() => SetExpanded(true);
        void IExpandCollapseProvider.Collapse() => SetExpanded(false);
        void IInvokeProvider.Invoke()
        {
            _ = Header;
            if (!Grid.IsEnabled) throw new ElementNotEnabledException();
            Grid.SelectGroupRows(index);
        }

        private void SetExpanded(bool expanded)
        {
            _ = Header;
            if (!Grid.IsEnabled) throw new ElementNotEnabledException();
            Grid.SetGroupExpanded(index, expanded);
        }
    }

    private class GridPartPeer(FastDataGridAutomationPeer owner, int row, int column, long revision) : AutomationPeer
    {
        protected FastDataGridAutomationPeer Owner => owner;
        protected FastDataGrid Grid => owner.Grid;
        protected int RowIndex => row;
        protected int ColumnIndex => column;
        protected bool IsCurrent => Grid.Revision == revision;
        internal bool IsRow => column < 0;
        protected virtual void CheckAvailable()
        {
            if (!IsCurrent) throw new ElementNotAvailableException();
        }

        private string RowId => Owner.RowAutomationId(row);
        private string ColumnId => Grid.Columns[column].AutomationId is { Length: > 0 } id
            ? "column-key/" + Uri.EscapeDataString(id) : $"column/{column}";

        protected override string GetAutomationIdCore()
        {
            CheckAvailable();
            return row < 0 ? ColumnId : IsRow ? RowId : $"{RowId}/{ColumnId}";
        }
        protected override string GetNameCore()
        {
            CheckAvailable();
            if (row < 0) return Grid.Columns[column].Header;
            if (!IsRow) return Grid.CellText(row, column);
            return Owner.RowAutomationName(row);
        }

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            row < 0 ? AutomationControlType.HeaderItem : IsRow ? AutomationControlType.DataItem : AutomationControlType.Text;
        protected override string GetClassNameCore() =>
            row < 0 ? "FastDataGridColumnHeader" : IsRow ? "FastDataGridRow" : "FastDataGridCell";
        protected override Rect GetBoundingRectangleCore()
        {
            CheckAvailable();
            return Grid.Surface.Bounds(row, column);
        }
        protected override bool IsOffscreenCore() => GetBoundingRectangleCore().IsEmpty;
        protected override Point GetClickablePointCore() => new(double.NaN, double.NaN);
        protected override List<AutomationPeer>? GetChildrenCore()
        {
            return IsRow && Grid.Revision == revision ? owner.Cells(row) : null;
        }
        protected override bool IsContentElementCore() => row >= 0;
        protected override bool IsControlElementCore() => true;
        protected override bool IsEnabledCore()
        {
            CheckAvailable();
            return Grid.IsEnabled;
        }
        protected override bool IsKeyboardFocusableCore() => false;
        protected override bool HasKeyboardFocusCore() => false;
        protected override bool IsPasswordCore() => false;
        protected override bool IsRequiredForFormCore() => false;
        protected override void SetFocusCore() => throw new InvalidOperationException();
        protected override string GetAcceleratorKeyCore() => "";
        protected override string GetAccessKeyCore() => "";
        protected override string GetHelpTextCore() => "";
        protected override string GetItemStatusCore() => "";
        protected override string GetItemTypeCore() => "";
        protected override AutomationPeer? GetLabeledByCore() => null;
        protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;
        public override object? GetPattern(PatternInterface patternInterface) => null;
    }

    private sealed class GridRowPeer(FastDataGridAutomationPeer owner, int row, long revision, bool virtualized = false)
        : GridPartPeer(owner, row, -1, revision), ISelectionItemProvider, IVirtualizedItemProvider, IScrollItemProvider
    {
        private bool expired;
        internal bool IsVirtual { get; private set; } = virtualized;
        internal int ViewRow => RowIndex;

        public override object? GetPattern(PatternInterface patternInterface)
        {
            CheckAvailable();
            return patternInterface switch
            {
                PatternInterface.SelectionItem or PatternInterface.ScrollItem when !IsVirtual => this,
                PatternInterface.VirtualizedItem when IsVirtual => this,
                _ => base.GetPattern(patternInterface)
            };
        }

        protected override void CheckAvailable()
        {
            if (expired) throw new ElementNotAvailableException();
            base.CheckAvailable();
        }

        internal bool BelongsTo(FastDataGridAutomationPeer owner) => ReferenceEquals(Owner, owner);
        internal void EnsureAvailable() => CheckAvailable();
        internal void Expire() => expired = true;
        internal void Promote() => IsVirtual = false;

        protected override bool IsContentElementCore() => !IsVirtual;
        protected override bool IsControlElementCore() => !IsVirtual;
        protected override List<AutomationPeer>? GetChildrenCore() => IsVirtual ? null : base.GetChildrenCore();

        void IVirtualizedItemProvider.Realize()
        {
            CheckAvailable();
            if (IsVirtual) Owner.RealizeRow(this);
        }

        void IScrollItemProvider.ScrollIntoView()
        {
            CheckAvailable();
            if (!Grid.IsEnabled) throw new ElementNotEnabledException();
            if (IsVirtual || Grid.Surface.ViewportHeight <= 0)
                throw new InvalidOperationException("The row cannot be scrolled into view.");
            Grid.ScrollIntoView(RowIndex);
        }

        bool ISelectionItemProvider.IsSelected
        {
            get { CheckAvailable(); return Grid.IsViewRowSelected(RowIndex); }
        }

        IRawElementProviderSimple ISelectionItemProvider.SelectionContainer
        {
            get { CheckAvailable(); return ProviderFromPeer(Owner); }
        }

        void ISelectionItemProvider.Select()
        {
            VerifySelectionOperation();
            Grid.SelectFromAutomation(RowIndex);
        }

        void ISelectionItemProvider.AddToSelection()
        {
            VerifySelectionOperation();
            Grid.AddToSelectionFromAutomation(RowIndex);
        }

        void ISelectionItemProvider.RemoveFromSelection()
        {
            VerifySelectionOperation();
            Grid.RemoveFromSelectionFromAutomation(RowIndex);
        }

        private void VerifySelectionOperation()
        {
            CheckAvailable();
            if (!Grid.IsEnabled) throw new ElementNotEnabledException();
        }
    }

    private sealed class GridCellPeer(FastDataGridAutomationPeer owner, int row, int column, long revision)
        : GridPartPeer(owner, row, column, revision), ITableItemProvider
    {
        public override object? GetPattern(PatternInterface patternInterface)
        {
            CheckAvailable();
            return patternInterface is PatternInterface.GridItem or PatternInterface.TableItem
                ? this : base.GetPattern(patternInterface);
        }

        int IGridItemProvider.Row { get { CheckAvailable(); return RowIndex; } }
        int IGridItemProvider.Column { get { CheckAvailable(); return ColumnIndex; } }
        int IGridItemProvider.RowSpan { get { CheckAvailable(); return 1; } }
        int IGridItemProvider.ColumnSpan { get { CheckAvailable(); return 1; } }
        IRawElementProviderSimple IGridItemProvider.ContainingGrid { get { CheckAvailable(); return ProviderFromPeer(Owner); } }

        IRawElementProviderSimple[] ITableItemProvider.GetColumnHeaderItems()
        {
            CheckAvailable();
            return Owner.GetColumnHeaderItems(ColumnIndex);
        }

        IRawElementProviderSimple[] ITableItemProvider.GetRowHeaderItems() { CheckAvailable(); return []; }
    }
}



