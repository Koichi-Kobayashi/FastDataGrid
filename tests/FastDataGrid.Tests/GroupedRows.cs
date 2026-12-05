using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Data;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private static async Task GroupedRows()
    {
        var sparse = new RowGroupLayout([new(0, "First", true), new(500_000, "Second", true)], 1_000_000);
        Equal(500_002L, sparse.RowSlot(500_000));
        Equal(new IndexRange(999_990, 1_000_000), sparse.Rows(999_992, 1_000_002));

        var source = new GroupedRowsFixture();
        var grid = new FastDataGrid { ItemsSource = source, RowHeight = 24 };
        grid.Columns.Add(new FastDataGridTextColumn { Header = "Name", Width = 160, Binding = new Binding(".") });
        var window = new Window { Width = 320, Height = 240, Content = grid, ShowInTaskbar = false };
        window.Show();
        try
        {
            await Paint(grid.UpdateLayout);
            Point heading = grid.Surface.TranslatePoint(new Point(20, GridSurface.HeaderHeight + 5), grid);
            Equal(0, grid.HitTestGroupHeader(heading));
            Equal<FastDataGridHit?>(null, grid.HitTestCell(heading));
            var groupCenter = GridSurface.HeaderHeight + grid.RowHeight / 2;
            Equal(false, grid.Surface.HitGroupSelection(0, new Point(38, groupCenter)));
            Equal(true, grid.Surface.HitGroupSelection(0, new Point(75, groupCenter)));
            Equal(false, grid.Surface.HitGroupSelection(0, new Point(250, groupCenter)));
            Equal(24d, grid.GetRowVerticalOffset(0));
            Equal(96d, grid.GetRowVerticalOffset(2));
            Equal((0, 3), grid.GetVisibleRowRange());
            grid.SelectedIndex = 2;

            var peer = (FastDataGridAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(grid);
            var first = GroupPattern();
            Equal(ExpandCollapseState.Expanded, first.ExpandCollapseState);
            first.Collapse();
            await Paint(grid.UpdateLayout);
            Equal(1, grid.RowCount);
            Equal(0, grid.SelectedIndex);
            Equal("third", grid.SelectedItem);
            Equal(48d, grid.GetRowVerticalOffset(0));
            Equal(ExpandCollapseState.Collapsed, GroupPattern().ExpandCollapseState);
            GroupPattern().Expand();
            Equal(3, grid.RowCount);
            Equal(2, grid.SelectedIndex);
            grid.SetGroupExpanded(0, false);
            ((IInvokeProvider)FirstPeer().GetPattern(PatternInterface.Invoke)!).Invoke();
            Equal(3, grid.RowCount);
            Equal(2, grid.SelectedItems.Count);
            Equal("first", grid.SelectedItem);

            AutomationPeer FirstPeer() => peer.GetChildren()!.Single(child => child.GetName() == "First");
            IExpandCollapseProvider GroupPattern() => (IExpandCollapseProvider)FirstPeer()
                .GetPattern(PatternInterface.ExpandCollapse)!;
        }
        finally { window.Close(); }
    }

    private sealed class GroupedRowsFixture : IReadOnlyList<string>, IFastDataGridGroupedItems, INotifyCollectionChanged
    {
        private static readonly string[] AllRows = ["first", "second", "third"];
        private static readonly string[] FirstRows = ["first", "second"];
        private bool expanded = true;
        public int Count => expanded ? AllRows.Length : 1;
        public string this[int index] => AllRows[expanded ? index : index + 2];
        public IReadOnlyList<FastDataGridGroupHeader> GroupHeaders =>
            [new(0, "First", expanded) { SelectionLabel = "(2)" }, new(expanded ? 2 : 0, "Second", true)];
        public event NotifyCollectionChangedEventHandler? CollectionChanged;

        public void SetGroupExpanded(int groupIndex, bool isExpanded)
        {
            Equal(0, groupIndex);
            expanded = isExpanded;
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(
                expanded ? NotifyCollectionChangedAction.Add : NotifyCollectionChangedAction.Remove, FirstRows, 0));
        }

        public IEnumerator<string> GetEnumerator() => AllRows.Skip(expanded ? 0 : 2).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
