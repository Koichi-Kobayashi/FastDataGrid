using System.Windows;
using System.Windows.Media;

namespace FastDataGrid;

public sealed record GridPalette(Brush Background, Brush Header, Brush Separator)
{
    public static GridPalette Light { get; } = new(Solid(0xFFFFFF), Solid(0xEDF2F8), Solid(0xC8D3DF));
    public static GridPalette Dark { get; } = new(Solid(0x141D2A), Solid(0x253246), Solid(0x475B72));

    public static void SetPalette(DependencyObject element, GridPalette value) => element.SetValue(GridSurface.PaletteProperty, value);
    public static GridPalette GetPalette(DependencyObject element) => (GridPalette)element.GetValue(GridSurface.PaletteProperty);

    private static SolidColorBrush Solid(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }
}

