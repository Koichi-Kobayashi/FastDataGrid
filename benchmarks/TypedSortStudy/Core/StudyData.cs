using System.ComponentModel;
using System.Globalization;

namespace FastDataGrid;

internal enum KeyKind { Int, Long, Double, Decimal, DateTime, String, NullableInt }

internal sealed record StudyRow<T>(int Id, T Key);

internal static class StudyData
{
    internal static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("ja-JP");
    internal static readonly int[] Counts = [1_000, 10_000, 100_000, 1_000_000];
    private static readonly string[] Words = ["東京", "大阪", "résumé", "Resume", "Ａ", "A", "", "か", "カ", "ｶ", "ß", "ss"];

    internal static TResult Dispatch<TResult>(KeyKind kind, IKeyWork<TResult> work) => kind switch
    {
        KeyKind.Int => work.Run<int>(static (i, key) => i % 101 == 0 ? int.MinValue : key),
        KeyKind.Long => work.Run<long>(static (i, key) => i % 101 == 0 ? long.MaxValue : key * 1_000_003L),
        KeyKind.Double => work.Run<double>(static (i, key) => (i % 101) switch
        {
            0 => double.NaN, 1 => double.NegativeInfinity, 2 => double.PositiveInfinity,
            3 => -0d, 4 => 0d, _ => key / 7d
        }),
        KeyKind.Decimal => work.Run<decimal>(static (i, key) => i % 101 == 0 ? decimal.MaxValue : key / 7m),
        KeyKind.DateTime => work.Run<DateTime>(static (i, key) =>
            new DateTime(2024, 1, 1, 0, 0, 0, (DateTimeKind)(i % 3)).AddMinutes(key)),
        KeyKind.String => work.Run<string?>(static (i, key) => i % 23 == 0 ? null :
            (i % 5 == 0 ? Words[i % Words.Length] : Words[i % Words.Length] + key.ToString(CultureInfo.InvariantCulture))),
        KeyKind.NullableInt => work.Run<int?>(static (i, key) => i % 5 == 0 ? null : key),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static StudyRow<T>[] Create<T>(int count, Func<int, int, T> make)
    {
        var random = new Random(7249);
        return Enumerable.Range(0, count).Select(i => new StudyRow<T>(i,
            make(i, random.Next(-Math.Max(2, count / 32), Math.Max(2, count / 32))))).ToArray();
    }

    internal static void VerifyOrder(RowOrder expected, RowOrder actual, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int source = actual.SourceAt(i);
            if (source != expected.SourceAt(i) || actual.ViewOf(source) != i)
                throw new InvalidOperationException($"The order or inverse differs at view index {i}.");
        }
    }
}

internal interface IKeyWork<out TResult>
{
    TResult Run<T>(Func<int, int, T> make);
}
