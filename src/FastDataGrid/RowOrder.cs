using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace FastDataGrid;

internal sealed class RowOrder(int[] sourceByView, int[] viewBySource, int collationKeyBytes, double collationMilliseconds)
{
    // 描画や選択・フォーカス項目の検索で定数時間の参照ができるよう、元データと表示順の対応を双方向に保持する。
    internal int SourceAt(int view) => sourceByView[view];
    internal int ViewOf(int source) => viewBySource[source];
    internal int CollationKeyBytes { get; } = collationKeyBytes;
    internal double CollationMilliseconds { get; } = collationMilliseconds;

    internal static object? SnapshotKey(object? value, CultureInfo culture) => value switch
    {
        null or string or bool or char or sbyte or byte or short or ushort or int or uint or long or ulong or
            float or double or decimal or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan or Guid => value,
        _ => Convert.ToString(value, culture)
    };

    internal static RowOrder Build(object?[] keys, CompareInfo comparison, ListSortDirection direction,
        CancellationToken token, bool useCollationKeys = true, bool useParallel = true)
    {
        var preparationStart = Stopwatch.GetTimestamp();
        var collation = useCollationKeys && keys.Length >= 8_192 ? CollationKeys.TryCreate(keys, comparison, token) : null;
        var preparationMs = useCollationKeys ? Stopwatch.GetElapsedTime(preparationStart).TotalMilliseconds : 0;
        var comparer = new ObjectIndexComparer(keys, comparison, collation, direction == ListSortDirection.Descending);
        return BuildOrder(keys.Length, comparer, token, useParallel, collation?.ByteCount ?? 0, preparationMs);
    }

    internal static RowOrder BuildTyped<T>(T[] keys, bool[]? nullRows, ListSortDirection direction,
        CancellationToken token) =>
        BuildOrder(keys.Length, new TypedIndexComparer<T>(keys, nullRows, direction == ListSortDirection.Descending,
            token), token, useParallel: true, 0, 0);

    private static RowOrder BuildOrder<TComparer>(int length, TComparer comparer, CancellationToken token,
        bool useParallel, int keyBytes, double preparationMs) where TComparer : struct, IIndexComparer
    {
        var order = GC.AllocateUninitializedArray<int>(length);
        for (var i = 0; i < order.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            order[i] = i;
        }
        var workers = useParallel && order.Length >= 65_536 && Environment.ProcessorCount > 1
            ? (Environment.ProcessorCount >= 4 ? 4 : 2) : 1;
        order = SortIndices(order, comparer, workers, token);
        return Create(order, keyBytes, preparationMs, token);
    }

    internal RowOrder? ReorderIfSorted(object?[] keys, CompareInfo comparison, ListSortDirection previous,
        ListSortDirection requested, CancellationToken token) =>
        ReorderIfSorted(keys.Length, new ObjectIndexComparer(keys, comparison, null,
            previous == ListSortDirection.Descending), previous != requested, token);

    internal RowOrder? ReorderTypedIfSorted<T>(T[] keys, bool[]? nullRows, ListSortDirection previous,
        ListSortDirection requested, CancellationToken token) =>
        ReorderIfSorted(keys.Length, new TypedIndexComparer<T>(keys, nullRows,
            previous == ListSortDirection.Descending, token), previous != requested, token);

    private RowOrder? ReorderIfSorted<TComparer>(int length, TComparer comparer, bool reverse,
        CancellationToken token) where TComparer : struct, IIndexComparer
    {
        if (length != sourceByView.Length || length < 8_192) return null;
        var reversed = reverse ? GC.AllocateUninitializedArray<int>(length) : null;
        var groupStart = 0;
        for (var view = 1; view < sourceByView.Length; view++)
        {
            if ((view & 4095) == 0) token.ThrowIfCancellationRequested();
            var left = sourceByView[view - 1];
            var right = sourceByView[view];
            var ordered = comparer.CompareKeys(left, right);
            if (ordered > 0 || ordered == 0 && left > right) return null;
            if (ordered == 0 || reversed is null) continue;

            // Reverse groups while keeping source order within each group of equal keys.
            sourceByView.AsSpan(groupStart, view - groupStart).CopyTo(reversed.AsSpan(length - view));
            groupStart = view;
        }
        token.ThrowIfCancellationRequested();
        if (reversed is null) return new RowOrder(sourceByView, viewBySource, 0, 0);
        sourceByView.AsSpan(groupStart).CopyTo(reversed);
        return Create(reversed, 0, 0, token);
    }

