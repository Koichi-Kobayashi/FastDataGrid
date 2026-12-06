using System.ComponentModel;
using System.Globalization;

namespace FastDataGrid;

// Only use this route for a homogeneous, validated value-type accessor.
internal sealed class TypedRowOrder<T>(int[] order, int[] inverse)
{
    internal RowOrder Published { get; } = new(order, inverse, 0, 0);

    internal static TypedRowOrder<T> Build(T[] keys, ListSortDirection direction, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var indices = GC.AllocateUninitializedArray<int>(keys.Length);
        for (int i = 0; i < indices.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            indices[i] = i;
        }
        var comparer = new IndexComparer(keys, direction == ListSortDirection.Descending, token);
        int workers = keys.Length >= 65_536 && Environment.ProcessorCount > 1
            ? (Environment.ProcessorCount >= 4 ? 4 : 2) : 1;
        if (workers == 1)
        {
            SortRange(indices, 0, indices.Length, comparer, token);
            return Create(indices, token);
        }

        int length = indices.Length;
        int Boundary(int part) => (int)((long)part * length / workers);
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = workers };
        Parallel.For(0, workers, options, part =>
            SortRange(indices, Boundary(part), Boundary(part + 1), comparer, token));
        var scratch = GC.AllocateUninitializedArray<int>(length);
        for (int run = 1; run < workers; run *= 2)
        {
            int size = run;
            Parallel.For(0, workers / (size * 2), options, pair =>
            {
                int first = pair * size * 2;
                Merge(indices, scratch, Boundary(first), Boundary(first + size), Boundary(first + size * 2), comparer);
            });
            (indices, scratch) = (scratch, indices);
        }
        return Create(indices, token);
    }

    internal TypedRowOrder<T>? ReorderIfSorted(T[] keys, ListSortDirection previous,
        ListSortDirection requested, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (keys.Length != order.Length || keys.Length < 8_192) return null;
        var comparer = new IndexComparer(keys, previous == ListSortDirection.Descending, CancellationToken.None);
        var reversed = previous == requested ? null : GC.AllocateUninitializedArray<int>(order.Length);
        int groupStart = 0;
        for (int i = 1; i < order.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            int left = order[i - 1];
            int right = order[i];
            int comparison = comparer.CompareKeys(left, right);
            if (comparison > 0 || comparison == 0 && left > right) return null;
            if (comparison == 0 || reversed is null) continue;
            order.AsSpan(groupStart, i - groupStart).CopyTo(reversed.AsSpan(order.Length - i));
            groupStart = i;
        }
        token.ThrowIfCancellationRequested();
        if (reversed is null) return this;
        order.AsSpan(groupStart).CopyTo(reversed);
        return Create(reversed, token);
    }

    private static TypedRowOrder<T> Create(int[] indices, CancellationToken token)
    {
        var inverse = GC.AllocateUninitializedArray<int>(indices.Length);
        for (int i = 0; i < inverse.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            inverse[indices[i]] = i;
        }
        token.ThrowIfCancellationRequested();
        return new(indices, inverse);
    }

    private static void SortRange(int[] indices, int start, int end, IndexComparer comparer, CancellationToken token)
    {
        try { indices.AsSpan(start, end - start).Sort(comparer); }
        catch (InvalidOperationException error) when (error.InnerException is OperationCanceledException canceled)
        {
            throw new OperationCanceledException(null, canceled, token);
        }
    }

    private static void Merge(int[] from, int[] into, int start, int middle, int end, IndexComparer comparer)
    {
        int left = start;
        int right = middle;
        int output = start;
        while (left < middle && right < end)
            into[output++] = comparer.Compare(from[left], from[right]) <= 0 ? from[left++] : from[right++];
        if (left < middle) from.AsSpan(left, middle - left).CopyTo(into.AsSpan(output));
        else from.AsSpan(right, end - right).CopyTo(into.AsSpan(output));
    }

    private readonly struct IndexComparer(T[] keys, bool descending, CancellationToken token) : IComparer<int>
    {
        public int Compare(int left, int right)
        {
            token.ThrowIfCancellationRequested();
            int result = CompareKeys(left, right);
            return result != 0 ? result : left.CompareTo(right);
        }

        // Reverse the operands, preserving the comparison semantics of double.NaN
        // and Nullable<T>, including the source-index tie break on the caller side.
        internal int CompareKeys(int left, int right) => descending
            ? Comparer<T>.Default.Compare(keys[right], keys[left])
            : Comparer<T>.Default.Compare(keys[left], keys[right]);
    }
}
