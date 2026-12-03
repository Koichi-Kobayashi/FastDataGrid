using System.Windows;
using System.Windows.Media;

namespace FastDataGrid;

public sealed partial class FastDataGrid
{
    public static readonly DependencyProperty BackgroundProperty = RegisterBrush(nameof(Background), PaletteBrushChanged);
    public static readonly DependencyProperty HeaderBackgroundProperty = RegisterBrush(nameof(HeaderBackground), PaletteBrushChanged);
    public static readonly DependencyProperty SeparatorBrushProperty = RegisterBrush(nameof(SeparatorBrush), PaletteBrushChanged);
    public static readonly DependencyProperty SelectionBackgroundProperty = RegisterBrush(nameof(SelectionBackground), SelectionBrushChanged);
    public static readonly DependencyProperty RowHoverBackgroundProperty = RegisterBrush(nameof(RowHoverBackground),
        (sender, _) => ((FastDataGrid)sender).surface.HoverBrushChanged());
    public static readonly DependencyProperty MarqueeBackgroundProperty = RegisterBrush(nameof(MarqueeBackground), SelectionBrushChanged);
    public static readonly DependencyProperty FocusBorderBrushProperty = RegisterBrush(nameof(FocusBorderBrush), SelectionBrushChanged);

    public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush? HeaderBackground { get => (Brush?)GetValue(HeaderBackgroundProperty); set => SetValue(HeaderBackgroundProperty, value); }
    public Brush? SeparatorBrush { get => (Brush?)GetValue(SeparatorBrushProperty); set => SetValue(SeparatorBrushProperty, value); }
    public Brush? SelectionBackground { get => (Brush?)GetValue(SelectionBackgroundProperty); set => SetValue(SelectionBackgroundProperty, value); }
    public Brush? RowHoverBackground { get => (Brush?)GetValue(RowHoverBackgroundProperty); set => SetValue(RowHoverBackgroundProperty, value); }
    public Brush? MarqueeBackground { get => (Brush?)GetValue(MarqueeBackgroundProperty); set => SetValue(MarqueeBackgroundProperty, value); }
    public Brush? FocusBorderBrush { get => (Brush?)GetValue(FocusBorderBrushProperty); set => SetValue(FocusBorderBrushProperty, value); }

    private static DependencyProperty RegisterBrush(string name, PropertyChangedCallback changed) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(FastDataGrid), new FrameworkPropertyMetadata(null, changed));

    private static void PaletteBrushChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) =>
        ((FastDataGrid)sender).surface.RequestDraw();

    private static void SelectionBrushChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) =>
        ((FastDataGrid)sender).surface.SelectionBrushesChanged(e.Property == FocusBorderBrushProperty);
}
