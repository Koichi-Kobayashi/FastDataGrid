using System.Runtime.CompilerServices;

List<int> indices = [with(capacity: 8), 1, 2, 3];
var rows = new IndexedRows(indices);
Require(indices.Capacity == 8 && rows[1] == 2);

FilterShape filter = new IntegerFilter(2);
Require(Threshold(filter) == rows[1]);
int matches = 0;
outer: foreach (var candidate in indices)
{
    foreach (var ignored in indices)
    {
        if (candidate < Threshold(filter)) continue outer;
        if (candidate > Threshold(filter)) break outer;
        matches++;
        continue outer;
    }
}
Require(matches == 1);

CellValue number = 42;
CellValue text = "Name";
Require(Display(number) == "42" && Display(text) == "Name" && Display(default) == "");

var values = new CellValue[16_384];
Fill(values);
long start = GC.GetAllocatedBytesForCurrentThread();
Fill(values);
long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
GC.KeepAlive(values);
Console.WriteLine($"C# 15 checks passed. Integer union storage: {allocated / (double)values.Length:F2} B/value");

static int Threshold(FilterShape filter) => filter switch
{
    IntegerFilter(var value) => value,
    TextFilter(var value) => value.Length,
};

static string Display(CellValue value) => value switch
{
    int number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
    string text => text,
    null => "",
};

[MethodImpl(MethodImplOptions.NoInlining)]
static void Fill(CellValue[] values)
{
    for (int i = 0; i < values.Length; i++) values[i] = i;
}

static void Require(bool condition)
{
    if (!condition) throw new InvalidOperationException("C# 15 probe failed.");
}

internal union CellValue(int, string);
internal closed record class FilterShape;
internal sealed record class IntegerFilter(int Value) : FilterShape;
internal sealed record class TextFilter(string Value) : FilterShape;
internal sealed record IndexedRows(IReadOnlyList<int> Source);

internal static class IndexedRowsExtensions
{
    extension(IndexedRows rows)
    {
        internal int this[int index] => rows.Source[index];
    }
}
