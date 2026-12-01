namespace FastDataGrid;

internal sealed class RowSelection
{
    private List<IndexRange> ranges = [];
    internal int Count { get; private set; }
    internal int First => Count == 0 ? -1 : ranges[0].Start;

    internal bool Contains(int row)
    {
        var index = FirstRangeAfter(row);
        return index < ranges.Count && ranges[index].Start <= row;
    }

    internal int RowAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
        foreach (var range in ranges)
        {
            var length = range.End - range.Start;
            if (index < length) return range.Start + index;
            index -= length;
        }
        throw new InvalidOperationException();
    }

    internal IEnumerable<IndexRange> Intersect(IndexRange viewport)
    {
        for (var i = FirstRangeAfter(viewport.Start); i < ranges.Count; i++)
        {
            var range = ranges[i];
            if (range.Start >= viewport.End) yield break;
            yield return new(Math.Max(range.Start, viewport.Start), Math.Min(range.End, viewport.End));
        }
    }

    internal bool Replace(IndexRange range)
    {
        var count = range.End - range.Start;
        if (count == 0 && Count == 0 || ranges.Count == 1 && ranges[0] == range) return false;
        ranges.Clear();
        if (count != 0) ranges.Add(range);
        Count = count;
        return true;
    }

    internal bool Add(IndexRange range)
    {
        var index = FirstRangeAfter(range.Start - 1);
        var end = index;
        var merged = range;
        var replacedCount = 0;
        while (end < ranges.Count && ranges[end].Start <= merged.End)
        {
            var current = ranges[end++];
            merged = new(Math.Min(merged.Start, current.Start), Math.Max(merged.End, current.End));
            replacedCount += current.End - current.Start;
        }
        var addedCount = merged.End - merged.Start - replacedCount;
        if (addedCount == 0) return false;
        ranges.RemoveRange(index, end - index);
        ranges.Insert(index, merged);
        Count += addedCount;
        return true;
    }

    internal void Toggle(int row)
    {
        var index = FirstRangeAfter(row);
        if (index == ranges.Count || ranges[index].Start > row)
        {
            Add(new(row, row + 1));
            return;
        }
        var range = ranges[index];
        ranges.RemoveAt(index);
        if (row + 1 < range.End) ranges.Insert(index, new(row + 1, range.End));
        if (range.Start < row) ranges.Insert(index, new(range.Start, row));
        Count--;
    }

    // Remap surviving source slots. Newly inserted and replacement slots start unselected.
    internal void Splice(int start, int removed, int inserted, int oldCount)
    {
        if (Count == 0) return;
        var next = new List<IndexRange>();
        AppendSegment(next, 0, start, 0);
        AppendSegment(next, start + removed, oldCount, inserted - removed);
        SetRanges(next);
    }

    internal void Move(int oldStart, int newStart, int length, int count)
    {
        if (Count == 0 || oldStart == newStart) return;
        var next = new List<IndexRange>();
        AppendSegment(next, 0, Math.Min(oldStart, newStart), 0);
        if (oldStart < newStart)
        {
            AppendSegment(next, oldStart + length, newStart + length, -length);
            AppendSegment(next, oldStart, oldStart + length, newStart - oldStart);
        }
        else
        {
            AppendSegment(next, oldStart, oldStart + length, newStart - oldStart);
            AppendSegment(next, newStart, oldStart, length);
        }
        AppendSegment(next, Math.Max(oldStart, newStart) + length, count, 0);
        SetRanges(next);
    }

    private void AppendSegment(List<IndexRange> next, int start, int end, int shift)
    {
        if (start == end) return;
        foreach (var range in Intersect(new(start, end)))
        {
            var mapped = new IndexRange(range.Start + shift, range.End + shift);
            if (next.Count != 0 && next[^1].End == mapped.Start)
                next[^1] = new(next[^1].Start, mapped.End);
            else
                next.Add(mapped);
        }
    }

    private void SetRanges(List<IndexRange> next)
    {
        ranges = next;
        Count = 0;
        foreach (var range in ranges)
            Count += range.End - range.Start;
    }

    private int FirstRangeAfter(int row)
    {
        var lo = 0;
        var hi = ranges.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (ranges[mid].End <= row) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}
