using System.Globalization;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;

// A hand-written stand-in for the code a build-time generator could emit.
[MemoryDiagnoser]
[DisassemblyDiagnoser(maxDepth: 2, exportCombinedDisassemblyReport: true)]
public class AccessBenchmarks
{
    private const int Count = 1024;
    private readonly StudyRow[] rows = Enumerable.Range(0, Count).Select(i => new StudyRow(i)).ToArray();
    private readonly object?[] boxedKeys = new object?[Count];
    private readonly int[] typedKeys = new int[Count];
    private readonly Func<StudyRow, int> typed = static row => row.Key;
    private readonly Func<StudyRow, object> boxed = static row => row.Key;
    private int? optional = 123;

    [Benchmark(OperationsPerInvoke = Count)]
    public int SnapshotBoxed()
    {
        for (int i = 0; i < rows.Length; i++) boxedKeys[i] = boxed(rows[i]);
        return (int)boxedKeys[^1]!;
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int SnapshotTypedDelegate()
    {
        for (int i = 0; i < rows.Length; i++) typedKeys[i] = typed(rows[i]);
        return typedKeys[^1];
    }

    [Benchmark(OperationsPerInvoke = Count)]
    public int SnapshotDirect()
    {
        for (int i = 0; i < rows.Length; i++) typedKeys[i] = new KeyAccessor().Read(rows[i]);
        return typedKeys[^1];
    }

    [Benchmark(OperationsPerInvoke = Count - 1)]
    public int AdjacentOffsets()
    {
        ReadOnlySpan<int> offsets = typedKeys;
        int result = 0;
        for (int i = 0; i + 1 < offsets.Length; i++)
            result += offsets[i + 1] - offsets[i];
        return result;
    }

    [Benchmark]
    public string? NullableFormat() => Format(optional);

    [Benchmark]
    public object? NullableEscapes() => optional;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string? Format<T>(T value) =>
        value is IFormattable formattable ? formattable.ToString(null, CultureInfo.InvariantCulture) : null;

    private readonly struct KeyAccessor
    {
        public int Read(StudyRow row) => row.Key;
    }
}

internal sealed record StudyRow(int Key);
