namespace FastDataGrid;

/// <summary>A column's stable AutomationId and its width in device-independent units.</summary>
public sealed record FastDataGridColumnState(string Id, double Width);

public sealed partial class FastDataGrid
{
    /// <summary>Captures the current display order and widths of columns with unique, nonblank IDs.</summary>
    public FastDataGridColumnState[] CaptureColumnLayout()
    {
        VerifyAccess();
        return ColumnsWithUniqueIds().Select(column => new FastDataGridColumnState(column.AutomationId, column.Width)).ToArray();
    }

    /// <summary>Restores matched columns within their current slots and applies valid saved widths.</summary>
    public void RestoreColumnLayout(IEnumerable<FastDataGridColumnState> layout)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(layout);
        var saved = layout
            .Where(state => state is not null && !string.IsNullOrWhiteSpace(state.Id))
            .GroupBy(state => state.Id, StringComparer.Ordinal)
            .Where(group => group.Count() == 1)
            .Select(group => group.First()).ToArray();
        if (saved.Length == 0) return;

        EndColumnResize();
        CancelColumnHeaderPress();
        var columnsById = ColumnsWithUniqueIds().ToDictionary(column => column.AutomationId, StringComparer.Ordinal);
        var matches = saved.Where(state => columnsById.ContainsKey(state.Id))
            .Select(state => (Column: columnsById[state.Id], state.Width)).ToArray();
        if (matches.Length == 0) return;

        var matchedColumns = matches.Select(match => match.Column).ToHashSet(ReferenceEqualityComparer.Instance);
        // Refill only matched slots so columns added since the layout was saved keep their positions.
        var target = Columns.ToArray();
        var next = 0;
        for (var i = 0; i < target.Length; i++)
            if (matchedColumns.Contains(target[i]))
                target[i] = matches[next++].Column;

        for (var i = 0; i < target.Length; i++)
        {
            if (ReferenceEquals(Columns[i], target[i])) continue;
            var from = i + 1;
            while (!ReferenceEquals(Columns[from], target[i])) from++;
            Columns.Move(from, i);
        }

        foreach (var (column, width) in matches)
            if (FastDataGridColumn.IsValidWidth(width))
                column.Width = width;
    }

    private IEnumerable<FastDataGridColumn> ColumnsWithUniqueIds() => Columns
        .Where(column => !string.IsNullOrWhiteSpace(column.AutomationId))
        .GroupBy(column => column.AutomationId, StringComparer.Ordinal)
        .Where(group => group.Count() == 1)
        .Select(group => group.First());
}
