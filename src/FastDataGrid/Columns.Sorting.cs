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
        if (Binding?.Path?.Path is not { Length: > 0 } path || path.AsSpan().IndexOfAny(".[]()/") >= 0)
            return ReadRaw;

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

            read = ClrSortGetter.TryCreate(type, FindProperty(type, path)) ?? ReadRaw;
            rowType = type;
            return read(item);
        };
    }

    private static class ClrSortGetter
    {
        private static readonly Type reflectedDescriptorType = TypeDescriptor.CreateProperty(
            typeof(FastDataGridColumn), nameof(Header), typeof(string)).GetType();
        private static readonly MethodInfo bindGetter = typeof(ClrSortGetter).GetMethod(
            nameof(Bind), BindingFlags.Static | BindingFlags.NonPublic)!;

        internal static Func<object?, object?>? TryCreate(Type rowType, PropertyDescriptor? descriptor)
        {
            // コンポーネントや独自の記述子には、CLR getter 以外の値取得処理がありうる。
            if (!RuntimeFeature.IsDynamicCodeSupported || descriptor?.GetType() != reflectedDescriptorType ||
                descriptor.ComponentType != rowType || !rowType.IsClass ||
                typeof(ICustomTypeDescriptor).IsAssignableFrom(rowType) || typeof(IComponent).IsAssignableFrom(rowType))
                return null;

            try
            {
                var valueType = descriptor.PropertyType;
                var property = rowType.GetProperty(descriptor.Name, BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.DeclaredOnly, binder: null, returnType: valueType, types: Type.EmptyTypes, modifiers: null);
                if (property?.GetMethod is not { IsPublic: true } getter ||
                    valueType.IsByRef || valueType.IsByRefLike || valueType.IsPointer || valueType.IsFunctionPointer)
                    return null;

                var bind = bindGetter.MakeGenericMethod(rowType, valueType)
                    .CreateDelegate<Func<MethodInfo, Func<object?, object?>>>();
                return bind(getter);
            }
            catch (Exception error) when (error is ArgumentException or AmbiguousMatchException or NotSupportedException)
            {
                return null;
            }
        }

        private static Func<object?, object?> Bind<TRow, TValue>(MethodInfo method)
        {
            var getter = method.CreateDelegate<Func<TRow, TValue>>();
            return item =>
            {
                try { return getter((TRow)item!); }
                catch (Exception error)
                {
                    // PropertyDescriptor と同様に、呼び出し元に元の例外を InnerException として伝える。
                    throw new TargetInvocationException(
                        $"Error reading {typeof(TRow).FullName}.{method.Name}: {error.Message}", error);
                }
            };
        }
    }
}
