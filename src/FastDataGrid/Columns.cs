using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace FastDataGrid;

/// <summary>FastDataGrid の列の見出し、幅、値の取得方法を定義します。</summary>
public abstract partial class FastDataGridColumn : INotifyPropertyChanged
{
    internal const double MaximumWidth = 1_000_000;
    private string header = "";
    private string automationId = "";
    private double width = 160;
    private Binding? binding;
    private bool canUserSort = true;
    private bool showSelectionHighlight;
    private Func<object?, object?>? sortKeySelector;
    private readonly Dictionary<(Type Type, string Property), PropertyDescriptor?> properties = new();

    /// <summary>列見出しに表示する文字列を取得または設定します。</summary>
    public string Header { get => header; set { header = value ?? ""; Changed(nameof(Header)); } }
    public string AutomationId { get => automationId; set { automationId = value; Changed(nameof(AutomationId)); } }
    public bool CanStartMarqueeSelection { get; set; }
    public bool ShowSelectionHighlight
    {
        get => showSelectionHighlight;
        set
        {
            if (showSelectionHighlight == value) return;
            showSelectionHighlight = value;
            Changed(nameof(ShowSelectionHighlight));
        }
    }
    /// <summary>列の幅を DIP 単位で取得または設定します。</summary>
    public double Width
    {
        get => width;
        set
        {
            if (!IsValidWidth(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (width == value) return;
            width = value;
            Changed(nameof(Width));
        }
    }

    internal static bool IsValidWidth(double value) => double.IsFinite(value) && value is >= 1 and <= MaximumWidth;

    /// <summary>行データからセルの値を読み取るバインディングを取得または設定します。</summary>
    public Binding? Binding
    {
        get => binding;
        set { binding = value; segments = null; properties.Clear(); Changed(nameof(Binding)); }
    }

    public Func<object?, object?>? ValueSelector
    {
        get => selector;
        set { selector = value; Changed(nameof(ValueSelector)); }
    }
    private Func<object?, object?>? selector;

    public bool CanUserSort { get => canUserSort; set { canUserSort = value; Changed(nameof(CanUserSort)); } }
    public Func<object?, object?>? SortKeySelector
    {
        get => sortKeySelector;
        set { sortKeySelector = value; Changed(nameof(SortKeySelector)); }
    }
    internal bool SupportsSorting => CanUserSort && (this is FastDataGridTextColumn || SortKeySelector is not null);

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed(string property) => PropertyChanged?.Invoke(this, new(property));

    internal object? Read(object? item, CultureInfo culture, Type target)
    {
        var configuration = Binding;
        var value = ReadRaw(item);
        culture = configuration?.ConverterCulture ?? culture;
        if (configuration?.Converter is { } converter)
            value = converter.Convert(value, target, configuration.ConverterParameter, culture);
        if (ReferenceEquals(value, System.Windows.DependencyProperty.UnsetValue) || ReferenceEquals(value, System.Windows.Data.Binding.DoNothing))
            value = configuration?.FallbackValue;
        if (ReferenceEquals(value, System.Windows.DependencyProperty.UnsetValue)) value = null;
        if (value is null && configuration is not null &&
            !ReferenceEquals(configuration.TargetNullValue, System.Windows.DependencyProperty.UnsetValue))
            value = configuration.TargetNullValue;
        if (target == typeof(string) && configuration?.StringFormat is { Length: > 0 } format)
            return string.Format(culture, format.Contains('{') ? format : "{0:" + format + "}", value);
        return value;
    }

    internal object? ReadSortKey(object? item) => SortKeySelector is { } selector ? selector(item) : ReadRaw(item);

    private object? ReadRaw(object? item)
    {
        var configuration = Binding;
        var path = configuration?.Path?.Path;
        var value = ValueSelector is null ? item : ValueSelector(item);
        if (ValueSelector is null && !string.IsNullOrEmpty(path) && path != ".")
        {
            foreach (var segment in Segments)
            {
                if (value is null) break;
                value = FindProperty(value.GetType(), segment)?.GetValue(value);
            }
        }

        return value;
    }

    private PropertyDescriptor? FindProperty(Type type, string name)
    {
        var key = (type, name);
        if (properties.TryGetValue(key, out var property)) return property;

        // プロパティ記述子の検索結果を再利用し、異なる型の行を多く扱う列でもキャッシュに上限を設ける。
        property = TypeDescriptor.GetProperties(type).Find(name, false);
        if (properties.Count >= 256) properties.Clear();
        properties[key] = property;
        return property;
    }

    private string[] Segments => segments ??= Binding?.Path?.Path?.Split('.') ?? [];
    private string[]? segments;
    internal string Text(object? item, CultureInfo culture) =>
        Convert.ToString(Read(item, culture, typeof(string)), culture) ?? "";
}
/// <summary>セルに文字列を描画する列です。</summary>
public sealed class FastDataGridTextColumn : FastDataGridColumn
{
    private Func<object?, ImageSource?>? leadingImageSelector;
    private Func<object?, double>? textOpacitySelector;
    private double leadingImageSize = 18;

    /// <summary>行データから文字の不透明度を取得します。同じデリゲートを再設定すると外部状態の変更を反映します。</summary>
    public Func<object?, double>? TextOpacitySelector
    {
        get => textOpacitySelector;
        set
        {
            textOpacitySelector = value;
            Changed(nameof(TextOpacitySelector));
        }
    }

    public Func<object?, ImageSource?>? LeadingImageSelector
    {
        get => leadingImageSelector;
        set
        {
            if (leadingImageSelector == value) return;
            leadingImageSelector = value;
            Changed(nameof(LeadingImageSelector));
        }
    }

    public double LeadingImageSize
    {
        get => leadingImageSize;
        set
        {
            if (!IsValidWidth(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (leadingImageSize == value) return;
            leadingImageSize = value;
            Changed(nameof(LeadingImageSize));
        }
    }

    // アイコンがない項目も同じ位置に文字を描き、行ごとに名前の開始位置がずれないようにする。
    internal double LeadingImageSlot => Math.Min(Width, DesiredLeadingImageSlot);
    internal double DesiredLeadingImageSlot => leadingImageSelector is null ? 0 : leadingImageSize + 8;
}

/// <summary>セルに WPF の画像ソースを描画する列です。</summary>
public sealed class FastDataGridImageColumn : FastDataGridColumn
{
    public string ImageName { get => imageName; set { imageName = value ?? ""; Changed(nameof(ImageName)); } }
    private string imageName = "";

}


