using System.Collections;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using FastDataGrid;

namespace FastDataGrid.Demo;

internal enum GridKind { Standard, Optimized, ListView, Fast, Layered, LegacyScroll }

internal sealed record SampleRow(int Id, string Name, string Modified, string Kind, string Size, string Attributes, string Path)
{
    public ImageSource Icon => Comparison.Icon;
}

internal sealed record ColumnSpec(string Header, string Path, double Width, bool Image = false);

internal static class Comparison
{
    internal static readonly ColumnSpec[] Columns =
    [
        new("", nameof(SampleRow.Icon), 48, true),
        new("名前 / Name", nameof(SampleRow.Name), 270),
        new("更新日時", nameof(SampleRow.Modified), 155),
        new("種類", nameof(SampleRow.Kind), 100),
        new("サイズ", nameof(SampleRow.Size), 92),
        new("属性", nameof(SampleRow.Attributes), 96),
        new("フルパス", nameof(SampleRow.Path), 360)
    ];

    private static readonly ColumnSpec[] officeColumns =
    [
        new("", nameof(SampleRow.Icon), 48, true),
        new("伝票", nameof(SampleRow.Name), 270),
        new("更新日時", nameof(SampleRow.Modified), 155),
        new("区分", nameof(SampleRow.Kind), 100),
        new("金額", nameof(SampleRow.Size), 92),
        new("承認状況", nameof(SampleRow.Attributes), 96),
        new("担当部署 / 伝票", nameof(SampleRow.Path), 360)
    ];

    private static readonly string[] names =
    [
        "高橋", "髙橋", "山﨑", "𠮷野", "辻󠄀", "不︀", "日本語と English の混在", "絵文字 📁 👩‍💻",
        "全角ＡＢＣ・半角 ABC", "結合文字 cafe\u0301", "العربية · RTL",
        "長い文字列の表示例 — このファイル名は列の幅を超えるため末尾が省略されます"
    ];
    private static readonly string[] dates = Enumerable.Range(0, 28).Select(day => $"2026/11/{day + 1:00} 09:30").ToArray();
    private static readonly string[] sizes = Enumerable.Range(1, 128).Select(size => $"{size} KB").ToArray();

    private static readonly string[] amounts = Enumerable.Range(1, 128).Select(value => $"¥{value * 1000:N0}").ToArray();

    internal static SampleRow[] Data(int count, bool office = false)
    {
        var data = new SampleRow[count];
        for (var i = 0; i < count; i++)
        {
            var name = names[i % names.Length];
            data[i] = new(i, office ? $"{name} · 伝票 {i:D7}" : $"{name} · {i:D7}.txt",
                dates[i % dates.Length], office ? "請求書" : "テキスト", office ? amounts[i % amounts.Length] : sizes[i % sizes.Length],
                office ? "承認済み" : "Archive", office ? $"営業部 / 伝票 {i:D7}" : $@"C:\Samples\Documents\{i:D7}.txt");
        }
        return data;
    }

