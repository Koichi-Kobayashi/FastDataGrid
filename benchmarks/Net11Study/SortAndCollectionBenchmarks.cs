using System.Collections.Frozen;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using BenchmarkDotNet.Attributes;
using FastDataGrid;

[MemoryDiagnoser]
public class SortBenchmarks
{
    [Params(8192)]
    public int Count { get; set; }

    private StudyRow[] rows = [];
    private static readonly CompareInfo CompareInfo = CultureInfo.InvariantCulture.CompareInfo;

    [GlobalSetup]
    public void SetUp()
    {
        var random = new Random(1729);
        rows = Enumerable.Range(0, Count).Select(_ => new StudyRow(random.Next(Count / 4))).ToArray();
        foreach (var direction in Enum.GetValues<ListSortDirection>())
        {
            var expected = SnapshotAndBuild(direction);
            var specialized = SnapshotAndSort(direction, CancellationToken.None);
            for (int i = 0; i < rows.Length; i++)
            {
                if (expected.SourceAt(i) != specialized.SourceAt(i) ||
                    specialized.ViewOf(specialized.SourceAt(i)) != i)
                    throw new InvalidOperationException($"Sort mismatch at {i} ({direction}).");
            }
        }
        try
        {
            SnapshotAndSort(ListSortDirection.Ascending, new CancellationToken(canceled: true));
            throw new InvalidOperationException("Cancellation was ignored.");
        }
        catch (OperationCanceledException)
        {
        }
    }

    [Benchmark(Baseline = true)]
    public object Current() => SnapshotAndBuild(ListSortDirection.Ascending);

    [Benchmark]
    public object TypedSpan() => SnapshotAndSort(ListSortDirection.Ascending, CancellationToken.None);

    private RowOrder SnapshotAndBuild(ListSortDirection direction)
    {
        var keys = new object?[rows.Length];
        for (int i = 0; i < rows.Length; i++)
            keys[i] = RowOrder.SnapshotKey(rows[i].Key, CultureInfo.InvariantCulture);
        return RowOrder.Build(keys, CompareInfo, direction, CancellationToken.None, useParallel: false);
    }

    private RowOrder SnapshotAndSort(ListSortDirection direction, CancellationToken token)
    {
        var keys = new int[rows.Length];
        var order = new int[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            keys[i] = rows[i].Key;
            order[i] = i;
        }

        try
        {
            order.AsSpan().Sort(new IndexComparer(keys, direction == ListSortDirection.Descending, token));
        }
        catch (InvalidOperationException error) when (error.InnerException is OperationCanceledException canceled)
        {
            throw new OperationCanceledException(null, canceled, token);
        }

        var inverse = new int[order.Length];
        for (int i = 0; i < order.Length; i++) inverse[order[i]] = i;
        token.ThrowIfCancellationRequested();
        return new RowOrder(order, inverse, 0, 0);
    }

    private struct IndexComparer(int[] keys, bool descending, CancellationToken token) : IComparer<int>
    {
        private int checks;

        public int Compare(int left, int right)
        {
            if ((checks++ & 4095) == 0) token.ThrowIfCancellationRequested();
            int result = descending ? keys[right].CompareTo(keys[left]) : keys[left].CompareTo(keys[right]);
            return result != 0 ? result : left.CompareTo(right);
        }
    }
}

[MemoryDiagnoser]
public class ComparerBenchmarks
{
    private readonly int[] source = Enumerable.Range(0, 512).Select(i => (i * 257) % 512).ToArray();
    private readonly int[] work = new int[512];
    private static readonly IComparer<int> CachedInterface = new DescendingComparer();

    [Benchmark(Baseline = true)]
    public int InterfaceComparer()
    {
        source.CopyTo(work, 0);
        work.AsSpan().Sort(CachedInterface);
        return work[0];
    }

    [Benchmark]
    public int StructComparer()
    {
        source.CopyTo(work, 0);
        work.AsSpan().Sort(new DescendingComparer());
        return work[0];
    }

    private readonly struct DescendingComparer : IComparer<int>
    {
        public int Compare(int left, int right) => right.CompareTo(left);
    }
}

[MemoryDiagnoser]
public class CollectionBenchmarks
{
    private readonly int[] offsets = Enumerable.Range(0, 1000).ToArray();
    private readonly KeyValuePair<int, int>[] mappings =
        Enumerable.Range(0, 4096).Select(i => KeyValuePair.Create(i, i)).ToArray();

    [Benchmark]
    public ImmutableArray<int> ImmutableSlice() => ImmutableArray.Create(offsets, 0, offsets.Length);

    [Benchmark]
    public FrozenDictionary<int, int> FrozenFromArray() => mappings.ToFrozenDictionary();
}
