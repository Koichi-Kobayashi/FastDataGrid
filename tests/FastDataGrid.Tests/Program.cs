using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FastDataGrid.Demo;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private static int checks;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--gallery", var executable]) return TestGallery(executable);
        if (args is ["--lifetime-client", var pipe])
        {
            try { RunLifetimeClient(pipe); return 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        if (args is ["--client", var handle, var stage, var scale])
        {
            try { RunClient(long.Parse(handle), stage, double.Parse(scale, System.Globalization.CultureInfo.InvariantCulture)); return 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                Geometry();
                ColumnLayoutState();
                RowSelectionRanges();
                SelectionDataChanges();
                await GroupedRows();
                // Check collection before the suite exercises cross-process UI Automation.
                await Lifecycle();
                await WindowTests();
                await ColumnAutoFit();
                await AutomationScrollLimits();
                await AutomationSelectionTests();
                await AutomationVirtualizationTests();
                await AutomationUnindexedKeys();
                await AutomationClientLifetime();
                await MarqueeSelectionTests();
                await ColumnSelectionHighlightTests();
                await AppearanceBrushTests();
                await DetailColumnRenderingTests();
                await SelectionPreviewTests();
                await ScrollDrawingTests();
                await ComparisonGridHorizontalScroll();
                CollationOrdering();
                await SortingUpdatedKeys();
                await SortingBindingReaders();
                await TypedSorting();
                await SortingTests();
                Console.WriteLine($"PASS: {checks} assertions in STA host, plus external UIA assertions.");
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }

    private static void Geometry()
    {
        Equal(new IndexRange(0, 0), IndexRange.Rows(0, 0, 200, 28));
        Equal(new IndexRange(1, 2), IndexRange.Rows(10, 28, 28, 28));
        Equal(new IndexRange(0, 2), IndexRange.Rows(10, 27.5, 28, 28));
        var xaml = """
            <fast:FastDataGrid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:fast="clr-namespace:FastDataGrid;assembly=FastDataGrid" AutomationProperties.AutomationId="XamlGrid">
              <fast:FastDataGrid.Columns>
                <fast:FastDataGridTextColumn Header="Name" Width="125" Binding="{Binding Name}" />
              </fast:FastDataGrid.Columns>
            </fast:FastDataGrid>
            """;
        var declared = (FastDataGrid)System.Windows.Markup.XamlReader.Parse(xaml);
        Equal("XamlGrid", AutomationProperties.GetAutomationId(declared));
        Equal("Name", declared.Columns[0].Binding?.Path.Path);
        var cols = new ColumnLayout();
        cols.Reset(new[] { new FastDataGridTextColumn { Width = 100 }, new FastDataGridTextColumn { Width = 150 } });
        Equal(new IndexRange(0, 1), cols.Visible(0, 100));
        Equal(new IndexRange(0, 2), cols.Visible(99, 2));
        Equal(new IndexRange(1, 2), cols.Visible(100, 100));
        Equal(1, cols.Hit(100));
        Equal(-1, cols.Hit(250));
        Equal(new IndexRange(), cols.Visible(0, 0));
        Equal(0, cols.InsertionSlot(-1));
        Equal(0, cols.InsertionSlot(49));
        Equal(1, cols.InsertionSlot(50));
        Equal(1, cols.InsertionSlot(174));
        Equal(2, cols.InsertionSlot(175));
        Equal(2, cols.InsertionSlot(251));
        Equal(0, FastDataGrid.MoveIndex(0, 1));
        Equal(1, FastDataGrid.MoveIndex(0, 2));
        Equal(0, FastDataGrid.MoveIndex(1, 0));
        var first = new FastDataGridTextColumn { Width = 25 };
        var second = new FastDataGridTextColumn { Width = 75 };
        declared.Columns.Clear();
        declared.Columns.Add(first);
        declared.Columns.Add(second);
        declared.Columns.Insert(1, first);
        Equal(125d, declared.Layout.Extent);
        declared.Columns.Move(2, 0);
        Equal(75d, declared.Layout.Start(1));
        declared.Columns.Remove(first);
        first.Width = 40;
        Equal(115d, declared.Layout.Extent);
        declared.Columns[0] = first;
        Equal(80d, declared.Layout.Extent);
        declared.Columns.Clear();
        Equal(0d, declared.Layout.Extent);
    }

    private static void ColumnLayoutState()
    {
        var grid = new FastDataGrid();
        var first = new FastDataGridTextColumn { AutomationId = "name", Width = 120 };
        var second = new FastDataGridTextColumn { AutomationId = "size", Width = 90 };
        var added = new FastDataGridTextColumn { AutomationId = "new", Width = 70 };
        var duplicate = new FastDataGridTextColumn { AutomationId = "duplicate", Width = 60 };
        var anonymous = new FastDataGridTextColumn { Width = 25 };
        foreach (var column in new[] { first, anonymous, added, second, duplicate, duplicate })
            grid.Columns.Add(column);
        Equal(true, grid.CaptureColumnLayout().SequenceEqual(
            new FastDataGridColumnState[] { new("name", 120), new("new", 70), new("size", 90) }));

        grid.RestoreColumnLayout(
            [new("removed", 45), new("size", 105.5), new("new", 100), new("new", 200),
             new("name", double.NaN), new("duplicate", 200), new("Name", 400), null!]);
        Equal(true, grid.Columns.SequenceEqual(new[] { second, anonymous, added, first, duplicate, duplicate }));
        Equal(105.5, second.Width);
        Equal(120d, first.Width);
        Equal(70d, added.Width);
        Equal(60d, duplicate.Width);
        Equal(25d, anonymous.Width);
        var state = JsonSerializer.Deserialize<FastDataGridColumnState[]>(JsonSerializer.Serialize(grid.CaptureColumnLayout()))!;
        var updates = 0;
        grid.Columns.CollectionChanged += (_, _) => updates++;
        grid.RestoreColumnLayout(state);
        Equal(0, updates);
        Equal(true, grid.CaptureColumnLayout().SequenceEqual(state));
    }

    private static void RowSelectionRanges()
    {
        // Compare every possible short block move with a list of stable test identities.
        const int count = 6;
        for (var mask = 0; mask < 1 << count; mask++)
            for (var length = 1; length <= count; length++)
                for (var from = 0; from <= count - length; from++)
                    for (var to = 0; to <= count - length; to++)
                    {
                        var model = new RowSelection();
                        var source = Enumerable.Range(0, count).ToList();
                        foreach (var row in source)
                            if ((mask & (1 << row)) != 0) model.Toggle(row);
                        model.Move(from, to, length, count);
                        var moved = source.GetRange(from, length);
                        source.RemoveRange(from, length);
                        source.InsertRange(to, moved);
                        var expected = Enumerable.Range(0, count).Where(i => (mask & (1 << source[i])) != 0);
                        Equal(true, expected.SequenceEqual(Enumerable.Range(0, model.Count).Select(model.RowAt)));
                    }
    }

    private static void SelectionDataChanges()
    {
        var a = new Row("a", "same");
        var b = new Row("b", "same");
        var c = new Row("c", "same");
        var d = new Row("d", "same");
        var items = new ObservableCollection<Row> { a, b, c, d };
        var grid = new FastDataGrid { SelectedItem = b, ItemsSource = items };
        var host = new Grid();
        host.Children.Add(grid);
        var events = new List<(int Before, int After)>();
        host.AddHandler(FastDataGrid.SelectionChangedEvent, new FastDataGridSelectionChangedEventHandler((_, e) =>
        {
            Equal(grid, e.OriginalSource);
            events.Add((e.PreviousCount, e.SelectedCount));
        }));
        Equal(1, grid.SelectedIndex);
        Equal(b, grid.SelectedItem);
        grid.SelectRowByInput(3, ModifierKeys.Shift);
        Equal(true, grid.SelectedItems.SequenceEqual(new[] { b, c, d }));
        Equal(d, grid.SelectedItem);
        grid.SelectRowByInput(2, ModifierKeys.Control);
        Equal(true, grid.SelectedItems.SequenceEqual(new[] { b, d }));
        Equal(2, events.Count);
        items.Insert(1, new Row("inserted", "same"));
        items.Move(4, 0);
        Equal(true, grid.SelectedItems.SequenceEqual(new[] { d, b }));
        Equal(b, grid.SelectedItem);
        Equal(3, grid.SelectedIndex);
        Equal(2, events.Count);
        items.RemoveAt(0);
        Equal(b, grid.SelectedItems.Single());
        Equal((2, 1), events[^1]);
        items[2] = new Row("replacement", "same");
        Equal(0, grid.SelectedItems.Count);
        Equal(-1, grid.SelectedIndex);
        Equal((1, 0), events[^1]);

        grid.SelectedItem = a;
        items.Clear();
        Equal(-1, grid.SelectedIndex);
        grid.ItemsSource = new[] { b, c };
        grid.SelectedIndex = 20;
        Equal(-1, grid.SelectedIndex);
        grid.SelectedIndex = 1;
        grid.ItemsSource = new[] { b, c };
        Equal(-1, grid.SelectedIndex);
        Equal(null, grid.SelectedItem);

        var million = new VirtualRows();
        grid.ItemsSource = million;
        grid.SelectedIndex = 0;
        var reads = million.Reads;
        grid.SelectRowByInput(9_999, ModifierKeys.Shift);
        Equal(10_000, grid.SelectedItems.Count);
        Equal(true, million.Reads - reads <= 1);
        reads = million.Reads;
        Equal(true, grid.HandleSelectionKey(Key.A, ModifierKeys.Control));
        Equal(1_000_000, grid.SelectedItems.Count);
        Equal(true, million.Reads - reads <= 1);
        Equal(new IndexRange(0, 1_000_000), grid.SelectedRows.Intersect(new(0, 1_000_000)).Single());
        Equal("999999", ((Row)grid.SelectedItems[999_999]!).Id);
        using var selected = grid.SelectedItems.GetEnumerator();
        Equal(true, selected.MoveNext());
        grid.SelectionMode = DataGridSelectionMode.Single;
        Equal(1, grid.SelectedItems.Count);
        var failedAsExpected = false;
        try { selected.MoveNext(); }
        catch (InvalidOperationException) { failedAsExpected = true; }
        Equal(true, failedAsExpected);
        Equal(false, grid.HandleSelectionKey(Key.A, ModifierKeys.Control));
    }

    private static async Task WindowTests()
    {
        var items = new VirtualRows();
        var grid = new FastDataGrid { ItemsSource = items, RowAutomationIdSelector = item => ((Row)item!).Id };
        AutomationProperties.SetAutomationId(grid, "ProbeGrid");
        AutomationProperties.SetName(grid, "FastDataGrid external probe");
        for (var i = 0; i < 400; i++)
            grid.Columns.Add(new FastDataGridTextColumn { Header = $"Header {i}", AutomationId = $"c{i}",
                Binding = new Binding(nameof(Row.Name)), Width = 125 });
        var window = new Window { Width = 560, Height = 330, Content = grid, Title = "FastDataGrid tests" };
        try
        {
            await Paint(() => window.Show());
            Equal(1_000_000, grid.RowCount);
            Equal(true, items.Reads is > 0 and < 500);
            Equal(new FastDataGridHit(-1, 1), grid.HitTestCell(new Point(125, 10)));
            Equal(new FastDataGridHit(0, 0), grid.HitTestCell(new Point(0, GridSurface.HeaderHeight)));
            Equal(null, grid.HitTestCell(new Point(-1, 40)));
            var visuals = Comparison.VisualCount(grid);
            await External(window, "initial");
            await Paint(() => grid.ScrollToOffsets(0, 0));

            grid.SelectedIndex = 0;
            var readsBeforeScrollPattern = items.Reads;
            await External(window, "scroll-pattern");
            await Paint(() => { });
            Equal(grid.Surface.ExtentWidth - grid.Surface.ViewportWidth, grid.HorizontalOffset);
            Equal(0d, grid.VerticalOffset);
            Equal(0, grid.SelectedIndex);
            Equal("0", ((Row)grid.SelectedItem!).Id);
            Equal(visuals, Comparison.VisualCount(grid));
            var drawn = grid.Surface.VisibleRows;
            Equal(drawn.End - drawn.Start, grid.Surface.RetainedRowDrawings.Count);
            Equal(true, items.Reads - readsBeforeScrollPattern < 3500);
            grid.ClearSelection();

            await Paint(() => grid.ScrollToOffsets(0, 0));
            var readsBeforeTable = items.Reads;
            await External(window, "table");
            Equal(0d, grid.HorizontalOffset);
            Equal(0d, grid.VerticalOffset);
            Equal(visuals, Comparison.VisualCount(grid));
            Equal(true, items.Reads - readsBeforeTable < 500);

            var readBefore = items.Reads;
            await Paint(() => grid.ScrollIntoView(999_999, 399));
            Equal(999_999, grid.Surface.VisibleRows.End - 1);
            Equal(399, grid.Surface.VisibleColumns.End - 1);
            Equal(visuals, Comparison.VisualCount(grid));
            Equal(true, items.Reads - readBefore < 500);
            await External(window, "scrolled");
            var offset = grid.VerticalOffset;
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120)
            {
                RoutedEvent = Mouse.MouseWheelEvent
            };
            await Paint(() => grid.Surface.RaiseEvent(wheel));
            Equal(true, grid.VerticalOffset < offset);
            var home = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(grid),
                Environment.TickCount, Key.Home) { RoutedEvent = Keyboard.KeyDownEvent };
            await Paint(() => grid.RaiseEvent(home));
            Equal(0d, grid.VerticalOffset);

            await Paint(() => window.Width = 750);
            Equal(true, grid.Surface.ViewportWidth > 650);
            await Paint(() => grid.Columns[0].Width = 140);
            await Paint(() => grid.ScrollToOffsets(75, 0));
            Equal(0, grid.HitColumnResizeGrip(new Point(63, 10)));
            Equal(0, grid.HitColumnResizeGrip(new Point(65, 10)));
            Equal(-1, grid.HitColumnResizeGrip(new Point(56, 10)));
            Equal(-1, grid.HitColumnResizeGrip(new Point(63, GridSurface.HeaderHeight)));
            grid.CanUserResizeColumns = false;
            Equal(-1, grid.HitColumnResizeGrip(new Point(63, 10)));
            grid.CanUserResizeColumns = true;
            var beforeWidthChange = items.Reads;
            await Paint(() => grid.Columns[0].Width = 170);
            Equal(0, grid.HitColumnResizeGrip(new Point(93, 10)));
            Equal(grid.Surface.Bounds(-1, 1).Left, grid.Surface.Bounds(0, 1).Left);
            Equal(grid.Surface.Bounds(-1, 1).Right, grid.Surface.Bounds(0, 1).Right);
            Equal(visuals, Comparison.VisualCount(grid));
            Equal(true, items.Reads - beforeWidthChange < 250);
            await Paint(() => grid.Columns[0].Width = 140);

            var sortedColumn = grid.Columns[0];
            sortedColumn.SortKeySelector = item => int.Parse(((Row)item!).Id);
            Equal(true, await grid.SortAsync(sortedColumn, ListSortDirection.Descending));
            await Paint(() => grid.ScrollToOffsets(0, 0));
            grid.SelectedIndex = 0;
            Equal("999999", ((Row)grid.SelectedItem!).Id);
            var originalLayout = grid.CaptureColumnLayout();
            var readsBeforeMove = items.Reads;
            await Paint(() => grid.RestoreColumnLayout([originalLayout[1], originalLayout[2], originalLayout[0] with { Width = 165 }]));
            Equal(sortedColumn, grid.SortColumn);
            Equal((ListSortDirection?)ListSortDirection.Descending, grid.SortDirection);
            Equal("999999", ((Row)grid.SelectedItem!).Id);
            Equal(165d, sortedColumn.Width);
            Equal("row-999999", grid.CellText(0, 2));
            Equal(grid.Surface.Bounds(-1, 2).Left, grid.Surface.Bounds(0, 2).Left);
            Equal(grid.Surface.Bounds(-1, 2).Right, grid.Surface.Bounds(0, 2).Right);
            Equal(visuals, Comparison.VisualCount(grid));
            Equal(true, items.Reads - readsBeforeMove < 250);
            await External(window, "column-reordered");
            await Paint(() => grid.RestoreColumnLayout(originalLayout));
            Equal(140d, sortedColumn.Width);

            var row = new Row("stable", "original");
            var replacement = new ObservableCollection<Row> { row };
            await Paint(() => grid.ItemsSource = replacement);
            Equal(1, grid.RowCount);
            Equal(0d, grid.VerticalOffset);
            Equal(new FastDataGridHit(-1, 1), grid.HitTestCell(new Point(140, 10)));
            var initial = Capture(grid);
            await Paint(() => row.Name = "髙橋 𠮷野 辻󠄀 不︀ 👩‍💻 العربية 結合文字");
            var unicode = Capture(grid);
            Equal(false, initial.SequenceEqual(unicode));
            await Paint(() => GridPalette.SetPalette(grid, GridPalette.Dark));
            Equal(false, unicode.SequenceEqual(Capture(grid)));
            await Paint(() => replacement.Insert(0, new Row("inserted", "inserted")));
            Equal(2, grid.RowCount);
            await External(window, "replaced");
            await Paint(() => replacement.RemoveAt(1));
            Equal(1, grid.RowCount);
            await Paint(replacement.Clear);
            Equal(0, grid.RowCount);
            Equal(null, grid.HitTestCell(new Point(15, 45)));
            for (var index = 0; index < 16; index++)
            {
                await Paint(() => grid.ItemsSource = new[] { row });
                await Paint(() => grid.ItemsSource = replacement);
                Equal(0, grid.RowCount);
            }
        }
        finally { window.Close(); }
    }

    private static async Task AutomationSelectionTests()
    {
        var items = new VirtualRows();
        var grid = new FastDataGrid { ItemsSource = items, RowAutomationIdSelector = item => ((Row)item!).Id };
        AutomationProperties.SetAutomationId(grid, "ProbeGrid");
        grid.Columns.Add(new FastDataGridTextColumn { Width = 175, Binding = new Binding(nameof(Row.Name)) });
        var window = new Window { Width = 480, Height = 340, Content = grid };
        try
        {
            await Paint(window.Show);
            await Paint(grid.SelectAll);
            Equal(1_000_000, grid.SelectedItems.Count);
            var reads = items.Reads;
            var visuals = Comparison.VisualCount(grid);
            await External(window, "selection");
            Equal(true, items.Reads - reads < 1_000);
            Equal(visuals, Comparison.VisualCount(grid));
            Equal(2, grid.SelectedItems.Count);
            Equal("999999", ((Row)grid.SelectedItems[1]!).Id);
            Equal(999_999, grid.Surface.VisibleRows.End - 1);

            await Paint(() =>
            {
                grid.SelectionMode = DataGridSelectionMode.Single;
                grid.ScrollToOffsets(0, 0);
            });
            await External(window, "selection-single");
            Equal(1, grid.SelectedItems.Count);
            Equal(1, grid.SelectedIndex);
            await Paint(() => grid.IsEnabled = false);
            await External(window, "selection-disabled");
            Equal(1, grid.SelectedIndex);
        }
        finally { window.Close(); }
    }

    private static async Task AutomationVirtualizationTests()
    {
        var items = new VirtualRows();
        var grid = new FastDataGrid
        {
            ItemsSource = items,
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("ja-JP"),
            RowAutomationIdSelector = item => ((Row)item!).Id,
            RowAutomationIdLookup = key => int.TryParse(key, out var index) ? index : -1
        };
        grid.SelectedIndex = 999_999;
        AutomationProperties.SetAutomationId(grid, "ProbeGrid");
        grid.Columns.Add(new FastDataGridTextColumn { Width = 175, Binding = new Binding(nameof(Row.Name)) });
        var window = new Window { Width = 480, Height = 340, Content = grid };
        try
        {
            await Paint(window.Show);
            var reads = items.Reads;
            var visuals = Comparison.VisualCount(grid);
            await External(window, "virtualized-search");
            Equal(0d, grid.VerticalOffset);
            Equal(true, items.Reads - reads < 250);
            Equal(visuals, Comparison.VisualCount(grid));

            var peer = UIElementAutomationPeer.FromElement(grid);
            var stale = peer.GetChildren().Single(p => p.GetAutomationId() == "row-key/999999");
            var staleProvider = (IVirtualizedItemProvider)stale.GetPattern(PatternInterface.VirtualizedItem);
            grid.RowAutomationIdSelector = null;
            var rejected = false;
            try { staleProvider.Realize(); }
            catch (ElementNotAvailableException) { rejected = true; }
            Equal(true, rejected);
            Equal(0d, grid.VerticalOffset);

            await External(window, "virtualized-realize");
            Equal(999_998, grid.SelectedIndex);
            Equal("999998", ((Row)grid.SelectedItem!).Id);
            Equal(true, grid.VerticalOffset > 0);
            var visible = grid.Surface.VisibleRows;
            Equal(true, visible.Start <= 999_998 && 999_998 < visible.End);
            Equal(visuals, Comparison.VisualCount(grid));
        }
        finally { window.Close(); }
    }

    private static async Task SelectionPreviewTests()
    {
        var items = new ObservableCollection<string>(Enumerable.Repeat("髙橋 𠮷野 👩‍💻", 40));
        var grid = new FastDataGrid { ItemsSource = items };
        grid.SetValue(Control.ForegroundProperty, new SolidColorBrush(Colors.Black));
        var valueReads = 0;
        grid.Columns.Add(new FastDataGridTextColumn
        {
            Header = "名前", Width = 600,
            ValueSelector = item => { valueReads++; return item; }
        });
        var window = new Window { Width = 460, Height = 270, Content = grid };
        var surface = grid.Surface;
        var preview = surface.EnableSelectionPreview(retainBackground: true);
        try
        {
            await Paint(window.Show);
            var unselected = Capture(surface);
            var formats = preview.TextFormats;
            var bodyDraws = preview.BodyDraws;
            var reads = valueReads;
            var visuals = Comparison.VisualCount(grid);
            Equal(true, formats > 0);
            await Paint(() => grid.SelectedIndex = 0);
            var selected = Capture(surface);
            Equal(false, unselected.SequenceEqual(selected));
            Equal(bodyDraws, preview.BodyDraws);
            Equal(formats, preview.TextFormats);
            Equal(reads, valueReads);
            Equal(visuals, Comparison.VisualCount(grid));

            await Paint(() => grid.ScrollToOffsets(40, 140));
            Equal(true, preview.BodyDraws > bodyDraws);
            var scrolled = Capture(surface);
            bodyDraws = preview.BodyDraws;
            await Paint(() => grid.SelectedIndex = 10);
            Equal(false, scrolled.SequenceEqual(Capture(surface)));
            Equal(bodyDraws, preview.BodyDraws);
            await Paint(() => grid.ClearSelection());
            Equal(true, scrolled.SequenceEqual(Capture(surface)));

            await Paint(() => grid.ScrollToOffsets(0, 0));
            await Paint(() => grid.SelectedIndex = 0);
            await Paint(() => items.Insert(0, items[0]));
            Equal(1, grid.SelectedIndex);
            Equal(false, selected.SequenceEqual(Capture(surface)));
            await Paint(grid.ClearSelection);
            Equal(true, unselected.SequenceEqual(Capture(surface)));

            var baseline = surface.EnableSelectionPreview(retainBackground: false);
            await Paint(() => { });
            formats = baseline.TextFormats;
            bodyDraws = baseline.BodyDraws;
            await Paint(() => grid.SelectedIndex = 0);
            Equal(true, selected.SequenceEqual(Capture(surface)));
            Equal(true, baseline.BodyDraws > bodyDraws);
            Equal(true, baseline.TextFormats > formats);

            var viewModel = new SelectionViewModel { Index = 2 };
            grid.SetBinding(FastDataGrid.SelectedIndexProperty, new Binding(nameof(SelectionViewModel.Index)) { Source = viewModel });
            await Paint(() => { });
            Equal(2, grid.SelectedIndex);
            Equal(2, surface.HitBodyRow(new Point(10, GridSurface.HeaderHeight + 2 * grid.RowHeight)));
            Equal(-1, surface.HitBodyRow(new Point(10, GridSurface.HeaderHeight - 1)));
            await Paint(() => grid.HandleSelectionKey(Key.Down, ModifierKeys.Control));
            Equal(2, grid.SelectedIndex);
            await Paint(() => grid.HandleSelectionKey(Key.Space, ModifierKeys.Control));
            Equal(3, grid.SelectedIndex);
            Equal(2, grid.SelectedItems.Count);
            Equal(3, viewModel.Index);
            await Paint(() => viewModel.Index = 4);
            Equal(4, grid.SelectedIndex);
            Equal(1, grid.SelectedItems.Count);
        }
        finally { window.Close(); }
    }

    private static async Task ScrollDrawingTests()
    {
        var items = new ObservableCollection<Row>(Enumerable.Range(0, 40)
            .Select(i => new Row(i.ToString(), $"髙橋・𠮷野 {i} 👩‍💻 العربية")));
        var grid = new FastDataGrid { ItemsSource = items };
        for (var i = 0; i < 3; i++)
            grid.Columns.Add(new FastDataGridTextColumn
            {
                Header = $"Column {i}", Width = 260,
                ValueSelector = item => ((Row)item!).Name
            });
        var window = new Window { Width = 460, Height = 280, Content = grid };
        var surface = grid.Surface;
        try
        {
            await Paint(window.Show);
            // 同じ文字列・同じ列幅でも、列が異なればキャッシュの描画位置を補正する。
            var repeatedText = Capture(surface);
            await Paint(() => surface.RetainScrollDrawing = false);
            Equal(true, repeatedText.SequenceEqual(Capture(surface)));
            await Paint(() => surface.RetainScrollDrawing = true);
            var previousRows = surface.VisibleRows;
            var columns = surface.VisibleColumns;
            var visualCount = Comparison.VisualCount(grid);
            var originalDrawings = surface.RetainedRowDrawings.ToDictionary();
            Equal(previousRows.End - previousRows.Start, originalDrawings.Count);
            await Paint(() => grid.ScrollToOffsets(12, 0));
            Equal(previousRows, surface.VisibleRows);
            Equal(columns, surface.VisibleColumns);
            Equal(originalDrawings.Count, surface.RetainedRowDrawings.Count);
            foreach (var (row, drawing) in originalDrawings)
                Equal(drawing, surface.RetainedRowDrawings[row]);

            await Paint(() => grid.ScrollToOffsets(12, 2 * grid.RowHeight));
            var scrolledRows = surface.VisibleRows;
            Equal(2, scrolledRows.Start);
            Equal(previousRows.End + 2, scrolledRows.End);
            Equal(scrolledRows.End - scrolledRows.Start, surface.RetainedRowDrawings.Count);
            for (var row = scrolledRows.Start; row < previousRows.End; row++)
                Equal(originalDrawings[row], surface.RetainedRowDrawings[row]);
            for (var row = previousRows.Start; row < scrolledRows.Start; row++)
                Equal(false, surface.RetainedRowDrawings.ContainsKey(row));
            for (var row = previousRows.End; row < scrolledRows.End; row++)
                Equal(true, surface.RetainedRowDrawings.ContainsKey(row));
            Equal(visualCount, Comparison.VisualCount(grid));
            var image = Capture(surface);
            await Paint(() => items[3].Name = "Updated visible row");
            Equal(false, image.SequenceEqual(Capture(surface)));

            await Paint(() =>
            {
                grid.ScrollToOffsets(290, 2 * grid.RowHeight + 5);
                grid.Columns[1].Width = 215;
                grid.SelectedIndex = 4;
            });
            var retained = Capture(surface);
            Equal(new FastDataGridHit(2, 1), grid.HitTestCell(new Point(30, GridSurface.HeaderHeight)));
            await Paint(() => surface.RetainScrollDrawing = false);
            Equal(true, retained.SequenceEqual(Capture(surface)));
            await Paint(() =>
            {
                surface.RetainScrollDrawing = true;
                grid.ScrollToOffsets(0, 0);
                grid.ScrollToOffsets(290, 4 * grid.RowHeight);
                grid.ScrollIntoView(items.Count - 1, 2);
                Equal(false, surface.IsScrollDrawingCurrent);
            });
            Equal(true, surface.IsScrollDrawingCurrent);
            Equal(items.Count, surface.VisibleRows.End);
            Equal(3, surface.VisibleColumns.End);
            Equal(4, grid.SelectedIndex);
        }
        finally { window.Close(); }
    }

    private static void CollationOrdering()
    {
        string?[] names = [null, "", "a", "A", "a-b", "ab", "a\0b", "café", "cafe\u0301", "é", "e\u0301",
            "か", "カ", "ｶ", "が", "ハ", "パ", "髙橋", "高橋", "山﨑", "𠮷野", "辻󠄀", "不︀",
            "العربية", "👩‍💻", "一", "アン", "ｆｉｌｅ２", "file10", "file2", "ä", "å", "Ö", "z"];
        var random = new Random(21);
        var keys = Enumerable.Range(0, 8192).Select(_ => (object?)names[random.Next(names.Length)]).ToArray();
        foreach (var language in new[] { "ja-JP", "en-US", "sv-SE", "" })
        {
            var comparison = System.Globalization.CultureInfo.GetCultureInfo(language).CompareInfo;
            foreach (var direction in new[] { ListSortDirection.Ascending, ListSortDirection.Descending })
            {
                var baseline = RowOrder.Build(keys, comparison, direction, default, useCollationKeys: false);
                var optimized = RowOrder.Build(keys, comparison, direction, default);
                Equal(true, optimized.CollationKeyBytes > 0);
                Equal(true, Enumerable.Range(0, keys.Length).All(i => baseline.SourceAt(i) == optimized.SourceAt(i)));
                Equal(true, Enumerable.Range(0, keys.Length).All(i => optimized.ViewOf(optimized.SourceAt(i)) == i));
            }
        }

        var japanese = System.Globalization.CultureInfo.GetCultureInfo("ja-JP").CompareInfo;
        keys[^1] = 10;
        keys[^2] = 2;
        var mixed = RowOrder.Build(keys, japanese, ListSortDirection.Ascending, default);
        Equal(0, mixed.CollationKeyBytes);
        Equal(true, mixed.ViewOf(keys.Length - 2) < mixed.ViewOf(keys.Length - 1));
        keys[^1] = new string('a', 65_537);
        keys[^2] = "a";
        var longString = RowOrder.Build(keys, japanese, ListSortDirection.Ascending, default);
        Equal(0, longString.CollationKeyBytes);
        Equal(true, longString.ViewOf(keys.Length - 2) < longString.ViewOf(keys.Length - 1));

        var multipleBlocks = Enumerable.Range(0, 65_537)
            .Select(i => (object?)names[(i * 11) % names.Length]).ToArray();
        var reference = RowOrder.Build(multipleBlocks, japanese, ListSortDirection.Descending, default,
            useCollationKeys: false, useParallel: false);
        var parallel = RowOrder.Build(multipleBlocks, japanese, ListSortDirection.Descending, default);
        Equal(true, parallel.CollationKeyBytes > 0);
        Equal(true, Enumerable.Range(0, multipleBlocks.Length).All(i => reference.SourceAt(i) == parallel.SourceAt(i)));
        var reversed = parallel.ReorderIfSorted(multipleBlocks, japanese, ListSortDirection.Descending,
            ListSortDirection.Ascending, default)!;
        var ascending = RowOrder.Build(multipleBlocks, japanese, ListSortDirection.Ascending, default,
            useCollationKeys: false, useParallel: false);
        Equal(0, reversed.CollationKeyBytes);
        Equal(true, Enumerable.Range(0, multipleBlocks.Length).All(i =>
            ascending.SourceAt(i) == reversed.SourceAt(i) && reversed.ViewOf(reversed.SourceAt(i)) == i));

        var changedKeys = Enumerable.Range(0, 8192).Select(i => (object?)i).ToArray();
        var numeric = RowOrder.Build(changedKeys, japanese, ListSortDirection.Ascending, default);
        changedKeys[0] = int.MaxValue;
        Equal(null, numeric.ReorderIfSorted(changedKeys, japanese, ListSortDirection.Ascending,
            ListSortDirection.Descending, default));
        var numericDescending = RowOrder.Build(changedKeys, japanese, ListSortDirection.Descending, default);
        Array.Fill(changedKeys, 0);
        Equal(null, numericDescending.ReorderIfSorted(changedKeys, japanese, ListSortDirection.Descending,
            ListSortDirection.Ascending, default)); // New ties must use source order.
    }

    private static async Task SortingTests()
    {
        var a = new SortableRow("a", 10);
        var b = new SortableRow("b", 2);
        var c = new SortableRow("c", 10);
        var d = new SortableRow("d", null);
        var items = new ObservableCollection<SortableRow> { a, b, c, d };
        var grid = new FastDataGrid { ItemsSource = items, RowAutomationIdSelector = item => ((SortableRow?)item)?.Id };
        AutomationProperties.SetAutomationId(grid, "ProbeGrid");
        var column = new FastDataGridTextColumn
        {
            Header = "Score", AutomationId = "score", Width = 150,
            Binding = new Binding(nameof(SortableRow.Score)) { StringFormat = "0" }
        };
        grid.Columns.Add(column);
        var image = new FastDataGridImageColumn { Header = "Icon", Width = 70 };
        grid.Columns.Add(image);
        var window = new Window { Width = 500, Height = 340, Content = grid };
        try
        {
            await Paint(window.Show);
            grid.SelectedItem = a;
            grid.SelectRowByInput(2, ModifierKeys.Control);
            var changes = 0;
            grid.SelectionChanged += (_, _) => changes++;
            Equal(new FastDataGridHit(-1, 0), grid.HitTestCell(new Point(20, 10)));
            var rootPeer = UIElementAutomationPeer.CreatePeerForElement(grid);
            var staleRow = rootPeer.GetChildren().Single(peer => peer.GetAutomationId() == "row-key/a");
            Equal(true, await grid.SortHeaderAsync(0));
            Equal(ListSortDirection.Ascending, grid.SortDirection);
            Equal(true, new[] { d, b, a, c }.SequenceEqual(Enumerable.Range(0, grid.RowCount).Select(i => (SortableRow)grid.Row(i)!)));
            Equal(true, items.SequenceEqual(new[] { a, b, c, d }));
            Equal(c, grid.SelectedItem);
            Equal(3, grid.SelectedIndex);
            Equal(true, grid.SelectedItems.SequenceEqual(new[] { a, c }));
            Equal(0, changes);
            Equal(true, grid.SelectedViewRanges(new(0, 4)).SequenceEqual(new[] { new IndexRange(2, 4) }));
            Equal(true, grid.HandleSelectionKey(Key.Up, ModifierKeys.Control));
            Equal(true, grid.HandleSelectionKey(Key.Space, ModifierKeys.None));
            Equal(a, grid.SelectedItem);
            Equal(2, grid.SelectedIndex);
            await External(window, "sorted");
            var staleRejected = false;
            try { ((ISelectionItemProvider)staleRow.GetPattern(PatternInterface.SelectionItem)).Select(); }
            catch (ElementNotAvailableException) { staleRejected = true; }
            Equal(true, staleRejected);

            Equal(true, await grid.SortHeaderAsync(0));
            Equal(ListSortDirection.Descending, grid.SortDirection);
            Equal(a, grid.Row(0));
            Equal(c, grid.Row(1));
            Equal(a, grid.SelectedItem);
            Equal(0, grid.SelectedIndex);
            grid.SelectRowByInput(2, ModifierKeys.Shift);
            Equal(true, grid.SelectedItems.SequenceEqual(new[] { a, c, b }));
            Equal(b, grid.SelectedItems[2]);
            grid.SelectRowByInput(3, ModifierKeys.Control | ModifierKeys.Shift);
            Equal(4, grid.SelectedItems.Count);
            grid.SelectedIndex = 1;
            Equal(c, grid.SelectedItem);
            grid.SelectAll();
            Equal(true, grid.SelectedItems.SequenceEqual(new[] { a, c, b, d }));
            grid.ClearSort();
            Equal(null, grid.SortColumn);
            Equal(true, grid.SelectedItems.SequenceEqual(items));

            var older = grid.SortAsync(column, ListSortDirection.Ascending);
            var newer = grid.SortAsync(column, ListSortDirection.Descending);
            Equal(false, await older);
            Equal(true, await newer);
            Equal(false, grid.IsSorting);
            grid.SelectedItem = b;
            items.Insert(0, new SortableRow("e", -1));
            Equal(null, grid.SortDirection);
            Equal(b, grid.SelectedItem);
            Equal(2, grid.SelectedIndex);
            var changingSource = grid.SortAsync(column, ListSortDirection.Ascending);
            grid.ItemsSource = new[] { c, a, b };
            Equal(false, await changingSource);
            Equal(null, grid.SortColumn);
            Equal(c, grid.Row(0));

            grid.CanUserSortColumns = false;
            Equal(false, await grid.SortHeaderAsync(0));
            grid.CanUserSortColumns = true;
            Equal(false, await grid.SortHeaderAsync(1));
            var selector = new FastDataGridTextColumn();
            grid.Columns.Add(selector);
            selector.SortKeySelector = _ => throw new InvalidOperationException("Test selector failed.");
            var failed = false;
            grid.SortFailed += (_, e) => failed = ReferenceEquals(selector, e.Column) && e.Error.Message == "Test selector failed.";
            Equal(false, await grid.SortHeaderAsync(2));
            Equal(true, failed);
            Equal(false, grid.IsSorting);

            using var cancel = new CancellationTokenSource();
            selector.SortKeySelector = item =>
            {
                grid.VerifyAccess();
                cancel.Cancel();
                return ((SortableRow)item!).Score;
            };
            Equal(false, await grid.SortAsync(selector, ListSortDirection.Ascending, cancel.Token));
            Equal(null, grid.SortColumn);
            selector.SortKeySelector = item => ((SortableRow)item!).Score;
            var pending = grid.SortAsync(selector, ListSortDirection.Ascending);
            grid.Columns.Remove(selector);
            Equal(false, await pending);
            Equal(null, grid.SortColumn);
        }
        finally { window.Close(); }
    }

    private static async Task SortingUpdatedKeys()
    {
        var rows = Enumerable.Range(0, 9_000).Select(i => new Row(i.ToString(), $"key-{i:D5}")).ToArray();
        var grid = new FastDataGrid { ItemsSource = rows };
        var column = new FastDataGridTextColumn { Binding = new Binding(nameof(Row.Name)) };
        grid.Columns.Add(column);
        grid.SelectedIndex = 100;
        var timing = default(SortTimings);
        Equal(true, await grid.SortCoreAsync(column, ListSortDirection.Ascending, default, reportTimings: t => timing = t));
        Equal(true, timing.CollationKeyBytes > 0);
        Equal(true, await grid.SortCoreAsync(column, ListSortDirection.Descending, default, reportTimings: t => timing = t));
        Equal(0, timing.CollationKeyBytes);
        Equal(rows[^1], grid.Row(0));
        Equal(rows[100], grid.SelectedItem);

        rows[^1].Name = "AA";
        Equal(true, await grid.SortCoreAsync(column, ListSortDirection.Ascending, default, reportTimings: t => timing = t));
        Equal(true, timing.CollationKeyBytes > 0);
        Equal(rows[^1], grid.Row(0));
        Equal(rows[0], grid.Row(1));
        Equal(rows[100], grid.SelectedItem);
    }

    private sealed record SortableRow(string Id, int? Score);

    private static async Task SortingBindingReaders()
    {
        var first = new SortableRow("first", 9);
        var second = new SortableRow("second", 10);
        var other = new OtherSortableRow(2);
        var grid = new FastDataGrid { ItemsSource = new object?[] { first, other, second, null } };
        var column = new FastDataGridTextColumn { Binding = new Binding(nameof(SortableRow.Score)) };
        grid.Columns.Add(column);
        Equal(true, await grid.SortAsync(column, ListSortDirection.Ascending));
        Equal<object?>(null, grid.Row(0));
        Equal<object?>(other, grid.Row(1));
        Equal<object?>(first, grid.Row(2));
        Equal<object?>(second, grid.Row(3));

        grid.ItemsSource = new[] { new NestedSortableRow(first), new NestedSortableRow(second) };
        column.Binding = new Binding("Child.Score");
        Equal(true, await grid.SortAsync(column, ListSortDirection.Descending));
        Equal(second, ((NestedSortableRow)grid.Row(0)!).Child);
        column.ValueSelector = row => ((NestedSortableRow)row!).Child.Id;
        Equal(true, await grid.SortAsync(column, ListSortDirection.Ascending));
        Equal(first, ((NestedSortableRow)grid.Row(0)!).Child);
        column.SortKeySelector = row => -((NestedSortableRow)row!).Child.Score;
        Equal(true, await grid.SortAsync(column, ListSortDirection.Ascending));
        Equal(second, ((NestedSortableRow)grid.Row(0)!).Child);
        column.SortKeySelector = null;
        column.ValueSelector = null;

        var low = new DescriptorSortableRow(1);
        var high = new DescriptorSortableRow(2);
        var provider = new SortDescriptionProvider();
        TypeDescriptor.AddProvider(provider, typeof(DescriptorSortableRow));
        try
        {
            grid.ItemsSource = new[] { low, high };
            column.Binding = new Binding(nameof(DescriptorSortableRow.Score));
            Equal(true, await grid.SortAsync(column, ListSortDirection.Ascending));
            Equal(high, grid.Row(0));
        }
        finally { TypeDescriptor.RemoveProvider(provider, typeof(DescriptorSortableRow)); }

        var throwing = new ThrowingSortableRow();
        grid.ItemsSource = new[] { throwing };
        column.Binding = new Binding(nameof(ThrowingSortableRow.Score));
        Exception? error = null;
        grid.SortFailed += (_, e) => error = e.Error;
        Equal(false, await grid.SortHeaderAsync(0));
        Equal(1, throwing.GetCount);
        Equal(true, error is System.Reflection.TargetInvocationException { InnerException: InvalidOperationException });
        Equal(false, grid.IsSorting);
    }

    private sealed record OtherSortableRow(int? Score);
    private sealed record NestedSortableRow(SortableRow Child);
    private sealed record DescriptorSortableRow(int Score);

    private sealed class ThrowingSortableRow
    {
        public int GetCount { get; private set; }
        public int Score
        {
            get
            {
                GetCount++;
                throw new InvalidOperationException("Getter failed.");
            }
        }
    }

    private sealed class SortDescriptionProvider() : TypeDescriptionProvider(TypeDescriptor.GetProvider(typeof(DescriptorSortableRow)))
    {
        public override ICustomTypeDescriptor GetTypeDescriptor(Type objectType, object? instance) =>
            new SortTypeDescriptor(base.GetTypeDescriptor(objectType, instance));
    }

    private sealed class SortTypeDescriptor(ICustomTypeDescriptor? parent) : CustomTypeDescriptor(parent)
    {
        public override PropertyDescriptorCollection GetProperties() => new([new SortScoreDescriptor()]);
    }

    private sealed class SortScoreDescriptor() : PropertyDescriptor(nameof(DescriptorSortableRow.Score), [])
    {
        public override Type ComponentType => typeof(DescriptorSortableRow);
        public override Type PropertyType => typeof(int);
        public override bool IsReadOnly => true;
        public override object GetValue(object? component) => -((DescriptorSortableRow)component!).Score;
        public override bool CanResetValue(object component) => false;
        public override bool ShouldSerializeValue(object component) => false;
        public override void ResetValue(object component) => throw new NotSupportedException();
        public override void SetValue(object? component, object? value) => throw new NotSupportedException();
    }

    private static async Task Lifecycle()
    {
        var retainedSource = new ObservableCollection<Row> { new("live", "live") };
        var column = new FastDataGridTextColumn { Width = 120 };
        var references = new List<WeakReference>();
        for (var i = 0; i < 3; i++) references.Add(await OpenAndClose(retainedSource, column));
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.SystemIdle);
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        // WPF can temporarily keep the most recently activated window through its input/COM state.
        Equal(true, references.Take(2).All(reference => !reference.IsAlive));
        GC.KeepAlive(retainedSource);
        GC.KeepAlive(column);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> OpenAndClose(ObservableCollection<Row> source, FastDataGridColumn column)
    {
        var grid = new FastDataGrid { ItemsSource = source };
        grid.Columns.Add(column);
        var window = new Window { Width = 350, Height = 220, Content = grid, ShowInTaskbar = false };
        await Paint(window.Show);
        _ = UIElementAutomationPeer.CreatePeerForElement(grid).GetChildren();
        window.Close();
        return new WeakReference(grid);
    }

    private static async Task External(Window window, string stage)
    {
        var scale = VisualTreeHelper.GetDpi(window).DpiScaleX.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var process = StartTestClient("--client", new WindowInteropHelper(window).Handle.ToInt64().ToString(), stage, scale);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(); throw; }
        Equal(0, process.ExitCode);
    }

    private static void RunClient(long handle, string stage, double scale)
    {
        var w = AutomationElement.FromHandle(new nint(handle));
        var grid = Find(w, "ProbeGrid") ?? throw new Exception("AutomationId ProbeGrid was not found.");
        if (stage == "table")
        {
            RunTableClient(grid);
            Console.WriteLine($"PASS: {stage}, {checks} external UIA assertions");
            return;
        }
        if (stage == "scroll-pattern")
        {
            RunScrollClient(grid);
            Console.WriteLine($"PASS: {stage}, {checks} external UIA assertions");
            return;
        }
        if (stage == "unindexed-keys")
        {
            RunUnindexedKeysClient(grid);
            Console.WriteLine($"PASS: {stage}, {checks} external UIA assertions");
            return;
        }
        if (stage.StartsWith("virtualized", StringComparison.Ordinal))
        {
            RunVirtualizationClient(grid, stage);
            Console.WriteLine($"PASS: {stage}, {checks} external UIA assertions");
            return;
        }
        if (stage.StartsWith("selection", StringComparison.Ordinal))
        {
            RunSelectionClient(grid, stage);
            Console.WriteLine($"PASS: {stage}, {checks} external UIA assertions");
            return;
        }
        if (stage == "column-reordered")
        {
            var gridPattern = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
            var movedCell = gridPattern.GetItem(0, 2);
            Equal("row-key/999999/column-key/c0", movedCell.Current.AutomationId);
            Equal("row-999999", movedCell.Current.Name);
            Equal(2, ((GridItemPattern)movedCell.GetCurrentPattern(GridItemPattern.Pattern)).Current.Column);
            var header = Find(grid, "column-key/c0")!;
            Equal("Header 0", header.Current.Name);
            Equal(header.Current.BoundingRectangle.Left, movedCell.Current.BoundingRectangle.Left);
            var table = (TablePattern)grid.GetCurrentPattern(TablePattern.Pattern);
            var movedItem = (TableItemPattern)movedCell.GetCurrentPattern(TableItemPattern.Pattern);
            Equal(header, movedItem.Current.GetColumnHeaderItems().Single());
            Equal(header, table.Current.GetColumnHeaders()[2]);
            var selection = (SelectionPattern)grid.GetCurrentPattern(SelectionPattern.Pattern);
            Equal("row-key/999999", selection.Current.GetSelection().Single().Current.AutomationId);
            Console.WriteLine($"PASS: {stage}, {checks} external UIA assertions");
            return;
        }
        if (stage == "sorted")
        {
            var sorted = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
            var first = sorted.GetItem(1, 0);
            var second = sorted.GetItem(2, 0);
            Equal("row-key/b/column-key/score", first.Current.AutomationId);
            Equal("2", first.Current.Name);
            Equal("row-key/a/column-key/score", second.Current.AutomationId);
            Equal(2, ((GridItemPattern)second.GetCurrentPattern(GridItemPattern.Pattern)).Current.Row);
            var rowA = Find(grid, "row-key/a")!;
            var rowB = Find(grid, "row-key/b")!;
            var selection = (SelectionPattern)grid.GetCurrentPattern(SelectionPattern.Pattern);
            Equal("row-key/a", selection.Current.GetSelection().Single().Current.AutomationId);
            SelectionItem(rowB).Select();
            Equal("row-key/b", selection.Current.GetSelection().Single().Current.AutomationId);
            SelectionItem(rowA).Select();
            var container = (ItemContainerPattern)grid.GetCurrentPattern(ItemContainerPattern.Pattern);
            Equal(rowA, container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row-key/a"));
            Equal(rowB, container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row-key/b"));
            Console.WriteLine($"PASS: {stage}, {checks} external UIA assertions");
            return;
        }
        Equal(ControlType.DataGrid, grid.Current.ControlType);
        Equal("FastDataGrid external probe", grid.Current.Name);
        Equal(true, grid.TryGetCurrentPattern(SelectionPattern.Pattern, out _));
        Equal(true, grid.Current.IsKeyboardFocusable);
        var pattern = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
        Equal(400, pattern.Current.ColumnCount);
        Equal(stage == "replaced" ? 2 : 1_000_000, pattern.Current.RowCount);

        var row = stage == "scrolled" ? 999_999 : stage == "replaced" ? 1 : 0;
        var col = stage == "scrolled" ? 399 : 0;
        var id = stage == "replaced" ? "stable" : row.ToString();
        var cellId = $"row-key/{id}/column-key/c{col}";
        var treeCell = Find(grid, cellId) ?? throw new Exception($"Tree cell {cellId} was not found.");
        Equal(false, treeCell.Current.IsOffscreen);
        Equal(true, Math.Abs(treeCell.Current.BoundingRectangle.Width - (stage == "replaced" ? 140 : 125) * scale) <= 2);
        Equal(stage == "replaced" ? "髙橋 𠮷野 辻󠄀 不︀ 👩‍💻 العربية 結合文字" : $"row-{row}", treeCell.Current.Name);
        Equal(stage == "scrolled" ? "Header 399" : "Header 0",
            Find(grid, $"column-key/c{col}")?.Current.Name);
        var cell = pattern.GetItem(row, col);
        Equal(cellId, cell.Current.AutomationId);
        Equal(false, cell.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _));
        var gridItem = (GridItemPattern)cell.GetCurrentPattern(GridItemPattern.Pattern);
        Equal(row, gridItem.Current.Row);
        Equal(col, gridItem.Current.Column);
        Equal(grid, gridItem.Current.ContainingGrid);
        if (stage == "initial")
        {
            var realized = grid.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition).Count;
            Equal(true, realized is > 0 and < 120);
            var remote = pattern.GetItem(999_999, 399);
            Equal("row-999999", remote.Current.Name);
            Equal(false, remote.Current.IsOffscreen);
            Equal(false, remote.TryGetCurrentPattern(VirtualizedItemPattern.Pattern, out _));
        }
        Console.WriteLine($"PASS: {stage}, {checks} external UIA assertions");
    }

    private static void RunVirtualizationClient(AutomationElement grid, string stage)
    {
        var container = (ItemContainerPattern)grid.GetCurrentPattern(ItemContainerPattern.Pattern);
        var provider = (SelectionPattern)grid.GetCurrentPattern(SelectionPattern.Pattern);
        var first = container.FindItemByProperty(null, null, null);
        Equal(false, first.Current.IsOffscreen);
        var baseline = grid.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition).Count;

        if (stage == "virtualized-realize")
        {
            var far = container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row/999998");
            Equal("row/999998", far.Current.AutomationId);
            Equal(true, far.Current.IsOffscreen);
            Equal(false, first.Current.IsOffscreen);
            var item = (VirtualizedItemPattern)far.GetCurrentPattern(VirtualizedItemPattern.Pattern);
            item.Realize();
            Equal(false, far.Current.IsOffscreen);
            Equal(false, far.TryGetCurrentPattern(VirtualizedItemPattern.Pattern, out _));
            var selected = SelectionItem(far);
            selected.Select();
            Equal(true, selected.Current.IsSelected);
            Equal("row/999998", provider.Current.GetSelection().Single().Current.AutomationId);
            Equal(far, container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row/999998"));
            return;
        }

        Equal("row-key/0", first.Current.AutomationId);
        Equal("row-key/1", container.FindItemByProperty(first, null, null).Current.AutomationId);
        Equal(null, container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row-key/absent"));
        Equal(0, provider.Current.GetSelection().Length);
        var penultimate = container.FindItemByProperty(null, AutomationElement.NameProperty, "行 999999");
        Equal("row-key/999998", penultimate.Current.AutomationId);
        Equal(true, penultimate.Current.IsOffscreen);
        Equal(false, penultimate.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _));
        var obsolete = (VirtualizedItemPattern)penultimate.GetCurrentPattern(VirtualizedItemPattern.Pattern);
        var last = container.FindItemByProperty(penultimate, null, null);
        Equal("row-key/999999", last.Current.AutomationId);
        var expired = false;
        try { obsolete.Realize(); }
        catch (ElementNotAvailableException) { expired = true; }
        Equal(true, expired);
        Equal(last, container.FindItemByProperty(null, SelectionItemPattern.IsSelectedProperty, true));
        Equal(last, container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row-key/999999"));
        Equal(null, container.FindItemByProperty(last, null, null));
        Equal(false, first.Current.IsOffscreen);
        Equal(true, last.Current.IsOffscreen);
        Equal(true, grid.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition).Count <= baseline + 1);
    }

    private static void RunSelectionClient(AutomationElement grid, string stage)
    {
        var selection = (SelectionPattern)grid.GetCurrentPattern(SelectionPattern.Pattern);
        var rows = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem);
        var row0 = Find(grid, "row-key/0")!;
        var row1 = Find(grid, "row-key/1")!;
        var first = SelectionItem(row0);
        var second = SelectionItem(row1);
        Equal(false, selection.Current.IsSelectionRequired);
        Equal(grid, first.Current.SelectionContainer);
        if (stage == "selection-disabled")
        {
            Equal(false, row0.Current.IsEnabled);
            var disabled = false;
            try { first.Select(); }
            catch (ElementNotEnabledException) { disabled = true; }
            Equal(true, disabled);
            return;
        }
        if (stage == "selection-single")
        {
            Equal(false, selection.Current.CanSelectMultiple);
            first.Select();
            first.AddToSelection();
            var rejected = false;
            try { second.AddToSelection(); }
            catch (InvalidOperationException) { rejected = true; }
            Equal(true, rejected);
            Equal(true, first.Current.IsSelected);
            Equal(false, second.Current.IsSelected);
            first.RemoveFromSelection();
            Equal(0, selection.Current.GetSelection().Length);
            second.AddToSelection();
            Equal(true, second.Current.IsSelected);
            return;
        }

        Equal(true, selection.Current.CanSelectMultiple);
        var viewportRows = grid.FindAll(TreeScope.Children, rows).Count;
        Equal(true, viewportRows is > 2 and < 30);
        var reportedRows = selection.Current.GetSelection().Length;
        Equal(viewportRows, reportedRows);
        Console.WriteLine($"GetSelection returned {reportedRows} visible rows of 1,000,000 selected rows.");
        Equal(true, first.Current.IsSelected);

        using var selected = new ManualResetEventSlim();
        using var invalidated = new ManualResetEventSlim();
        AutomationEventHandler onSelected = (_, _) => selected.Set();
        AutomationEventHandler onInvalidated = (_, _) => invalidated.Set();
        Automation.AddAutomationEventHandler(SelectionItemPattern.ElementSelectedEvent, row0, TreeScope.Element, onSelected);
        Automation.AddAutomationEventHandler(SelectionPattern.InvalidatedEvent, grid, TreeScope.Element, onInvalidated);
        try
        {
            first.Select();
            Equal(true, selected.Wait(TimeSpan.FromSeconds(3)));
            Equal(true, invalidated.Wait(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            Automation.RemoveAutomationEventHandler(SelectionItemPattern.ElementSelectedEvent, row0, onSelected);
            Automation.RemoveAutomationEventHandler(SelectionPattern.InvalidatedEvent, grid, onInvalidated);
        }
        Equal("row-key/0", selection.Current.GetSelection().Single().Current.AutomationId);

        var third = SelectionItem(Find(grid, "row-key/2")!);
        using var added = new ManualResetEventSlim();
        using var removed = new ManualResetEventSlim();
        AutomationEventHandler onAdded = (_, _) => added.Set();
        AutomationEventHandler onRemoved = (_, _) => removed.Set();
        Automation.AddAutomationEventHandler(SelectionItemPattern.ElementAddedToSelectionEvent, row1, TreeScope.Element, onAdded);
        Automation.AddAutomationEventHandler(SelectionItemPattern.ElementRemovedFromSelectionEvent, row1, TreeScope.Element, onRemoved);
        try
        {
            second.AddToSelection();
            Equal(true, added.Wait(TimeSpan.FromSeconds(3)));
            second.AddToSelection();
            Equal(2, selection.Current.GetSelection().Length);
            third.AddToSelection();
            second.RemoveFromSelection();
            Equal(true, removed.Wait(TimeSpan.FromSeconds(3)));
            second.RemoveFromSelection();
            Equal(2, selection.Current.GetSelection().Length);
            third.RemoveFromSelection();
        }
        finally
        {
            Automation.RemoveAutomationEventHandler(SelectionItemPattern.ElementAddedToSelectionEvent, row1, onAdded);
            Automation.RemoveAutomationEventHandler(SelectionItemPattern.ElementRemovedFromSelectionEvent, row1, onRemoved);
        }
        Equal(false, second.Current.IsSelected);
        Equal(1, selection.Current.GetSelection().Length);

        var cells = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
        var farCell = cells.GetItem(999_999, 0);
        var farRow = TreeWalker.RawViewWalker.GetParent(farCell);
        Equal("row-key/999999", farRow.Current.AutomationId);
        Equal(true, row0.Current.IsOffscreen);
        Equal(true, first.Current.IsSelected);
        Equal(0, selection.Current.GetSelection().Length);
        SelectionItem(farRow).AddToSelection();
        Equal("row-key/999999", selection.Current.GetSelection().Single().Current.AutomationId);
        Equal(true, first.Current.IsSelected);
    }

    private static SelectionItemPattern SelectionItem(AutomationElement row) =>
        (SelectionItemPattern)row.GetCurrentPattern(SelectionItemPattern.Pattern);

    private static async Task ComparisonGridHorizontalScroll()
    {
        foreach (var kind in new[] { GridKind.Standard, GridKind.Optimized })
        {
            var adapter = Comparison.Create(kind, rowHeight: 28, columnCount: 30);
            var grid = (DataGrid)adapter.Element;
            adapter.SetItems(Comparison.Data(100));
            using var host = new HwndSource(new HwndSourceParameters("Comparison grid horizontal scroll")
            {
                Width = 803,
                Height = 439
            });
            host.RootVisual = grid;
            VisualTreeHelper.SetRootDpi(grid, new DpiScale(1.25, 1.25));
            await grid.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var viewer = Comparison.FindViewer(grid) ?? throw new Exception("Comparison grid ScrollViewer was not created.");
            foreach (var offset in new[] { 14.217, 28.434, 56.868, 497.595, 14.217, 0 })
            {
                viewer.ScrollToHorizontalOffset(offset);
                await grid.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Equal(offset, viewer.HorizontalOffset);
                // WPF binds this value directly to the template's Select All button width.
                Equal(true, grid.CellsPanelHorizontalOffset >= 0);
            }
        }
    }

    private static int TestGallery(string executable)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{ broken json");
            RunGallery(executable, path, window =>
            {
                var grid = WaitFor(() => Find(window, "GalleryGrid"));
                var pattern = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
                Equal(1000, pattern.Current.RowCount);
                Equal(7, pattern.Current.ColumnCount);
                foreach (var id in new[] { "ComparisonControl", "RowCount", "Dataset", "Theme", "ColumnCount", "RowHeight" })
                {
                    var choice = WaitFor(() => Find(window, id));
                    Equal(ControlType.ComboBox, choice.Current.ControlType);
                    Equal(false, choice.GetCurrentPropertyValue(AutomationElement.IsScrollPatternAvailableProperty));
                    Equal(true, choice.TryGetCurrentPattern(SelectionPattern.Pattern, out _));
                    var dropdown = (ExpandCollapsePattern)choice.GetCurrentPattern(ExpandCollapsePattern.Pattern);
                    Equal(ExpandCollapseState.Collapsed, dropdown.Current.ExpandCollapseState);
                }
                var dataset = WaitFor(() => Find(window, "Dataset"));
                var datasetDropdown = (ExpandCollapsePattern)dataset.GetCurrentPattern(ExpandCollapsePattern.Pattern);
                datasetDropdown.Expand();
                WaitFor(() => datasetDropdown.Current.ExpandCollapseState == ExpandCollapseState.Expanded ? dataset : null);
                datasetDropdown.Collapse();
                WaitFor(() => datasetDropdown.Current.ExpandCollapseState == ExpandCollapseState.Collapsed ? dataset : null);
                Invoke(window, "AddRow");
                WaitFor(() => pattern.Current.RowCount == 1001 ? grid : null);
                Invoke(window, "RemoveRow");
                WaitFor(() => pattern.Current.RowCount == 1000 ? grid : null);
                Invoke(window, "BulkUpdate");
                WaitFor(() => Status(window).Contains("一括更新しました") ? grid : null);
                Invoke(window, "Measure");
                WaitFor(() => Status(window).Contains("Visual") ? grid : null);
            });
            var saved = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            var profiles = saved["Profiles"]!.AsObject();
            Equal(new FastDataGridColumnState("Name-1", 270),
                profiles["0:7"]!.Deserialize<FastDataGridColumnState[]>()![1]);
            saved["DatasetIndex"] = 1;
            saved["ColumnCount"] = 3;
            profiles["1:3"] = JsonSerializer.SerializeToNode(new FastDataGridColumnState[]
            {
                new("Name-1", 415), new("retired", 40), new("Modified-2", -1), new("Icon-0", 48)
            });
            File.WriteAllText(path, saved.ToJsonString());

            RunGallery(executable, path, window =>
            {
                var grid = WaitFor(() => Find(window, "GalleryGrid"));
                var pattern = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
                Equal(3, pattern.Current.ColumnCount);
                Equal("row-key/0/column-key/Name-1", pattern.GetItem(0, 0).Current.AutomationId);
                Equal("row-key/0/column-key/Icon-0", pattern.GetItem(0, 2).Current.AutomationId);
                var name = Find(grid, "column-key/Name-1")!.Current;
                var icon = Find(grid, "column-key/Icon-0")!.Current;
                Equal("伝票", name.Name);
                Equal(true, Math.Abs(name.BoundingRectangle.Width / icon.BoundingRectangle.Width - 415d / 48) < 0.15);
            });
            var savedProfiles = JsonNode.Parse(File.ReadAllText(path))!["Profiles"]!;
            Equal(true, savedProfiles["0:7"] is not null);
            Equal(true, savedProfiles["1:3"]!.Deserialize<FastDataGridColumnState[]>()!.SequenceEqual(
                new FastDataGridColumnState[] { new("Name-1", 415), new("Modified-2", 155), new("Icon-0", 48) }));
            Console.WriteLine($"PASS: Gallery controls, measurement and column layout across restarts ({checks} assertions).");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { File.Delete(path); }
    }

    private static void RunGallery(string executable, string layoutPath, Action<AutomationElement> verify)
    {
        var start = new ProcessStartInfo(Path.GetFullPath(executable)) { UseShellExecute = false };
        start.ArgumentList.Add("--layout-file");
        start.ArgumentList.Add(layoutPath);
        using var process = Process.Start(start)!;
        try
        {
            AutomationElement? window = null;
            var started = Stopwatch.GetTimestamp();
            while (window is null)
            {
                process.Refresh();
                if (process.HasExited || Stopwatch.GetElapsedTime(started).TotalSeconds > 10)
                    throw new TimeoutException("Gallery window did not open.");
                if (process.MainWindowHandle != IntPtr.Zero)
                    window = AutomationElement.FromHandle(process.MainWindowHandle);
                else
                    Thread.Sleep(40);
            }
            verify(window);
            if (!process.CloseMainWindow() || !process.WaitForExit(5000))
                throw new TimeoutException("Gallery did not close normally.");
            Equal(0, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit(5000);
            }
        }
    }

    private static string Status(AutomationElement window) => Find(window, "MeasurementResult")?.Current.Name ?? "";

    private static void Invoke(AutomationElement window, string id)
    {
        var button = Find(window, id) ?? throw new Exception($"Gallery element {id} was not found.");
        ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        checks++;
    }

    private static AutomationElement WaitFor(Func<AutomationElement?> find)
    {
        var started = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(started).TotalSeconds < 8)
        {
            if (find() is { } element) { checks++; return element; }
            Thread.Sleep(40);
        }
        throw new TimeoutException("Gallery element or expected state did not appear.");
    }

    private static AutomationElement? Find(AutomationElement root, string id) =>
        root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));

    private static async Task Paint(Action action)
    {
        var frame = Comparison.NextFrame();
        action();
        await frame;
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static byte[] Capture(FrameworkElement element)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static void Equal<T>(T expected, T actual, [CallerArgumentExpression(nameof(actual))] string? expression = null)
    {
        checks++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{expression}: expected {expected}, got {actual}");
    }

    private sealed class VirtualRows : IReadOnlyList<Row>
    {
        public int Count => 1_000_000;
        internal int Reads { get; private set; }
        public Row this[int index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfNegative(index);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
                Reads++;
                return new(index.ToString(), $"row-{index}");
            }
        }
        public IEnumerator<Row> GetEnumerator() => throw new Exception("The indexed source was enumerated.");
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class SelectionViewModel : INotifyPropertyChanged
    {
        private int index = -1;
        public int Index
        {
            get => index;
            set
            {
                if (index == value) return;
                index = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Index)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class Row(string id, string name) : INotifyPropertyChanged
    {
        private string value = name;
        public string Id { get; } = id;
        public string Name
        {
            get => value;
            set { this.value = value; PropertyChanged?.Invoke(this, new(nameof(Name))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
