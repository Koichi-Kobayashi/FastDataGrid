using System.Collections;

namespace FastDataGrid;

internal interface IIndexedItems
{
    int Count { get; }
    object? this[int index] { get; }
}

internal static class IndexedItems
{
    internal static IIndexedItems Create(IEnumerable? source)
    {
        // 大きな一覧を走査・コピーせずに表示できるよう、インデックスで参照できるデータソースは元のまま使う。
        // インデックスのない列挙は、表示範囲の行を繰り返し参照できるよう、一度配列に展開する。
        if (source is null) return new ListItems(Array.Empty<object>());
        if (source is IList list) return new ListItems(list);
        var contract = source.GetType().GetInterfaces().FirstOrDefault(type =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>));
        if (contract is not null)
            return (IIndexedItems)Activator.CreateInstance(
                typeof(ReadOnlyItems<>).MakeGenericType(contract.GetGenericArguments()[0]), source)!;
        return new ListItems(source.Cast<object?>().ToArray());
    }

    private sealed class ListItems(IList source) : IIndexedItems
    {
        public int Count => source.Count;
        public object? this[int index] => source[index];
    }

    private sealed class ReadOnlyItems<T>(IReadOnlyList<T> source) : IIndexedItems
    {
        public int Count => source.Count;
        public object? this[int index] => source[index];
    }
}