    internal static GridAdapter Create(GridKind kind, double rowHeight, int columnCount, bool dark = false,
        Func<global::FastDataGrid.FastDataGrid>? fastFactory = null, bool office = false)
    {
        var palette = dark ? GridPalette.Dark : GridPalette.Light;
        var text = dark ? Brushes.GhostWhite : Brushes.Black;
        if (kind is GridKind.Fast or GridKind.Layered or GridKind.LegacyScroll)
        {
            var grid = fastFactory?.Invoke() ?? new global::FastDataGrid.FastDataGrid();
            grid.RowHeight = rowHeight;
            grid.RowAutomationIdSelector = item => (item as SampleRow)?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            GridPalette.SetPalette(grid, palette);
            for (var i = 0; i < columnCount; i++)
            {
                var spec = Spec(i, office);
                FastDataGridColumn column = spec.Image ? new FastDataGridImageColumn { ImageName = "Document" } : new FastDataGridTextColumn();
                column.Header = spec.Header;
                column.Width = spec.Width;
                column.Binding = new Binding(spec.Path);
                column.AutomationId = $"{spec.Path}-{i}";
                grid.Columns.Add(column);
            }
            Setup(grid, text);
            return new(grid, source => grid.ItemsSource = source, grid.ScrollToOffsets);
        }
        if (kind == GridKind.ListView)
        {
            var view = new GridView { AllowsColumnReorder = false };
            var list = new ListView { View = view, Background = palette.Background, BorderThickness = new(0) };
            var rowStyle = new Style(typeof(ListViewItem));
            rowStyle.Setters.Add(new Setter(FrameworkElement.HeightProperty, rowHeight));
            rowStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            rowStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            list.ItemContainerStyle = rowStyle;
            var header = new Style(typeof(GridViewColumnHeader));
            header.Setters.Add(new Setter(FrameworkElement.HeightProperty, 32d));
            header.Setters.Add(new Setter(Control.BackgroundProperty, palette.Header));
            header.Setters.Add(new Setter(Control.ForegroundProperty, text));
            view.ColumnHeaderContainerStyle = header;
            for (var i = 0; i < columnCount; i++)
            {
                var spec = Spec(i, office);
                view.Columns.Add(new GridViewColumn { Header = spec.Header, Width = spec.Width, CellTemplate = Template(spec) });
            }
            Virtualize(list);
            Setup(list, text);
            return new(list, source => list.ItemsSource = source, (x, y) => Scroll(list, x, y));
        }

        var dataGrid = new DataGrid
        {
            AutoGenerateColumns = false, EnableRowVirtualization = true, EnableColumnVirtualization = true,
            IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false, CanUserReorderColumns = false,
            CanUserSortColumns = false, CanUserResizeColumns = false, RowHeight = rowHeight, ColumnHeaderHeight = 32,
            HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.None,
            Background = palette.Background, RowBackground = palette.Background, BorderThickness = new(0),
        };
        var headerStyle = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, palette.Header));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, text));
        dataGrid.ColumnHeaderStyle = headerStyle;
        if (kind == GridKind.Optimized)
        {
            var cellStyle = new Style(typeof(DataGridCell));
            var template = new ControlTemplate(typeof(DataGridCell))
            {
                VisualTree = new FrameworkElementFactory(typeof(ContentPresenter))
            };
            cellStyle.Setters.Add(new Setter(Control.TemplateProperty, template));
            dataGrid.CellStyle = cellStyle;
        }
        for (var i = 0; i < columnCount; i++)
        {
            var spec = Spec(i, office);
            DataGridColumn column;
            if (spec.Image)
                column = new DataGridTemplateColumn { CellTemplate = Template(spec) };
            else
            {
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
                style.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
                style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(8, 0, 8, 0)));
                column = new DataGridTextColumn { Binding = new Binding(spec.Path), ElementStyle = style };
            }
            column.Header = spec.Header;
            column.Width = spec.Width;
            dataGrid.Columns.Add(column);
        }
        Virtualize(dataGrid);
        // WPF computes CellsPanelHorizontalOffset from the fractional scroll offset and
        // the arranged position. Rounding the latter can make the Select All button's width negative.
        Setup(dataGrid, text, useLayoutRounding: false);
        return new(dataGrid, source => dataGrid.ItemsSource = source, (x, y) => Scroll(dataGrid, x, y));
    }

    private static ColumnSpec Spec(int i, bool office) => i < Columns.Length ? (office ? officeColumns : Columns)[i] : new($"追加列 {i + 1}", nameof(SampleRow.Path), 180);

    private static void Setup(FrameworkElement element, Brush text, bool useLayoutRounding = true)
    {
        element.SetValue(Control.ForegroundProperty, text);
        element.SetValue(Control.FontFamilyProperty, new FontFamily("Segoe UI"));
        element.SetValue(Control.FontSizeProperty, 14d);
        element.Language = System.Windows.Markup.XmlLanguage.GetLanguage("ja-JP");
        TextOptions.SetTextFormattingMode(element, TextFormattingMode.Display);
        element.UseLayoutRounding = useLayoutRounding;
        AutomationProperties.SetAutomationId(element, "GalleryGrid");
        AutomationProperties.SetName(element, "データ一覧");
    }

    private static void Virtualize(ItemsControl list)
    {
        ScrollViewer.SetCanContentScroll(list, true);
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
        VirtualizingPanel.SetCacheLength(list, new VirtualizationCacheLength(0));
    }

    private static DataTemplate Template(ColumnSpec spec)
    {
        var element = new FrameworkElementFactory(spec.Image ? typeof(Image) : typeof(TextBlock));
        element.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        if (spec.Image)
        {
            element.SetValue(FrameworkElement.WidthProperty, 18d);
            element.SetValue(FrameworkElement.HeightProperty, 18d);
            element.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            element.SetBinding(Image.SourceProperty, new Binding(spec.Path));
        }
        else
        {
            element.SetBinding(TextBlock.TextProperty, new Binding(spec.Path));
            element.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        }
        return new DataTemplate { VisualTree = element };
    }

    private static void Scroll(FrameworkElement owner, double x, double y)
    {
        if (FindViewer(owner) is not { } viewer) return;
        viewer.ScrollToHorizontalOffset(x);
        viewer.ScrollToVerticalOffset(y);
    }

    internal static ScrollViewer? FindViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindViewer(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
        return null;
    }

    internal static int VisualCount(DependencyObject root)
    {
        var count = 1;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            count += VisualCount(VisualTreeHelper.GetChild(root, i));
        return count;
    }

    internal static Task<TimeSpan> NextFrame(Func<bool>? ready = null)
    {
        var source = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler? render = null;
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        void Cleanup() { CompositionTarget.Rendering -= render; timeout.Stop(); }
        render = (_, e) =>
        {
            if (ready is not null && !ready()) return;
            Cleanup();
            source.TrySetResult(((RenderingEventArgs)e).RenderingTime);
        };
        timeout.Tick += (_, _) => { Cleanup(); source.TrySetException(new TimeoutException("WPF rendering callback was not delivered.")); };
        timeout.Start();
        CompositionTarget.Rendering += render;
        return source.Task;
    }

    internal static ImageSource Icon { get; } = MakeIcon();
    private static ImageSource MakeIcon()
    {
        var group = new DrawingGroup();
        using (var context = group.Open())
        {
            context.DrawRoundedRectangle(Brushes.DodgerBlue, null, new Rect(2, 0, 14, 18), 2, 2);
            context.DrawRectangle(Brushes.White, null, new Rect(5, 6, 8, 1));
            context.DrawRectangle(Brushes.White, null, new Rect(5, 9, 8, 1));
            context.DrawRectangle(Brushes.White, null, new Rect(5, 12, 5, 1));
        }
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }
}

internal sealed record GridAdapter(FrameworkElement Element, Action<IEnumerable> SetItems, Action<double, double> Scroll);



