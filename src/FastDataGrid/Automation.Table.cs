using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace FastDataGrid;

internal sealed partial class FastDataGridAutomationPeer
{
    private GridHeadersPeer? headerGroup;

    RowOrColumnMajor ITableProvider.RowOrColumnMajor
    {
        get { CheckAttached(); return RowOrColumnMajor.RowMajor; }
    }

    IRawElementProviderSimple[] ITableProvider.GetColumnHeaders()
    {
        CheckAttached();
        if (Grid.Columns.Count == 0) return [];
        GetChildren();
        return HeaderGroup().GetAllProviders();
    }

    IRawElementProviderSimple[] ITableProvider.GetRowHeaders() { CheckAttached(); return []; }

    private GridHeadersPeer HeaderGroup()
    {
        if (headerGroup is not null) return headerGroup;
        headerGroup = new(this, revision);
        Track(headerGroup);
        return headerGroup;
    }

    private IRawElementProviderSimple[] GetColumnHeaderItems(int column)
    {
        GetChildren();
        return HeaderGroup().GetProvider(column) is { } provider ? [provider] : [];
    }

    private sealed class GridHeadersPeer(FastDataGridAutomationPeer owner, long revision)
        : GridPartPeer(owner, -1, -1, revision)
    {
        private readonly Dictionary<int, GridPartPeer> headers = [];
        private readonly SortedSet<int> requested = [];
        private bool includeAll;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Header;
        protected override string GetClassNameCore() => "FastDataGridColumnHeaders";
        protected override string GetAutomationIdCore() { CheckAvailable(); return "column-headers"; }
        protected override string GetNameCore()
        {
            CheckAvailable();
            return Grid.Culture.TwoLetterISOLanguageName == "ja" ? "列見出し" : "Column headers";
        }

        protected override List<AutomationPeer>? GetChildrenCore()
        {
            if (!IsCurrent) return null;
            var children = new List<AutomationPeer>();
            var visible = includeAll ? new IndexRange(0, Grid.Columns.Count) : Grid.Surface.VisibleColumns;
            if (requested.Count != 0 && visible.Start > 0)
                foreach (var index in requested.GetViewBetween(0, visible.Start - 1))
                    children.Add(Header(index));
            for (var index = visible.Start; index < visible.End; index++)
                children.Add(Header(index));
            if (requested.Count != 0 && visible.End < Grid.Columns.Count)
                foreach (var index in requested.GetViewBetween(visible.End, Grid.Columns.Count - 1))
                    children.Add(Header(index));
            return children;
        }

        private GridPartPeer Header(int index)
        {
            if (headers.TryGetValue(index, out var peer)) return peer;
            peer = new GridColumnHeaderPeer(Owner, index, Grid.Revision);
            headers.Add(index, peer);
            Owner.Track(peer);
            return peer;
        }

        internal IRawElementProviderSimple? GetProvider(int index)
        {
            // Connect an explicitly requested offscreen header to the raw tree before returning its provider.
            var visible = Grid.Surface.VisibleColumns;
            if (!includeAll && (index < visible.Start || index >= visible.End) && requested.Add(index))
                ResetChildrenCache();
            GetChildren();
            return ProviderFromPeer(Header(index));
        }

        internal IRawElementProviderSimple[] GetAllProviders()
        {
            if (!includeAll)
            {
                includeAll = true;
                requested.Clear();
                ResetChildrenCache();
            }
            var children = GetChildren();
            var providers = new List<IRawElementProviderSimple>(children.Count);
            foreach (var child in children)
                if (ProviderFromPeer(child) is { } provider) providers.Add(provider);
            return providers.ToArray();
        }
    }

    private sealed class GridColumnHeaderPeer(FastDataGridAutomationPeer owner, int column, long revision)
        : GridPartPeer(owner, -1, column, revision)
    {
        protected override bool IsControlElementCore()
        {
            var visible = Grid.Surface.VisibleColumns;
            return ColumnIndex >= visible.Start && ColumnIndex < visible.End;
        }
    }
}
