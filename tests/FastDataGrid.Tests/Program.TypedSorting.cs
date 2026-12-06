using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private sealed record KeyedRow<T>(T Key);

    private static async Task TypedSorting()
    {
        var values = new int?[] { 0, 2, null, -1, 2, int.MinValue, int.MaxValue, 0 };
        await CompareTypedOrder([0, 2, -1, 2, int.MinValue, int.MaxValue], 1_000);
        await CompareTypedOrder([0L, long.MinValue, 2L, long.MaxValue], 1_000);
        await CompareTypedOrder([0d, double.NaN, 2d, -0d, double.NegativeInfinity, double.PositiveInfinity], 65_545);
        await CompareTypedOrder([0m, 2m, -1.5m, decimal.MinValue, decimal.MaxValue], 1_000);
        await CompareTypedOrder([DateTime.MinValue, new DateTime(73, DateTimeKind.Utc),
            new DateTime(73, DateTimeKind.Local), DateTime.MaxValue], 1_000);
        await CompareTypedOrder(values, 8_195);

        var row = new KeyedRow<int>(42);
        var column = new FastDataGridTextColumn { Binding = new Binding(nameof(KeyedRow<int>.Key)) };
        Equal<Type?>(typeof(KeyedRow<int>), IndexedItems.GetSealedRowType(new[] { row }));
        Equal<Type?>(typeof(KeyedRow<int>), IndexedItems.GetSealedRowType(new List<KeyedRow<int>> { row }));
        Equal<Type?>(typeof(KeyedRow<int>), IndexedItems.GetSealedRowType(new ObservableCollection<KeyedRow<int>> { row }));
        Equal<Type?>(null, IndexedItems.GetSealedRowType(new object[] { row }));
        Equal<SortKeySnapshot?>(null, column.TryCreateTypedSortKeys(typeof(KeyedRow<string>), 1));
        column.SortKeySelector = _ => 0;
        Equal<SortKeySnapshot?>(null, column.TryCreateTypedSortKeys(typeof(KeyedRow<int>), 1));
        column.SortKeySelector = null;

        using var cancellation = new CancellationTokenSource();
        var cancellationRow = new CancelingKeyRow(cancellation);
        var grid = new FastDataGrid { ItemsSource = new[] { cancellationRow, new CancelingKeyRow(cancellation) } };
        grid.Columns.Add(column);
        Equal(true, column.TryCreateTypedSortKeys(typeof(CancelingKeyRow), 2) is not null);
        Equal(false, await grid.SortAsync(column, ListSortDirection.Ascending, cancellation.Token));
        Equal(1, cancellationRow.Reads);
        Equal<ListSortDirection?>(null, grid.SortDirection);
        Equal(false, grid.IsSorting);

        var changing = new MutableKeyRow(0);
        var mutableRows = Enumerable.Range(0, 8_192).Select(index => new MutableKeyRow(index)).ToArray();
        mutableRows[0] = changing;
        grid.ItemsSource = mutableRows;
        Equal(true, await grid.SortAsync(column, ListSortDirection.Ascending));
        changing.Key = 10_000;
        Equal(true, await grid.SortAsync(column, ListSortDirection.Descending));
        Equal(true, ReferenceEquals(changing, grid.Row(0)));
        Equal(0, grid.ViewIndex(0));
    }

    private static async Task CompareTypedOrder<T>(T[] values, int count)
    {
        var rows = Enumerable.Range(0, count)
            .Select(index => index % 13 == 1 ? null : new KeyedRow<T>(values[index % values.Length])).ToArray();
        var grid = new FastDataGrid { ItemsSource = rows };
        var column = new FastDataGridTextColumn { Binding = new Binding(nameof(KeyedRow<T>.Key)) };
        grid.Columns.Add(column);
        grid.SelectedIndex = 5;
        var selected = grid.SelectedItem;
        var rowType = IndexedItems.GetSealedRowType(rows);
        Equal(true, column.TryCreateTypedSortKeys(rowType, 1) is not null);
        var asc = ListSortDirection.Ascending;
        var desc = ListSortDirection.Descending;
        // Compare against the boxed path, including the order among null rows and equal keys.
        Equal(true, await grid.SortCoreAsync(column, asc, default, useTypedSortKeys: false));
        var ascending = Enumerable.Range(0, count).Select(grid.SourceIndex).ToArray();
        Equal(true, await grid.SortCoreAsync(column, desc, default, useTypedSortKeys: false));
        var descending = Enumerable.Range(0, count).Select(grid.SourceIndex).ToArray();

        grid.ClearSort();
        Equal(true, await grid.SortAsync(column, asc));
        Equal(true, ascending.SequenceEqual(Enumerable.Range(0, count).Select(grid.SourceIndex)));
        Equal(true, await grid.SortAsync(column, desc));
        Equal(true, descending.SequenceEqual(Enumerable.Range(0, count).Select(grid.SourceIndex)));
        Equal(true, descending.Select(grid.ViewIndex).SequenceEqual(Enumerable.Range(0, count)));
        Equal(true, ReferenceEquals(selected, grid.SelectedItem));
    }

    private sealed class CancelingKeyRow(CancellationTokenSource cancellation)
    {
        internal int Reads { get; private set; }
        public int Key
        {
            get
            {
                Reads++;
                cancellation.Cancel();
                return 0;
            }
        }
    }

    private sealed class MutableKeyRow(int key)
    {
        public int Key { get; set; } = key;
    }
}
