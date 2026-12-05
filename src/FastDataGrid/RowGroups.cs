using System.Windows;

namespace FastDataGrid;

/// <summary>A group heading before a row in the current visible item source.</summary>
public sealed record FastDataGridGroupHeader(int FirstRow, string Title, bool IsExpanded, int Depth = 0)
{
    /// <summary>指定すると、見出しにこのグループの行を一括選択するボタンを表示します。</summary>
    public string? SelectionLabel { get; init; }
}

/// <summary>
/// Supplies group headings separately from the visible data rows. Update both projections
/// before notifying the grid of a collection change. The source owns the expansion state.
/// </summary>
public interface IFastDataGridGroupedItems
{
    IReadOnlyList<FastDataGridGroupHeader> GroupHeaders { get; }
    void SetGroupExpanded(int groupIndex, bool isExpanded);
}

internal sealed class RowGroupLayout
{
    private readonly long[] slots;
    private readonly int rowCount;
    internal FastDataGridGroupHeader[] Headers { get; }

    internal RowGroupLayout(IReadOnlyList<FastDataGridGroupHeader> headers, int rowCount)
    {
        this.rowCount = rowCount;
        // 見出しの位置だけを記録し、スクロール時に一覧全件をたどらずに行へ変換する。
        Headers = headers.ToArray();
        slots = new long[Headers.Length];
        int last = 0;
        for (int index = 0; index < Headers.Length; index++)
        {
            var header = Headers[index];
            if (header.FirstRow < last || header.FirstRow > rowCount || header.Depth < 0)
                throw new ArgumentException("Group headings must use ascending visible row indices.", nameof(headers));
            last = header.FirstRow;
            slots[index] = (long)last + index;
        }
    }

    internal long SlotCount => (long)rowCount + Headers.Length;
    internal long HeaderSlot(int index) => slots[index];
    internal long RowSlot(int row) => (long)row + LastHeaderBeforeRow(row) + 1;

    internal int LastHeaderBeforeRow(int row)
    {
        int start = 0, end = Headers.Length;
        while (start < end)
        {
            int middle = start + (end - start) / 2;
            if (Headers[middle].FirstRow <= row) start = middle + 1;
            else end = middle;
        }
        return start - 1;
    }

    internal int HeaderAt(long slot)
    {
        int index = LowerBound(slot);
        return index < slots.Length && slots[index] == slot ? index : -1;
    }

    internal int RowAt(long slot)
    {
        if (slot < 0 || slot >= SlotCount || HeaderAt(slot) >= 0) return -1;
        return RowBoundary(slot);
    }

    internal IndexRange Rows(long start, long end) => new(RowBoundary(start), RowBoundary(end));
    internal IndexRange Headings(long start, long end) => new(LowerBound(start), LowerBound(end));

    private int RowBoundary(long slot)
    {
        slot = Math.Clamp(slot, 0, SlotCount);
        return (int)(slot - LowerBound(slot));
    }

    private int LowerBound(long slot)
    {
        int start = 0, end = slots.Length;
        while (start < end)
        {
            int middle = start + (end - start) / 2;
            if (slots[middle] < slot) start = middle + 1;
            else end = middle;
        }
        return start;
    }
}

public sealed partial class FastDataGrid
{
    internal RowGroupLayout? RowGroups { get; private set; }
    private int keyboardGroup = -1;
    internal int FocusedGroup => IsKeyboardFocusWithin ? keyboardGroup : -1;

    private void UpdateRowGroups()
    {
        RowGroups = ItemsSource is IFastDataGridGroupedItems { GroupHeaders: { Count: > 0 } headings }
            ? new RowGroupLayout(headings, RowCount) : null;
        if (keyboardGroup >= (RowGroups?.Headers.Length ?? 0)) keyboardGroup = -1;
    }

    /// <summary>Returns the first visible data row and the exclusive end, omitting group headings.</summary>
    public (int Start, int End) GetVisibleRowRange()
    {
        var rows = surface.VisibleRows;
        return (rows.Start, rows.End);
    }

    /// <summary>Returns the content offset of a data row, including preceding group headings.</summary>
    public double GetRowVerticalOffset(int rowIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rowIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(rowIndex, RowCount);
        return RowTop(rowIndex);
    }

    internal double RowTop(int row) => (RowGroups?.RowSlot(row) ?? row) * RowHeight;

    /// <summary>Returns the heading index at the supplied grid coordinate, or -1.</summary>
    public int HitTestGroupHeader(Point point) => surface.HitGroupHeader(TranslatePoint(point, surface));

    /// <summary>Asks the grouped source to change a heading's expansion state.</summary>
    public void SetGroupExpanded(int groupIndex, bool isExpanded)
    {
        VerifyAccess();
        ArgumentOutOfRangeException.ThrowIfNegative(groupIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(groupIndex, RowGroups?.Headers.Length ?? 0);
        if (RowGroups!.Headers[groupIndex].IsExpanded != isExpanded)
            ((IFastDataGridGroupedItems)ItemsSource!).SetGroupExpanded(groupIndex, isExpanded);
    }

    internal bool SelectGroupRows(int group)
    {
        if (SelectionMode != System.Windows.Controls.DataGridSelectionMode.Extended ||
            RowGroups is not { } layout || layout.Headers[group].SelectionLabel is null) return false;
        if (!layout.Headers[group].IsExpanded) SetGroupExpanded(group, true);
        if (RowGroups is not { } expanded || group >= expanded.Headers.Length) return true;
        var heading = expanded.Headers[group];
        int next = group + 1;
        while (next < expanded.Headers.Length && expanded.Headers[next].Depth > heading.Depth) next++;
        int end = next < expanded.Headers.Length ? expanded.Headers[next].FirstRow : RowCount;
        if (end <= heading.FirstRow) return true;

        // グループ化中はソース順と表示順が一致するため、行の列挙を避けて範囲として選ぶ。
        var previous = selection.Count;
        var changed = selection.Replace(new(heading.FirstRow, end));
        currentIndex = anchorIndex = heading.FirstRow;
        PublishSelection(previous, changed, currentIndex);
        return true;
    }
}
