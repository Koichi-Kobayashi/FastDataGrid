using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using FastDataGrid.Demo;
using Expression = System.Linq.Expressions.Expression;

namespace FastDataGrid.Benchmarks;

internal static class BindingBenchmark
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");
    private static readonly DateTime Epoch = new(2025, 1, 1, 12, 0, 0, DateTimeKind.Unspecified);
    private static readonly string[] Names = ["日本語のファイル", "Report.txt", "Results.csv", "Résumé.docx"];
    private static readonly Child Details = new("Field / 部門");

    private static readonly Column[] Columns =
    [
        Make(nameof(Row.Name), static row => row.Name, static value => value),
        Make(nameof(Row.Number), static row => row.Number, static value => value.ToString(Culture)),
        Make(nameof(Row.Size), static row => row.Size, static value => value.ToString(Culture)),
        Make(nameof(Row.Ratio), static row => row.Ratio, static value => value.ToString(Culture)),
        Make(nameof(Row.Amount), static row => row.Amount, static value => value.ToString(Culture)),
        Make(nameof(Row.Date), static row => row.Date, static value => value.ToString(Culture)),
        Make(nameof(Row.OffsetDate), static row => row.OffsetDate, static value => value.ToString(Culture)),
        Make(nameof(Row.Optional), static row => row.Optional, static value => value?.ToString(Culture)),
        Make(nameof(Row.State), static row => row.State, static value => value switch
        {
            State.Draft => nameof(State.Draft), State.Ready => nameof(State.Ready), _ => value.ToString()
        }),
        Make("Detail.Label", static row => row.Detail?.Label, static value => value)
    ];

    internal static int ColumnCount => Columns.Length;
    internal static Row[] Data(int count) => Enumerable.Range(0, count).Select(index => new Row(index)).ToArray();

    internal static void Update(Row[] data)
    {
        for (int index = 0; index < Math.Min(10_000, data.Length); index++)
            data[index].Name = data[index].Name == "Updated / 更新" ? Names[index % Names.Length] : "Updated / 更新";
    }

    private static Column Make<T>(string path, Func<Row, T> direct, Func<T, string?> format) =>
        new(path, mode => ObjectGetter(path, direct, mode), row => format(direct(row)),
            (rows, result) => MeasureTyped(path, direct, rows, result));

    internal static int Access(string output)
    {
        var results = new List<AccessResult>();
        var creation = new List<CreationResult>();
        foreach (int count in new[] { 1_000, 10_000, 100_000, 1_000_000 })
        {
            var rows = Data(count);
            foreach (var column in Columns)
            {
                var exact = column.Get("TypedBoxed");
                foreach (string mode in new[] { "Current", "Reflection", "CreateDelegate", "Expression", "DynamicMethod", "TypedBoxed" })
                {
                    long start = Stopwatch.GetTimestamp();
                    var allocation = GC.GetAllocatedBytesForCurrentThread();
                    var getter = column.Get(mode);
                    var value = getter(rows[0]);
                    creation.Add(new(count, column.Path, mode, Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                        GC.GetAllocatedBytesForCurrentThread() - allocation));
                    if (!Equals(value, exact(rows[0])) || !Equals(getter(rows[^1]), exact(rows[^1])))
                        throw new InvalidOperationException($"Accessor value mismatch: {column.Path} / {mode}");
                    results.Add(Measure(column.Path, mode, rows, getter));
                }
                column.TypedMeasurements(rows, results);
            }
            Console.WriteLine($"Binding access {count:N0} rows × {Columns.Length} types");
        }
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            Runtime = RuntimeInformation.FrameworkDescription, OS = RuntimeInformation.OSDescription,
            CPU = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"), Creation = creation, Results = results
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    internal static GridAdapter CreateGrid(string mode)
    {
        bool standard = mode == "Wpf";
        var adapter = Comparison.Create(standard ? GridKind.Standard : GridKind.Fast, 28, 0);
        adapter.Element.Language = XmlLanguage.GetLanguage("en-US");
        foreach (var spec in Columns)
        {
            if (adapter.Element is DataGrid wpf)
            {
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
                style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
                style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(8, 0, 8, 0)));
                wpf.Columns.Add(new DataGridTextColumn
                {
                    Header = spec.Path, Width = 120, Binding = new Binding(spec.Path), ElementStyle = style
                });
                continue;
            }

            var column = new FastDataGridTextColumn { Header = spec.Path, Width = 120, AutomationId = spec.Path };
            if (mode == "Current")
                column.Binding = new Binding(spec.Path);
            else if (mode == "TypedText")
            {
                // 表示境界まで値型のまま渡す試作。並べ替えには整形前の値を使う。
                column.ValueSelector = item => item is Row row ? spec.Format(row) : null;
                var raw = spec.Get("TypedBoxed");
                column.SortKeySelector = item => item is Row row ? raw(row) : null;
            }
            else
            {
                var raw = spec.Get(mode);
                column.ValueSelector = item => item is Row row ? raw(row) : null;
            }
            ((FastDataGrid)adapter.Element).Columns.Add(column);
        }
        return adapter;
    }

    private static Func<Row, object?> ObjectGetter<T>(string path, Func<Row, T> direct, string mode)
    {
        if (mode == "Current")
        {
            var column = new FastDataGridTextColumn { Binding = new Binding(path) };
            return column.ReadSortKey;
        }
        if (mode == "TypedBoxed") return row => direct(row);
        var properties = Resolve(path);
        return mode switch
        {
            "Reflection" => row =>
            {
                object? value = row;
                foreach (var property in properties) value = value is null ? null : property.GetValue(value);
                return value;
            },
            "CreateDelegate" => Box(OpenGetter<T>(properties)),
            "Expression" => CompileExpression(properties),
            "DynamicMethod" => EmitGetter(properties),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown binding benchmark mode.")
        };

        static Func<Row, object?> Box(Func<Row, T> getter) => row => getter(row);
    }

    private static PropertyInfo[] Resolve(string path)
    {
        var type = typeof(Row);
        var properties = new List<PropertyInfo>();
        foreach (string name in path.Split('.'))
        {
            var property = type.GetProperty(name) ?? throw new InvalidOperationException($"Property missing: {name}");
            properties.Add(property);
            type = property.PropertyType;
        }
        return properties.ToArray();
    }

    private static Func<Row, T> OpenGetter<T>(PropertyInfo[] properties)
    {
        if (properties.Length == 1) return properties[0].GetMethod!.CreateDelegate<Func<Row, T>>();
        var parent = properties[0].GetMethod!.CreateDelegate<Func<Row, Child?>>();
        var child = properties[1].GetMethod!.CreateDelegate<Func<Child, T>>();
        return row => parent(row) is { } detail ? child(detail) : default!;
    }

    private static Func<Row, object?> CompileExpression(PropertyInfo[] properties)
    {
        var row = Expression.Parameter(typeof(Row));
        Expression body = Expression.Convert(Expression.Property(row, properties[0]), typeof(object));
        if (properties.Length == 2)
        {
            var parent = Expression.Variable(properties[0].PropertyType);
            body = Expression.Block([parent],
                Expression.Assign(parent, Expression.Property(row, properties[0])),
                Expression.Condition(Expression.Equal(parent, Expression.Constant(null, parent.Type)),
                    Expression.Constant(null, typeof(object)),
                    Expression.Convert(Expression.Property(parent, properties[1]), typeof(object))));
        }
        return Expression.Lambda<Func<Row, object?>>(body, row).Compile();
    }

    private static Func<Row, object?> EmitGetter(PropertyInfo[] properties)
    {
        var method = new DynamicMethod("ReadProperty", typeof(object), [typeof(Row)]);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Callvirt, properties[0].GetMethod!);
        if (properties.Length == 2)
        {
            var hasParent = il.DefineLabel();
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Brtrue_S, hasParent);
            il.Emit(OpCodes.Ret);
            il.MarkLabel(hasParent);
            il.Emit(OpCodes.Callvirt, properties[1].GetMethod!);
        }
        if (properties[^1].PropertyType.IsValueType) il.Emit(OpCodes.Box, properties[^1].PropertyType);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<Func<Row, object?>>();
    }

    private static void MeasureTyped<T>(string path, Func<Row, T> direct, Row[] rows, List<AccessResult> result)
    {
        result.Add(Measure(path, "TypedDirect", rows, direct));
        result.Add(Measure(path, "CreateDelegateTyped", rows, OpenGetter<T>(Resolve(path))));
    }

    private static AccessResult Measure<T>(string path, string mode, Row[] rows, Func<Row, T> getter)
    {
        int passes = Math.Max(1, 100_000 / rows.Length);
        var samples = new double[3];
        var bytes = new double[3];
        GC.KeepAlive(ReadRows(rows, getter, 1));
        for (int sample = 0; sample < samples.Length; sample++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            var last = ReadRows(rows, getter, passes);
            samples[sample] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / (rows.Length * passes);
            bytes[sample] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)(rows.Length * passes);
            GC.KeepAlive(last);
        }
        Array.Sort(samples);
        Array.Sort(bytes);
        return new(rows.Length, path, mode, samples[1], bytes[1]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T ReadRows<T>(Row[] rows, Func<Row, T> getter, int passes)
    {
        T last = default!;
        for (int pass = 0; pass < passes; pass++)
            foreach (var row in rows)
                last = getter(row);
        return last;
    }

    public enum State { Draft, Ready }
    public sealed record Child(string Label);

    public sealed class Row(int index) : INotifyPropertyChanged
    {
        private string name = Names[index % Names.Length];
        public int Number { get; } = index;
        public long Size => Number * 1024L;
        public double Ratio => Number / 3d;
        public decimal Amount => Number * 1.25m;
        public DateTime Date => Epoch.AddMinutes(Number);
        public DateTimeOffset OffsetDate => new(Date, TimeSpan.FromHours(9));
        public long? Optional => Number % 5 == 0 ? null : Size;
        public State State => (State)(Number % 2);
        public Child? Detail => Number % 7 == 0 ? null : Details;
        public string Name
        {
            get => name;
            set
            {
                if (name == value) return;
                name = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed record Column(string Path, Func<string, Func<Row, object?>> Get, Func<Row, string?> Format,
        Action<Row[], List<AccessResult>> TypedMeasurements);
    private sealed record AccessResult(int Rows, string Path, string Mode, double Nanoseconds, double AllocatedBytes);
    private sealed record CreationResult(int Rows, string Path, string Mode, double BuildAndFirstReadMs, long AllocatedBytes);
}
