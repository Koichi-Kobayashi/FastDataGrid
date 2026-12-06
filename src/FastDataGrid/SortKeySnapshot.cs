using System.ComponentModel;
using System.Globalization;

namespace FastDataGrid;

internal abstract class SortKeySnapshot
{
    internal abstract void Read(int index, object? row);

    internal abstract RowOrder Order(RowOrder? previous, ListSortDirection previousDirection,
        ListSortDirection direction, CancellationToken token);
}

internal sealed class ObjectSortKeySnapshot(int count, Func<object?, object?> getter, CultureInfo culture,
    bool useCollationKeys) : SortKeySnapshot
{
    private readonly object?[] keys = new object?[count];

    internal override void Read(int index, object? row) => keys[index] = RowOrder.SnapshotKey(getter(row), culture);

    internal override RowOrder Order(RowOrder? previous, ListSortDirection previousDirection,
        ListSortDirection direction, CancellationToken token) =>
        previous?.ReorderIfSorted(keys, culture.CompareInfo, previousDirection, direction, token)
        ?? RowOrder.Build(keys, culture.CompareInfo, direction, token, useCollationKeys);
}

internal sealed class TypedSortKeySnapshot<TRow, TValue>(int count, Func<TRow, TValue> getter) : SortKeySnapshot
    where TRow : class
{
    private readonly TValue[] keys = new TValue[count];
    private bool[]? nullRows;

    internal override void Read(int index, object? row)
    {
        if (row is null)
        {
            // Nullable<T> can store a missing row directly. Other keys need to distinguish it from default(T).
            if (default(TValue) is not null)
                (nullRows ??= new bool[keys.Length])[index] = true;
            return;
        }
        keys[index] = getter((TRow)row);
    }

    internal override RowOrder Order(RowOrder? previous, ListSortDirection previousDirection,
        ListSortDirection direction, CancellationToken token) =>
        previous?.ReorderTypedIfSorted(keys, nullRows, previousDirection, direction, token)
        ?? RowOrder.BuildTyped(keys, nullRows, direction, token);
}
