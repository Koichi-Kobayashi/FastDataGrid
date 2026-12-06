using System.ComponentModel;
using FastDataGrid;

internal static class Verification
{
    internal static async Task Run()
    {
        foreach (var kind in Enum.GetValues<KeyKind>())
            foreach (int count in new[] { 0, 1, 1_000, 8_191, 8_192, 10_000, 65_535, 65_536, 100_000, 1_000_000 })
                StudyData.Dispatch(kind, new CheckOrder(count));
        CheckUnsupportedKeys();
        await CheckCancellation(1_000);
        await CheckCancellation(100_000);
        Console.WriteLine("All typed-sort contracts passed. Ascending, descending, stability, inverse, reuse, invalidation, cancellation and fallback.");
    }

    private static void CheckUnsupportedKeys()
    {
        object?[] keys = [null, "東京", 3, 3L, new Version(1, 3), "A", "a"];
        var normalized = keys.Select(key => RowOrder.SnapshotKey(key, StudyData.Culture)).ToArray();
        var result = RowOrder.Build(normalized, StudyData.Culture.CompareInfo, ListSortDirection.Ascending,
            CancellationToken.None);
        if (result.SourceAt(0) != 0 || result.SourceAt(1) != 2 || result.SourceAt(2) != 3)
            throw new InvalidOperationException("Mixed-type fallback changed.");
    }

    private sealed class CheckOrder(int count) : IKeyWork<bool>
    {
        public bool Run<T>(Func<int, int, T> make)
        {
            if (!typeof(T).IsValueType) return true;
            var rows = StudyData.Create(count, make);
            var keys = rows.Select(row => row.Key).ToArray();
            var boxed = keys.Select(key => RowOrder.SnapshotKey(key, StudyData.Culture)).ToArray();
            var token = CancellationToken.None;
            RowOrder Product(ListSortDirection direction) =>
                RowOrder.Build(boxed, StudyData.Culture.CompareInfo, direction, token);
            var asc = ListSortDirection.Ascending;
            var desc = ListSortDirection.Descending;
            var ascending = TypedRowOrder<T>.Build(keys, asc, token);
            var descending = TypedRowOrder<T>.Build(keys, desc, token);
            StudyData.VerifyOrder(Product(asc), ascending.Published, count);
            StudyData.VerifyOrder(Product(desc), descending.Published, count);
            if (count < 8_192)
            {
                if (ascending.ReorderIfSorted(keys, asc, desc, token) is not null)
                    throw new InvalidOperationException("Unexpected reuse below the threshold.");
                return true;
            }
            if (!ReferenceEquals(ascending, ascending.ReorderIfSorted(keys, asc, asc, token)))
                throw new InvalidOperationException("Same-direction reuse failed.");
            StudyData.VerifyOrder(descending.Published, ascending.ReorderIfSorted(keys, asc, desc, token)!.Published, count);
            StudyData.VerifyOrder(ascending.Published, descending.ReorderIfSorted(keys, desc, asc, token)!.Published, count);
            (keys[ascending.Published.SourceAt(0)], keys[ascending.Published.SourceAt(count - 1)]) =
                (keys[ascending.Published.SourceAt(count - 1)], keys[ascending.Published.SourceAt(0)]);
            if (ascending.ReorderIfSorted(keys, asc, desc, token) is not null)
                throw new InvalidOperationException("Changed keys incorrectly reused the previous order.");
            return true;
        }
    }

    private static async Task CheckCancellation(int count)
    {
        using var request = new CancellationTokenSource();
        var keys = Enumerable.Repeat(new PausingKey(request), count).ToArray();
        try
        {
            await Task.Run(() => TypedRowOrder<PausingKey>.Build(keys, ListSortDirection.Ascending, request.Token));
            throw new InvalidOperationException("Cancellation during comparison did not reach caller.");
        }
        catch (OperationCanceledException canceled) when (canceled.CancellationToken == request.Token)
        {
        }

        using var before = new CancellationTokenSource();
        before.Cancel();
        try
        {
            TypedRowOrder<int>.Build([3, 1, 2], ListSortDirection.Ascending, before.Token);
            throw new InvalidOperationException("Pre-cancelled request was accepted.");
        }
        catch (OperationCanceledException canceled) when (canceled.CancellationToken == before.Token)
        {
        }
    }

    private readonly record struct PausingKey(CancellationTokenSource Cancellation) : IComparable<PausingKey>
    {
        public int CompareTo(PausingKey other)
        {
            Cancellation.Cancel();
            return 0;
        }
    }
}
