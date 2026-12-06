using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace FastDataGrid;

public abstract partial class FastDataGridColumn
{
    internal Func<object?, object?> CreateSortKeyReader()
    {
        if (SortKeySelector is { } sortKey) return sortKey;
        if (ValueSelector is { } value) return value;
        if (SimpleSortPath is not { } path) return ReadRaw;

        Type? rowType = null;
        Func<object?, object?>? read = null;
        return item =>
        {
            if (item is null) return null;
            var type = item.GetType();
            if (type == rowType) return read!(item);
            // 多数の行が同じ型なら、ソート要求中は同じ getter を使い回す。
            // 別の型が現れた場合は、型ごとの記述子を扱う既存経路で読み取る。
            if (rowType is not null) return ReadRaw(item);

            read = ClrSortGetter.TryCreateBoxed(type, FindProperty(type, path)) ?? ReadRaw;
            rowType = type;
            return read(item);
        };
    }

    internal SortKeySnapshot? TryCreateTypedSortKeys(Type? rowType, int count)
    {
        if (rowType is null || SortKeySelector is not null || ValueSelector is not null || SimpleSortPath is not { } path)
            return null;
        return ClrSortGetter.TryCreateTyped(rowType, FindProperty(rowType, path), count);
    }

    private string? SimpleSortPath =>
        Binding?.Path?.Path is { Length: > 0 } path && path.AsSpan().IndexOfAny(".[]()/") < 0 ? path : null;

    private static class ClrSortGetter
    {
        private static readonly Type reflectedDescriptorType = TypeDescriptor.CreateProperty(
            typeof(FastDataGridColumn), nameof(Header), typeof(string)).GetType();
        private static readonly MethodInfo bindBoxed = typeof(ClrSortGetter).GetMethod(
            nameof(BindBoxed), BindingFlags.Static | BindingFlags.NonPublic)!;
        private static readonly MethodInfo bindTyped = typeof(ClrSortGetter).GetMethod(
            nameof(BindTyped), BindingFlags.Static | BindingFlags.NonPublic)!;

        internal static Func<object?, object?>? TryCreateBoxed(Type rowType, PropertyDescriptor? descriptor) =>
            TryCreate<Func<object?, object?>>(rowType, descriptor, bindBoxed, 0);

        internal static SortKeySnapshot? TryCreateTyped(Type rowType, PropertyDescriptor? descriptor, int count) =>
            TryCreate<SortKeySnapshot>(rowType, descriptor, bindTyped, count, typed: true);

        private static bool IsTypedKey(Type type)
        {
            var valueType = Nullable.GetUnderlyingType(type) ?? type;
            return valueType == typeof(int) || valueType == typeof(long) || valueType == typeof(double) ||
                valueType == typeof(decimal) || valueType == typeof(DateTime);
        }

        private static TResult? TryCreate<TResult>(Type rowType, PropertyDescriptor? descriptor, MethodInfo binder,
            int count, bool typed = false) where TResult : class
        {
            // コンポーネントや独自の記述子には、CLR getter 以外の値取得処理がありうる。
            if (!RuntimeFeature.IsDynamicCodeSupported || descriptor?.GetType() != reflectedDescriptorType ||
                descriptor.ComponentType != rowType || !rowType.IsClass ||
                typeof(ICustomTypeDescriptor).IsAssignableFrom(rowType) || typeof(IComponent).IsAssignableFrom(rowType))
                return null;

            try
            {
                var valueType = descriptor.PropertyType;
                if (typed && !IsTypedKey(valueType)) return null;
                var property = rowType.GetProperty(descriptor.Name, BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.DeclaredOnly, binder: null, returnType: valueType, types: Type.EmptyTypes, modifiers: null);
                if (property?.GetMethod is not { IsPublic: true } getter ||
                    valueType.IsByRef || valueType.IsByRefLike || valueType.IsPointer || valueType.IsFunctionPointer)
                    return null;

                var bind = binder.MakeGenericMethod(rowType, valueType)
                    .CreateDelegate<Func<MethodInfo, int, TResult>>();
                return bind(getter, count);
            }
            catch (Exception error) when (error is ArgumentException or AmbiguousMatchException or NotSupportedException)
            {
                return null;
            }
        }

        private static Func<object?, object?> BindBoxed<TRow, TValue>(MethodInfo method, int _) where TRow : class
        {
            var getter = method.CreateDelegate<Func<TRow, TValue>>();
            return item =>
            {
                try { return getter((TRow)item!); }
                catch (Exception error) { throw GetterFailure<TRow>(method, error); }
            };
        }

        private static SortKeySnapshot BindTyped<TRow, TValue>(MethodInfo method, int count) where TRow : class
        {
            var getter = method.CreateDelegate<Func<TRow, TValue>>();
            return new TypedSortKeySnapshot<TRow, TValue>(count, row =>
            {
                try { return getter(row); }
                catch (Exception error) { throw GetterFailure<TRow>(method, error); }
            });
        }

        // PropertyDescriptor と同様に、呼び出し元に元の例外を InnerException として伝える。
        private static TargetInvocationException GetterFailure<TRow>(MethodInfo method, Exception error) =>
            new($"Error reading {typeof(TRow).FullName}.{method.Name}: {error.Message}", error);
    }
}
