using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;

namespace FastDataGrid;

public abstract class FastDataGridColumn : INotifyPropertyChanged
{
    private string header = "";
    private string automationId = "";
    private double width = 160;
    private Binding? binding;
    private readonly Dictionary<(Type Type, string Property), PropertyDescriptor?> properties = new();

    public string Header { get => header; set { header = value ?? ""; Changed(nameof(Header)); } }
    public string AutomationId { get => automationId; set { automationId = value; Changed(nameof(AutomationId)); } }
    public double Width
    {
        get => width;
        set
        {
            if (!double.IsFinite(value) || value < 1 || value > 1_000_000)
                throw new ArgumentOutOfRangeException(nameof(value));
            if (width == value) return;
            width = value;
            Changed(nameof(Width));
        }
    }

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

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed(string property) => PropertyChanged?.Invoke(this, new(property));

    internal object? Read(object? item, CultureInfo culture, Type target)
    {
        var configuration = Binding;
        var path = configuration?.Path?.Path;
        var value = ValueSelector is null ? item : ValueSelector(item);
        if (ValueSelector is null && !string.IsNullOrEmpty(path) && path != ".")
        {
            foreach (var segment in Segments)
            {
                if (value is null) break;
                var key = (value.GetType(), segment);
                if (!properties.TryGetValue(key, out var property))
                {
                    property = TypeDescriptor.GetProperties(key.Item1).Find(segment, false);
                    if (properties.Count >= 256) properties.Clear();
                    properties[key] = property;
                }
                value = property?.GetValue(value);
            }
        }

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

    private string[] Segments => segments ??= Binding?.Path?.Path?.Split('.') ?? [];
    private string[]? segments;
    internal string Text(object? item, CultureInfo culture) =>
        Convert.ToString(Read(item, culture, typeof(string)), culture) ?? "";
}
public sealed class FastDataGridTextColumn : FastDataGridColumn;

public sealed class FastDataGridImageColumn : FastDataGridColumn
{
    public string ImageName { get => imageName; set { imageName = value ?? ""; Changed(nameof(ImageName)); } }
    private string imageName = "";

}


