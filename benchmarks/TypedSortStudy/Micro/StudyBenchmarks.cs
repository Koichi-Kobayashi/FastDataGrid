using BenchmarkDotNet.Attributes;
using FastDataGrid;
using System.ComponentModel;

[MemoryDiagnoser]
public class StudyBenchmarks
{
    [ParamsSource(nameof(Sizes))]
    public int Count { get; set; }

    [Params("Int", "Long", "Double", "Decimal", "DateTime", "String", "NullableInt")]
    public string Kind { get; set; } = "";

    public static IEnumerable<int> Sizes => Environment.GetEnvironmentVariable("TYPED_SORT_BATCH") switch
    {
        "small" => StudyData.Counts.Take(2),
        "large" => StudyData.Counts.Skip(2),
        _ => StudyData.Counts
    };

    private IFixture fixture = null!;

    [GlobalSetup]
    public void Setup() => fixture = StudyData.Dispatch(Enum.Parse<KeyKind>(Kind), new MakeFixture(Count));

    [Benchmark(Baseline = true)]
    public object Current() => fixture.Sort(false);

    [Benchmark]
    public object Candidate() => fixture.Sort(true);
}

internal sealed class MakeFixture(int count) : IKeyWork<IFixture>
{
    public IFixture Run<T>(Func<int, int, T> make) => new Fixture<T>(StudyData.Create(count, make));
}

internal interface IFixture
{
    RowOrder Sort(bool typed);
}

internal sealed class Fixture<T>(StudyRow<T>[] rows) : IFixture
{
    private readonly CancellationTokenSource cancellation = new();

    public RowOrder Sort(bool typed)
    {
        var token = cancellation.Token;
        if (typed && typeof(T).IsValueType)
        {
            var keys = new T[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                keys[i] = rows[i].Key;
            }
            return TypedRowOrder<T>.Build(keys, ListSortDirection.Ascending, token).Published;
        }

        var boxed = new object?[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            boxed[i] = RowOrder.SnapshotKey(rows[i].Key, StudyData.Culture);
        }
        return RowOrder.Build(boxed, StudyData.Culture.CompareInfo, ListSortDirection.Ascending, token);
    }
}
