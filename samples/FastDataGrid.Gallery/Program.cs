using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FastDataGrid.Demo;

namespace FastDataGrid.Gallery;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application();
        var layoutPath = args switch
        {
            ["--screenshot", _] => null,
            ["--layout-file", var file] => Path.GetFullPath(file),
            _ => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FastDataGrid.Gallery", "column-layouts.json")
        };
        var window = new GalleryWindow(layoutPath);
        if (args is ["--screenshot", var path])
            window.ContentRendered += async (_, _) =>
            {
                try
                {
                    await Comparison.NextFrame();
                    await window.Dispatcher.InvokeAsync(() => Save(window, path), DispatcherPriority.ApplicationIdle);
                    window.Close();
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
            };
        return app.Run(window);
    }

    private static void Save(Window window, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var visual = (Visual)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(((FrameworkElement)visual).ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(((FrameworkElement)visual).ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX,
            dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var output = File.Create(path);
        encoder.Save(output);
    }
}

internal sealed class GalleryWindow : Window
{
    private readonly Border viewport = new() { CornerRadius = new(8), ClipToBounds = true };
    private readonly DockPanel root = new();
    private readonly Border canvas = new() { Padding = new Thickness(24) };
    private readonly ComboBox kind = Choice("ComparisonControl", "表示コントロール",
        new[] { "標準 DataGrid", "最適化 DataGrid", "ListView / GridView", "FastDataGrid" }, 3);
    private readonly ComboBox count = Choice("RowCount", "件数", new[] { 100, 1000, 10000, 100000, 1000000 }, 1);
    private readonly ComboBox dataset = Choice("Dataset", "データセット", new[] { "ファイル一覧", "業務データ" }, 0);
    private readonly ComboBox theme = Choice("Theme", "テーマ", new[] { "ライト", "ダーク" }, 0);
    private readonly ComboBox height = Choice("RowHeight", "行高", new[] { 24, 28, 36, 44 }, 1);
    private readonly ComboBox columns = Choice("ColumnCount", "列数", new[] { 3, 7, 30, 100, 1000 }, 1);
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new(0, 9, 0, 0) };
    private readonly string? layoutPath;
    private readonly Dictionary<string, FastDataGridColumnState[]> columnLayouts;
    private SampleCollection rows = new(Array.Empty<SampleRow>());
    private GridAdapter? adapter;
    private string? activeColumnProfile;
    private int nextId;
    private int measurement;

    internal GalleryWindow(string? layoutPath)
    {
        this.layoutPath = layoutPath;
        var layouts = GalleryColumnLayouts.Load(layoutPath);
        columnLayouts = layouts.Profiles;
        if (layouts.DatasetIndex >= 0 && layouts.DatasetIndex < dataset.Items.Count)
            dataset.SelectedIndex = layouts.DatasetIndex;
        if (columns.Items.Contains(layouts.ColumnCount)) columns.SelectedItem = layouts.ColumnCount;
        Title = "FastDataGrid Gallery";
        Width = 1180;
        Height = 740;
        MinWidth = 660;
        MinHeight = 420;
        FontFamily = new("Segoe UI");
        canvas.Child = root;
        Content = canvas;
        var heading = new TextBlock { Text = "FastDataGrid Gallery", FontSize = 30, FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        var settings = new WrapPanel { Margin = new(0, 14, 0, 0) };
        DockPanel.SetDock(settings, Dock.Top);
        root.Children.Add(settings);
        AddSetting(settings, "表示コントロール", kind);
        AddSetting(settings, "データ", dataset);
        AddSetting(settings, "件数", count);
        AddSetting(settings, "列数", columns);
        AddSetting(settings, "行高 (DIP)", height);
        AddSetting(settings, "テーマ", theme);

        var actions = new WrapPanel { Margin = new(0, 8, 0, 12) };
        DockPanel.SetDock(actions, Dock.Top);
        root.Children.Add(actions);
        AddButton(actions, "ReplaceItems", "差し替え", LoadRows);
        AddButton(actions, "AddRow", "行を追加", () => { rows.Insert(0, new(nextId++, "追加行", "", "", "", "", "")); ShowStatus(); });
        AddButton(actions, "RemoveRow", "先頭行を削除", () => { if (rows.Count > 0) rows.RemoveAt(0); ShowStatus(); });
        AddButton(actions, "BulkUpdate", "一括更新", BulkUpdate);
        AddButton(actions, "ScrollEnd", "末尾へ", () => adapter?.Scroll(0, double.PositiveInfinity));
        AddButton(actions, "Measure", "再描画を計測", async () => await Measure());
        DockPanel.SetDock(status, Dock.Bottom);
        AutomationProperties.SetAutomationId(status, "MeasurementResult");
        AutomationProperties.SetName(status, "性能計測結果");
        root.Children.Add(status);
        root.Children.Add(viewport);
        foreach (var box in new[] { kind, theme, height, columns }) box.SelectionChanged += (_, _) => Build();
        count.SelectionChanged += (_, _) => LoadRows();
        dataset.SelectionChanged += (_, _) => { LoadRows(); Build(); };
        LoadRows();
        Build();
    }

    private void LoadRows()
    {
        var data = Comparison.Data((int)count.SelectedItem, dataset.SelectedIndex == 1);
        rows = new(data);
        nextId = data.Length;
        adapter?.SetItems(rows);
        ShowStatus("データを更新しました");
    }

    private void BulkUpdate()
    {
        var data = Comparison.Data((int)count.SelectedItem, dataset.SelectedIndex == 1);
        nextId = data.Length;
        rows.ReplaceAll(data);
        ShowStatus("一括更新しました");
    }

    private void Build()
    {
        CaptureColumnLayout();
        var dark = theme.SelectedIndex == 1;
        canvas.Background = dark ? new SolidColorBrush(Color.FromRgb(12, 19, 30)) : new SolidColorBrush(Color.FromRgb(235, 241, 248));
        Foreground = dark ? Brushes.GhostWhite : new SolidColorBrush(Color.FromRgb(26, 44, 70));
        adapter = Comparison.Create((GridKind)kind.SelectedIndex, (int)height.SelectedItem, (int)columns.SelectedItem, dark,
            office: dataset.SelectedIndex == 1);
        // Keep separate layouts for datasets and column counts with different column definitions.
        activeColumnProfile = FormattableString.Invariant($"{dataset.SelectedIndex}:{columns.SelectedItem}");
        if (adapter.Element is FastDataGrid grid)
        {
            grid.CanUserMarqueeSelect = true;
            grid.HighlightSelectionByColumn = true;
            foreach (var column in grid.Columns)
            {
                // Keep the file columns recognizable after reordering and start drag selection from metadata.
                var isFileColumn = column.AutomationId is "Icon-0" or "Name-1";
                column.ShowSelectionHighlight = isFileColumn;
                column.CanStartMarqueeSelection = !isFileColumn;
            }
            if (columnLayouts.TryGetValue(activeColumnProfile, out var layout) && layout is not null)
                grid.RestoreColumnLayout(layout);
        }
        adapter.SetItems(rows);
        viewport.Child = adapter.Element;
        ShowStatus();
    }

    private void CaptureColumnLayout()
    {
        if (activeColumnProfile is { } profile && adapter?.Element is FastDataGrid grid)
            columnLayouts[profile] = grid.CaptureColumnLayout();
    }

    protected override void OnClosed(EventArgs e)
    {
        CaptureColumnLayout();
        new GalleryColumnLayouts(dataset.SelectedIndex, (int)columns.SelectedItem, columnLayouts).Save(layoutPath);
        base.OnClosed(e);
    }

    private void ShowStatus(string note = "")
    {
        status.Text = $"{rows.Count:N0} 行  ·  {columns.SelectedItem} 列  ·  {VisualTreeHelper.GetDpi(this).DpiScaleX:P0} DPI スケール    {note}";
        AutomationProperties.SetName(status, $"性能計測結果 {status.Text}");
    }

    private async Task Measure()
    {
        if (adapter is not { } current) return;
        var id = ++measurement;
        var replacement = new SampleCollection(rows);
        var start = Stopwatch.GetTimestamp();
        current.SetItems(replacement);
        rows = replacement;
        try
        {
            await Comparison.NextFrame();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
            if (id == measurement && current == adapter)
                ShowStatus($"差し替えから描画＋入力キューまで {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms  ·  Visual {Comparison.VisualCount(current.Element):N0}");
        }
        catch (TimeoutException ex) { ShowStatus(ex.Message); }
    }

    private sealed class SampleCollection(IEnumerable<SampleRow> source) : ObservableCollection<SampleRow>(source)
    {
        internal void ReplaceAll(SampleRow[] items)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (var item in items) Items.Add(item);
            OnPropertyChanged(new(nameof(Count)));
            OnPropertyChanged(new("Item[]"));
            OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
        }
    }

    private static ComboBox Choice<T>(string id, string name, T[] options, int index)
    {
        var box = new GalleryComboBox { ItemsSource = options, SelectedIndex = index, MinWidth = 102, Padding = new(7, 4, 7, 4) };
        AutomationProperties.SetAutomationId(box, id);
        AutomationProperties.SetName(box, name);
        return box;
    }

    private sealed class GalleryComboBox : ComboBox
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new GalleryComboBoxAutomationPeer(this);
    }

    private sealed class GalleryComboBoxAutomationPeer(ComboBox owner) : ComboBoxAutomationPeer(owner)
    {
        public override object? GetPattern(PatternInterface patternInterface)
        {
            var provider = base.GetPattern(patternInterface);
            // WPF returns the closed ComboBox peer itself for Scroll, although it lacks IScrollProvider.
            return patternInterface == PatternInterface.Scroll && provider is not IScrollProvider ? null : provider;
        }
    }

    private static void AddSetting(Panel panel, string name, ComboBox box)
    {
        var stack = new StackPanel { Margin = new(0, 0, 12, 4) };
        stack.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 4) });
        stack.Children.Add(box);
        panel.Children.Add(stack);
    }

    private static void AddButton(Panel panel, string id, string name, Action action)
    {
        var button = new Button { Content = name, Padding = new(10, 5, 10, 5), Margin = new(0, 0, 8, 3) };
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        panel.Children.Add(button);
    }
}




