using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using FastDataGrid;
using FastDataGrid.Demo;
using Grid = FastDataGrid.FastDataGrid;

internal static class Program
{
    private const int Warmups = 3;
    private const int Repeats = 8;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is not [var batch, var output, var first] || batch is not ("small" or "large") ||
            first is not ("current" or "candidate"))
            return 2;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                await VerifyLive();
                using var file = new StreamWriter(output);
                var counts = batch == "small" ? StudyData.Counts.Take(2) : StudyData.Counts.Skip(2);
                foreach (int count in counts)
                    foreach (var kind in Enum.GetValues<KeyKind>())
                    {
                        var trials = await StudyData.Dispatch(kind, new Scenario(count, first == "candidate"));
                        await file.WriteLineAsync(JsonSerializer.Serialize(new
                        {
                            Runtime = RuntimeInformation.FrameworkDescription, Count = count, Kind = kind.ToString(),
                            Warmups, Repeats, Trials = trials
                        }));
                        await file.FlushAsync();
                        Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {count} {kind}: {trials.Count} sorts");
                    }
                app.Shutdown(0);
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        };
        return app.Run();
    }

    private sealed class Scenario(int count, bool candidateFirst) : IKeyWork<Task<List<Trial>>>
    {
        public async Task<List<Trial>> Run<T>(Func<int, int, T> make)
        {
            var rows = StudyData.Create(count, make);
            var (grid, column) = CreateGrid(rows);
            var plan = typeof(T).IsValueType ? new StudySortPlan<T>(rows, column) : null;
            var window = Show(grid);
            try
            {
                await Frame(grid);
                grid.SelectedIndex = 3;
                await Frame(grid);
                var trials = new List<Trial>();
                for (int iteration = 0; iteration < Warmups + Repeats; iteration++)
                {
                    for (int mode = 0; mode < 2; mode++)
                    {
                        bool candidate = (mode == 0) == (candidateFirst ^ (iteration % 2 == 1));
                        grid.StudyPlan = candidate ? plan : null;
                        grid.ClearSort();
                        await Frame(grid);
                        trials.Add(await Measure(grid, column, candidate, false, iteration));
                        trials.Add(await Measure(grid, column, candidate, true, iteration));
                    }
                }
                return trials;
            }
            finally { window.Close(); }
        }
    }

    private static (Grid Grid, FastDataGridTextColumn Column) CreateGrid<T>(StudyRow<T>[] rows)
    {
        var grid = new Grid
        {
            ItemsSource = rows, RowHeight = 28,
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("ja-JP")
        };
        var key = new FastDataGridTextColumn { Header = "Key", Binding = new Binding("Key"), Width = 210 };
        grid.Columns.Add(key);
        grid.Columns.Add(new FastDataGridTextColumn { Header = "Id", Binding = new Binding("Id"), Width = 100 });
        return (grid, key);
    }

    private static Window Show(Grid grid)
    {
        var window = new Window
        {
            Width = 1080, Height = 680, Content = grid, Title = "FastDataGrid typed-sort study",
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None
        };
        window.Show();
        return window;
    }

    private static Task Frame(Grid grid) =>
        Comparison.NextFrame(() => grid.Surface.IsScrollDrawingCurrent).WaitAsync(TimeSpan.FromSeconds(8));

    private static async Task<Trial> Measure(Grid grid, FastDataGridColumn column, bool candidate, bool reverse,
        int iteration)
    {
        var direction = reverse ? ListSortDirection.Descending : ListSortDirection.Ascending;
        object? selected = grid.SelectedItem;
        var gaps = new List<double>(128);
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(8) };
        long start = Stopwatch.GetTimestamp();
        long previous = start;
        timer.Tick += (_, _) =>
        {
            long now = Stopwatch.GetTimestamp();
            gaps.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            previous = now;
        };
        var timings = default(SortTimings);
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        long ui = GC.GetAllocatedBytesForCurrentThread(), bytes = GC.GetTotalAllocatedBytes(true);
        timer.Start();
        try
        {
            if (!await grid.SortCoreAsync(column, direction, default, reportTimings: value => timings = value))
                throw new InvalidOperationException("Sort request was not published.");
            double published = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            ui = GC.GetAllocatedBytesForCurrentThread() - ui;
            bytes = GC.GetTotalAllocatedBytes(true) - bytes;
            gen0 = GC.CollectionCount(0) - gen0;
            gen1 = GC.CollectionCount(1) - gen1;
            gen2 = GC.CollectionCount(2) - gen2;
            await Frame(grid);
            double rendered = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            timer.Stop();
            if (!ReferenceEquals(selected, grid.SelectedItem) || !ReferenceEquals(selected, grid.Row(grid.SelectedIndex)))
                throw new InvalidOperationException("Selected identity changed.");
            return new(iteration, candidate, reverse, timings.SnapshotMilliseconds, timings.OrderMilliseconds,
                published, rendered, bytes, ui, gen0, gen1, gen2, gaps.ToArray(),
                Stopwatch.GetElapsedTime(previous).TotalMilliseconds,
                VisualTreeHelper.GetDpi(grid).PixelsPerInchX, RenderCapability.Tier >> 16);
        }
        finally { timer.Stop(); }
    }

    private static async Task VerifyLive()
    {
        var rows = StudyData.Create(100_000, static (i, value) => value);
        var (grid, key) = CreateGrid(rows);
        var plan = new StudySortPlan<int>(rows, key);
        grid.StudyPlan = plan;
        var window = Show(grid);
        try
        {
            await Frame(grid);
            var asc = ListSortDirection.Ascending;
            var desc = ListSortDirection.Descending;
            if (!plan.CanUse(grid.ItemsSource, key) || !await grid.SortAsync(key, asc))
                throw new InvalidOperationException("Typed capability failed.");
            VerifyAgainstProduct(asc);
            if (!await grid.SortAsync(key, desc)) throw new InvalidOperationException("Reverse request failed.");
            VerifyAgainstProduct(desc);

            using var canceled = new CancellationTokenSource();
            var cancelledSort = grid.SortAsync(key, asc, canceled.Token);
            await grid.Dispatcher.InvokeAsync(canceled.Cancel, DispatcherPriority.Background);
            if (await cancelledSort || grid.SortDirection != desc || grid.IsSorting)
                throw new InvalidOperationException("Cancelled sort published or left busy state.");

            var stale = grid.SortAsync(key, asc);
            var newer = grid.SortAsync(key, desc);
            if (await stale || !await newer || grid.SortDirection != desc || grid.IsSorting)
                throw new InvalidOperationException("Superseded sort published.");

            key.SortKeySelector = item => -(long)((StudyRow<int>)item!).Key;
            if (plan.CanUse(grid.ItemsSource, key) || !await grid.SortAsync(key, asc))
                throw new InvalidOperationException("Custom selector did not fall back.");
            if (((StudyRow<int>)grid.Row(0)!).Key != rows.Max(row => row.Key))
                throw new InvalidOperationException("Selector precedence changed.");
            key.SortKeySelector = null;

            var replaced = grid.SortAsync(key, asc);
            grid.ItemsSource = rows.AsSpan(0, 10).ToArray();
            if (await replaced || grid.IsSorting || grid.SortDirection is not null || plan.CanUse(grid.ItemsSource, key))
                throw new InvalidOperationException("Source replacement did not invalidate typed sort.");
        }
        finally { window.Close(); }

        void VerifyAgainstProduct(ListSortDirection direction)
        {
            var baseline = RowOrder.Build(rows.Select(row => (object?)row.Key).ToArray(),
                StudyData.Culture.CompareInfo, direction, default);
            for (int view = 0; view < rows.Length; view++)
                if (grid.SourceIndex(view) != baseline.SourceAt(view) ||
                    grid.ViewIndex(baseline.SourceAt(view)) != view)
                    throw new InvalidOperationException($"Unexpected WPF order at {view}.");
        }
    }

    private sealed record Trial(int Iteration, bool Candidate, bool Reverse, double KeyMs, double OrderMs,
        double PublishMs, double RenderMs, long Bytes, long UiBytes, int Gen0, int Gen1, int Gen2,
        double[] TimerGaps, double UnobservedTailMs, double Dpi, int RenderTier);
}