    private static RowOrder Create(int[] order, int keyBytes, double preparationMs, CancellationToken token)
    {
        var inverse = GC.AllocateUninitializedArray<int>(order.Length);
        for (var i = 0; i < order.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            inverse[order[i]] = i;
        }
        token.ThrowIfCancellationRequested();
        return new RowOrder(order, inverse, keyBytes, preparationMs);
    }

    private static int[] SortIndices<TComparer>(int[] order, TComparer comparer, int workers,
        CancellationToken token) where TComparer : struct, IIndexComparer
    {
        if (workers == 1)
        {
            comparer.SortRange(order, 0, order.Length, token);
            return order;
        }

        var length = order.Length;
        int Boundary(int part) => (int)((long)part * length / workers);
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = workers };
        Parallel.For(0, workers, options, part =>
            comparer.SortRange(order, Boundary(part), Boundary(part + 1), token));

        // 各パスで互いに重ならない範囲をマージし、次のパスでも同じ作業用配列を再利用する。
        var buffer = GC.AllocateUninitializedArray<int>(length);
        for (var run = 1; run < workers; run *= 2)
        {
            var size = run;
            Parallel.For(0, workers / (size * 2), options, pair =>
            {
                var first = pair * size * 2;
                Merge(order, buffer, Boundary(first), Boundary(first + size), Boundary(first + size * 2), comparer, token);
            });
            (order, buffer) = (buffer, order);
        }
        return order;
    }

    private interface IIndexComparer : IComparer<int>
    {
        int CompareKeys(int left, int right);
        void SortRange(int[] order, int start, int end, CancellationToken token);
    }

    private readonly struct ObjectIndexComparer(object?[] keys, CompareInfo culture, CollationKeys? collation,
        bool descending) : IIndexComparer
    {
        public int CompareKeys(int left, int right)
        {
            var first = descending ? right : left;
            var second = descending ? left : right;
            return collation is null ? RowOrder.CompareKeys(keys[first], keys[second], culture) :
                collation.Compare(first, second);
        }

        public int Compare(int left, int right) => Stable(CompareKeys(left, right), left, right);

        public void SortRange(int[] order, int start, int end, CancellationToken token)
        {
            var checks = 0;
            var keysComparer = this;
            var comparer = Comparer<int>.Create((left, right) =>
            {
                if ((checks++ & 4095) == 0) token.ThrowIfCancellationRequested();
                return keysComparer.Compare(left, right);
            });
            try { Array.Sort(order, start, end - start, comparer); }
            catch (InvalidOperationException error) when (error.InnerException is OperationCanceledException cancellation)
            {
                throw new OperationCanceledException(null, cancellation, token);
            }
        }
    }

    private readonly struct TypedIndexComparer<T>(T[] keys, bool[]? nullRows, bool descending,
        CancellationToken cancellationToken) : IIndexComparer
    {
        public int CompareKeys(int left, int right)
        {
            var first = descending ? right : left;
            var second = descending ? left : right;
            if (nullRows is not null)
            {
                if (nullRows[first]) return nullRows[second] ? 0 : -1;
                if (nullRows[second]) return 1;
            }
            return Comparer<T>.Default.Compare(keys[first], keys[second]);
        }

        public int Compare(int left, int right)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Stable(CompareKeys(left, right), left, right);
        }

        public void SortRange(int[] order, int start, int end, CancellationToken token)
        {
            try { order.AsSpan(start, end - start).Sort(this); }
            catch (InvalidOperationException error) when (error.InnerException is OperationCanceledException cancellation)
            {
                throw new OperationCanceledException(null, cancellation, token);
            }
        }
    }

    // 昇順・降順のどちらでも、キーが等しい行は元データでの順序を保つ。
    private static int Stable(int result, int left, int right) => result != 0 ? result : left.CompareTo(right);

    private static void Merge<TComparer>(int[] source, int[] destination, int start, int middle, int end,
        TComparer comparer, CancellationToken token) where TComparer : struct, IIndexComparer
    {
        var left = start;
        var right = middle;
        var output = start;
        while (left < middle && right < end)
        {
            if ((output & 4095) == 0) token.ThrowIfCancellationRequested();
            destination[output++] = comparer.Compare(source[left], source[right]) <= 0 ? source[left++] : source[right++];
        }
        if (left < middle)
            source.AsSpan(left, middle - left).CopyTo(destination.AsSpan(output));
        else
            source.AsSpan(right, end - right).CopyTo(destination.AsSpan(output));
    }

    private static int CompareKeys(object? left, object? right, CompareInfo comparison)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left is null) return -1;
        if (right is null) return 1;
        var leftType = left.GetType();
        var rightType = right.GetType();
        if (leftType != rightType) return StringComparer.Ordinal.Compare(leftType.FullName, rightType.FullName);
        if (left is string leftText) return comparison.Compare(leftText, (string)right);
        return ((IComparable)left).CompareTo(right);
    }

    internal List<IndexRange> SourceRanges(IndexRange views)
    {
        var ranges = new List<IndexRange>();
        var length = views.End - views.Start;
        if (length > 4096)
        {
            for (var source = 0; source < viewBySource.Length; source++)
                if (viewBySource[source] >= views.Start && viewBySource[source] < views.End)
                    Append(ranges, source);
        }
        else
        {
            var sources = sourceByView.AsSpan(views.Start, length).ToArray();
            Array.Sort(sources);
            foreach (var source in sources) Append(ranges, source);
        }
        return ranges;
    }

    private static void Append(List<IndexRange> ranges, int source)
    {
        if (ranges.Count != 0 && ranges[^1].End == source)
            ranges[^1] = new(ranges[^1].Start, source + 1);
        else
            ranges.Add(new(source, source + 1));
    }

    private sealed class CollationKeys(object?[] source, byte[] data, int[] offsets)
    {
        private const int MemoryBudget = 96 * 1024 * 1024;
        private const int MaxStringLength = 65_536;
        private const int BlockLength = 32_768;
        internal int ByteCount => data.Length;

        internal static CollationKeys? TryCreate(object?[] source, CompareInfo comparison, CancellationToken token)
        {
            if (source.Length >= MemoryBudget / sizeof(int)) return null;
            foreach (var value in source)
                if (value is not null && (value is not string text || text.Length > MaxStringLength)) return null;

            // 照合キーの合計サイズを先に求め、メモリ上限を超える場合は配列を確保する前に通常の比較へ切り替える。
            var offsets = new int[source.Length + 1];
            var byteBudget = MemoryBudget - offsets.Length * sizeof(int);
            var blocks = (source.Length - 1) / BlockLength + 1;
            var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) };
            var bytes = 0L;
            var sized = Parallel.For(0, blocks, options, (block, loop) =>
            {
                var start = block * BlockLength;
                var end = Math.Min(source.Length, start + BlockLength);
                var blockBytes = 0L;
                for (var i = start; i < end; i++)
                {
                    if ((i & 1023) == 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (loop.IsStopped) return;
                    }
                    var length = source[i] is string text ? comparison.GetSortKeyLength(text, CompareOptions.None) : 0;
                    blockBytes += length;
                    if (blockBytes > byteBudget)
                    {
                        loop.Stop();
                        return;
                    }
                    offsets[i + 1] = length;
                }
                if (Interlocked.Add(ref bytes, blockBytes) > byteBudget) loop.Stop();
            });
            if (!sized.IsCompleted) return null;
            for (var i = 1; i < offsets.Length; i++) offsets[i] += offsets[i - 1];

            var data = GC.AllocateUninitializedArray<byte>(offsets[^1]);
            Parallel.For(0, blocks, options, block =>
            {
                var start = block * BlockLength;
                var end = Math.Min(source.Length, start + BlockLength);
                for (var i = start; i < end; i++)
                {
                    if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                    if (source[i] is string text)
                        comparison.GetSortKey(text, data.AsSpan(offsets[i], offsets[i + 1] - offsets[i]), CompareOptions.None);
                }
            });
            return new CollationKeys(source, data, offsets);
        }

        internal int Compare(int left, int right)
        {
            var leftStart = offsets[left];
            var rightStart = offsets[right];
            var leftLength = offsets[left + 1] - leftStart;
            var rightLength = offsets[right + 1] - rightStart;
            // A string can have a zero-length key. Keep it ordered separately from null.
            if (leftLength == 0 && source[left] is null) return rightLength == 0 && source[right] is null ? 0 : -1;
            if (rightLength == 0 && source[right] is null) return 1;
            return data.AsSpan(leftStart, leftLength).SequenceCompareTo(data.AsSpan(rightStart, rightLength));
        }
    }
}
