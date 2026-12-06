using System.Collections;
using System.Collections.ObjectModel;

namespace FastDataGrid;

internal interface IIndexedItems
{
    int Count { get; }
    object? this[int index] { get; }
}

internal static class IndexedItems
{
    internal static Type? GetSealedRowType(IEnumerable? source)
    {
        var sourceType = source?.GetType();
        if (sourceType is null) return null;
        var rowType = sourceType.IsSZArray ? sourceType.GetElementType() : null;
        if (sourceType.IsGenericType)
        {
            var definition = sourceType.GetGenericTypeDefinition();
            if (definition == typeof(List<>) || definition == typeof(ObservableCollection<>))
                rowType = sourceType.GenericTypeArguments[0];
        }
        return rowType is { IsClass: true, IsSealed: true } ? rowType : null;
    }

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

