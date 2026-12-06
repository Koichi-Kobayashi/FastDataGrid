using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Threading;

namespace FastDataGrid;

public sealed partial class FastDataGrid
{
    internal IStudySortPlan? StudyPlan { get; set; }
}

internal interface IStudySortPlan
{
    bool CanUse(object? source, FastDataGridColumn column);
    Task<IStudyKeys> Snapshot(int count, IIndexedItems items, CancellationToken token);
    void Commit(IStudyKeys keys, RowOrder order);
}

internal interface IStudyKeys
{
    RowOrder Calculate(RowOrder? previous, ListSortDirection previousDirection, ListSortDirection direction,
        CancellationToken token);
}

internal sealed class StudySortPlan<T>(StudyRow<T>[] source, FastDataGridTextColumn column) : IStudySortPlan
{
    private TypedRowOrder<T>? last;

    public bool CanUse(object? items, FastDataGridColumn candidate) =>
        ReferenceEquals(source, items) && ReferenceEquals(column, candidate) &&
        column.ValueSelector is null && column.SortKeySelector is null && column.Binding?.Path?.Path == "Key";

    public async Task<IStudyKeys> Snapshot(int count, IIndexedItems items, CancellationToken token)
    {
        var values = GC.AllocateUninitializedArray<T>(count);
        long slice = Stopwatch.GetTimestamp();
        for (int row = 0; row < count; row++)
        {
            token.ThrowIfCancellationRequested();
            values[row] = ((StudyRow<T>)items[row]!).Key;
            if ((row & 127) == 127 && Stopwatch.GetElapsedTime(slice).TotalMilliseconds >= 4)
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                slice = Stopwatch.GetTimestamp();
            }
        }
        return new Keys(values, last);
    }

    public void Commit(IStudyKeys keys, RowOrder order)
    {
        if (((Keys)keys).Result is { } result && ReferenceEquals(order, result.Published))
            last = result;
    }

    private sealed class Keys(T[] values, TypedRowOrder<T>? cached) : IStudyKeys
    {
        internal TypedRowOrder<T>? Result { get; private set; }

        public RowOrder Calculate(RowOrder? previous, ListSortDirection previousDirection, ListSortDirection direction,
            CancellationToken token)
        {
            Result = (cached is not null && ReferenceEquals(previous, cached.Published)
                ? cached.ReorderIfSorted(values, previousDirection, direction, token) : null)
                ?? TypedRowOrder<T>.Build(values, direction, token);
            return Result.Published;
        }
    }
}
