namespace FastDataGrid;

internal readonly record struct IndexRange(int Start, int End)
{
    internal static IndexRange Rows(int count, double offset, double height, double rowHeight)
    {
        // 上下端で一部だけ見える行も含め、描画ループで使う End は範囲に含めない。
        var start = (int)Math.Min(count, Math.Floor(offset / rowHeight));
        return height <= 0 ? new(start, start) :
            new(start, (int)Math.Min(count, Math.Ceiling((offset + height) / rowHeight)));
    }
}

internal sealed class ColumnLayout
{
    // 列境界の累積座標を保持し、ヒットテストと表示範囲の特定に同じ O(log n) の検索を使う。
    private readonly List<double> edges = [0];
    internal double Extent => edges[^1];
    internal double Start(int column) => edges[column];

    internal void Reset(IList<FastDataGridColumn> columns)
    {
        edges.Clear();
        edges.EnsureCapacity(columns.Count + 1);
        edges.Add(0);
        foreach (var column in columns)
            Append(column.Width);
    }

    internal void Append(double width) => edges.Add(edges[^1] + width);

    internal int Hit(double position)
    {
        if (position < 0 || position >= Extent) return -1;
        var index = edges.BinarySearch(position);
        return index >= 0 ? index : ~index - 1;
    }

    internal int InsertionSlot(double position)
    {
        if (position <= 0) return 0;
        if (position >= Extent) return edges.Count - 1;
        var column = Hit(position);
        return position - edges[column] < (edges[column + 1] - edges[column]) / 2 ? column : column + 1;
    }

    internal IndexRange Visible(double offset, double width)
    {
        var start = Hit(offset);
        if (start < 0 || width <= 0) return default;
        var index = edges.BinarySearch(offset + width);
        return new(start, Math.Min(edges.Count - 1, index >= 0 ? index : ~index));
    }
}


