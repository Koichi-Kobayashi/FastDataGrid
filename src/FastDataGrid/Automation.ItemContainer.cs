using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Provider;

namespace FastDataGrid;

internal sealed partial class FastDataGridAutomationPeer
{
    // A single offscreen row is connected to WPF's raw tree so its provider can cross process boundaries.
    private GridRowPeer? placeholder;

    IRawElementProviderSimple? IItemContainerProvider.FindItemByProperty(
        IRawElementProviderSimple? startAfter, int propertyId, object? value)
    {
        CheckAttached();
        UpdateParts();
        var start = 0;
        if (startAfter is not null)
        {
            if (PeerFromProvider(startAfter) is not GridRowPeer row || !row.BelongsTo(this))
                throw new ArgumentException("StartAfter must be a row from this grid.", nameof(startAfter));
            row.EnsureAvailable();
            start = row.ViewRow + 1;
        }

        var requestRevision = Grid.Revision;
        var viewRow = FindRow(start, propertyId, value);
        if (Grid.Revision != requestRevision) throw new ElementNotAvailableException();
        if (viewRow < 0 || viewRow >= Grid.RowCount) return null;

        var visible = Grid.Surface.VisibleRows;
        if (viewRow >= visible.Start && viewRow < visible.End)
        {
            if (placeholder is not null) ReplacePlaceholder(null);
            GetChildren();
            return ProviderFromPeer(Part(viewRow, -1));
        }

        if (placeholder is not { ViewRow: var requested } || requested != viewRow)
            ReplacePlaceholder(new GridRowPeer(this, viewRow, requestRevision, virtualized: true));
        return ProviderFromPeer(placeholder!);
    }

    private void ReplacePlaceholder(GridRowPeer? row)
    {
        placeholder?.Expire();
        placeholder = row;
        if (row is not null) Track(row);
        ResetChildrenCache();
    }

    private void PromoteVisiblePlaceholder()
    {
        if (placeholder is not { } row || row.ViewRow < rows.Start || row.ViewRow >= rows.End) return;
        // Preserve the provider already held by the client when the row enters the visible tree.
        row.Promote();
        parts[(row.ViewRow, -1)] = row;
        placeholder = null;
    }

    private void RealizeRow(GridRowPeer row)
    {
        Grid.ScrollIntoView(row.ViewRow);
        Grid.UpdateLayout();
        GetChildren();
        if (row.IsVirtual) throw new ElementNotAvailableException();
    }

    private int FindRow(int start, int propertyId, object? value)
    {
        if (propertyId == 0) return start;
        if (propertyId == AutomationElementIdentifiers.AutomationIdProperty.Id && value is string id)
            return FindById(start, id);
        if (propertyId == AutomationElementIdentifiers.NameProperty.Id && value is string name)
        {
            var separator = name.LastIndexOf(' ');
            if (separator < 0 || !int.TryParse(name.AsSpan(separator + 1), NumberStyles.None, Grid.Culture, out var number))
                return -1;
            var view = number - 1;
            return view >= start && view < Grid.RowCount && RowAutomationName(view) == name ? view : -1;
        }
        if (propertyId == SelectionItemPatternIdentifiers.IsSelectedProperty.Id && value is bool selected)
            return FindBySelection(start, selected);
        throw new ArgumentException("Use AutomationId, Name, IsSelected, or property ID 0.", nameof(propertyId));
    }

    private int FindById(int start, string id)
    {
        if (id.StartsWith("row/", StringComparison.Ordinal) &&
            int.TryParse(id.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var source))
            return MatchAtSource(start, source, id);

        if (!id.StartsWith("row-key/", StringComparison.Ordinal) || Grid.RowAutomationIdSelector is not { } selector)
            return -1;
        var encodedKey = id[8..];
        var key = Uri.UnescapeDataString(encodedKey);
        if (Grid.RowAutomationIdLookup is { } lookup)
            return MatchAtSource(start, lookup(key), id);
        // Compare decoded keys so the fallback scan avoids escaping every candidate ID.
        if (key.Length == 0 || Uri.EscapeDataString(key) != encodedKey) return -1;

        // URI escaping replaces malformed UTF-16 with U+FFFD. Preserve those existing IDs as well.
        var canMatchMalformedKey = key.Contains('\uFFFD');
        for (var view = start; view < Grid.RowCount; view++)
            if (selector(Grid.Row(view)) is { Length: > 0 } candidate &&
                (candidate == key || canMatchMalformedKey && MatchesUriRunes(candidate, key)))
                return view;
        return -1;
    }

    private static bool MatchesUriRunes(string candidate, string key)
    {
        if (candidate.Length != key.Length) return false;
        var expected = key.EnumerateRunes();
        foreach (var rune in candidate.EnumerateRunes())
            if (!expected.MoveNext() || rune != expected.Current) return false;
        return !expected.MoveNext();
    }

    private int MatchAtSource(int start, int source, string id)
    {
        if (source < 0 || source >= Grid.RowCount) return -1;
        var view = Grid.ViewIndex(source);
        return view >= start && RowAutomationId(view) == id ? view : -1;
    }

    private int FindBySelection(int start, bool selected)
    {
        if (start >= Grid.RowCount || (selected ? Grid.SelectedRows.Count == 0 : Grid.SelectedRows.Count == Grid.RowCount))
            return -1;
        if (Grid.IsViewRowSelected(start) == selected) return start;
        foreach (var range in Grid.SelectedViewRanges(new(start, Grid.RowCount)))
        {
            if (selected) return range.Start;
            if (start < range.Start) return start;
            start = range.End;
        }
        return !selected && start < Grid.RowCount ? start : -1;
    }

    private string RowAutomationId(int view) =>
        Grid.RowAutomationIdSelector?.Invoke(Grid.Row(view)) is { Length: > 0 } id
            ? "row-key/" + Uri.EscapeDataString(id) : "row/" + Grid.SourceIndex(view).ToString(CultureInfo.InvariantCulture);

    private string RowAutomationName(int view) =>
        string.Format(Grid.Culture, Grid.Culture.TwoLetterISOLanguageName == "ja" ? "行 {0}" : "Row {0}", view + 1);
}
