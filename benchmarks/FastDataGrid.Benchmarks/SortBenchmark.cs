using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using FastDataGrid.Demo;

namespace FastDataGrid.Benchmarks;

internal static class SortBenchmark
{
    private const int Rows = 1_000_000;
    private const int WarmTrials = 3;
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromMilliseconds(8);

    internal static int RunBindingComparison(string output, bool typed = false)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var data = Comparison.Data(Rows);
                // 同じキーを持つ行を作り、両方向で元の並び順が保たれることを確認する。
                for (var i = 1; i < data.Length; i += 11)
                    data[i] = data[i] with { Name = data[i - 1].Name };
                new Random(42).Shuffle(data.AsSpan());
                var original = (SampleRow[])data.Clone();

                var adapter = Comparison.Create(GridKind.Fast, 28, 7);
                var grid = (FastDataGrid)adapter.Element;
                var nameColumn = grid.Columns[1];
                var idColumn = new FastDataGridTextColumn
                {
                    Header = "ID", Binding = new Binding(nameof(SampleRow.Id)), Width = 90
                };
                grid.Columns.Add(idColumn);
                adapter.SetItems(data);
                var window = new Window { Width = 1080, Height = 680, WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false, ShowActivated = false, Content = grid, Title = "FastDataGrid binding sort benchmark" };
                const int warmTrials = 6;
                var results = new List<BindingSortResult>();
                try
                {
                    var firstFrame = Comparison.NextFrame();
                    window.Show();
                    await firstFrame;
                    grid.SelectedIndex = 4;
                    await grid.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var culture = grid.Culture;

                    if (!typed)
                        results.Add(await Compare(nameof(SampleRow.Name), nameColumn,
                            (left, right) => culture.CompareInfo.Compare(left.Name, right.Name)));
                    results.Add(await Compare(nameof(SampleRow.Id), idColumn,
                        static (left, right) => left.Id.CompareTo(right.Id)));
                    if (!data.AsSpan().SequenceEqual(original))
                        throw new InvalidOperationException("Source order changed.");
                }
                finally { window.Close(); }

                output = Path.GetFullPath(output);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllText(output, JsonSerializer.Serialize(new
                {
                    Rows, WarmTrials = warmTrials, Runtime = RuntimeInformation.FrameworkDescription,
                    Comparison = typed ? "Boxed versus typed" : "Descriptor versus cached getter",
                    OS = RuntimeInformation.OSDescription, CPU = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
                    Culture = grid.Culture.Name, ProbeIntervalMs = ProbeInterval.TotalMilliseconds, Results = results
                }, new JsonSerializerOptions { WriteIndented = true }));
                app.Shutdown(0);

                async Task<BindingSortResult> Compare(string name, FastDataGridColumn column, Comparison<SampleRow> compare)
                {
                    var current = new List<Trial>();
                    var candidate = new List<Trial>();
                    var currentReverse = new List<Trial>();
                    var candidateReverse = new List<Trial>();
                    for (var i = 0; i <= warmTrials; i++)
                    {
                        // ソートの方向とは独立して先行する方式を入れ替え、JIT や GC の偏りを抑える。
                        bool candidateFirst = i > 0 && i % 4 is 0 or 1;
                        if (candidateFirst) await RunPair(i, true, candidate, candidateReverse);
                        await RunPair(i, false, current, currentReverse);
                        if (!candidateFirst) await RunPair(i, true, candidate, candidateReverse);
                    }
                    Console.WriteLine($"Completed {name}: {warmTrials} warm trials per accessor and sort scenario.");
                    return new(name, Summarize(current), Summarize(candidate),
                        Summarize(currentReverse), Summarize(candidateReverse),
                        current, candidate, currentReverse, candidateReverse);

                    async Task RunPair(int trial, bool candidateMode, List<Trial> fresh, List<Trial> reverse)
                    {
                        grid.ClearSort();
                        await Comparison.NextFrame(() => grid.Surface.IsScrollDrawingCurrent);
                        fresh.Add(await Measure(grid, trial, true, false, column, typed || candidateMode,
                            useTypedSortKeys: typed && candidateMode));
                        VerifyOrder(grid, data, compare, grid.SortDirection!.Value);
                        reverse.Add(await Measure(grid, trial + 1, true, false, column, typed || candidateMode,
                            useTypedSortKeys: typed && candidateMode));
                        VerifyOrder(grid, data, compare, grid.SortDirection!.Value);
                    }
                }
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        };
        return app.Run();
    }

    private static void VerifyOrder(FastDataGrid grid, SampleRow[] data, Comparison<SampleRow> compare,
        ListSortDirection direction)
    {
        var previous = -1;
        for (var view = 0; view < data.Length; view++)
        {
            int source = grid.SourceIndex(view);
            if (grid.ViewIndex(source) != view)
                throw new InvalidOperationException($"Invalid source/view mapping at {view}.");
            if (previous >= 0)
            {
                int order = direction == ListSortDirection.Ascending
                    ? compare(data[previous], data[source]) : compare(data[source], data[previous]);
                if (order > 0 || order == 0 && previous > source)
                    throw new InvalidOperationException($"Invalid or unstable sort order at {view}.");
            }
            previous = source;
        }
    }

    internal static int Run(string output, bool compare = false, bool fresh = false)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var data = Comparison.Data(Rows);
                var adapter = Comparison.Create(GridKind.Fast, 28, 7);
                var grid = (FastDataGrid)adapter.Element;
                adapter.SetItems(data);
                var window = new Window { Width = 1080, Height = 680, WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false, Content = grid, Title = "FastDataGrid sort benchmark" };
                var trials = new List<Trial>();
                var baseline = new List<Trial>();
                try
                {
                    var firstFrame = Comparison.NextFrame();
                    window.Show();
                    await firstFrame;
                    await grid.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    grid.SelectedIndex = 4;
                    for (var i = 0; i <= WarmTrials; i++)
                    {
                        if (compare && i % 2 == 0) baseline.Add(await Measure(grid, i, false, true, grid.Columns[1]));
                        trials.Add(await Measure(grid, i, true, fresh || compare, grid.Columns[1]));
                        if (compare && i % 2 != 0) baseline.Add(await Measure(grid, i, false, true, grid.Columns[1]));
                        if (data[0].Id != 0 || data[^1].Id != Rows - 1)
                            throw new InvalidOperationException("Source order changed.");
                    }
                }
                finally { window.Close(); }
                var warm = Summarize(trials);
                var baselineWarm = compare ? Summarize(baseline) : null;
                output = Path.GetFullPath(output);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllText(output, JsonSerializer.Serialize(new
                {
                    Rows, WarmTrials, Fresh = fresh || compare, Column = "Name", Runtime = RuntimeInformation.FrameworkDescription,
                    Window = "1080×680 DIP", ProbeIntervalMs = ProbeInterval.TotalMilliseconds,
                    Warm = warm, Trials = trials,
                    Baseline = baselineWarm is not null ? new { Warm = baselineWarm, Trials = baseline } : null
                }, new JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"Rows={Rows:N0}, sort median={warm.PublishMilliseconds.Median:F1} ms, " +
                    $"snapshot={warm.SnapshotMilliseconds.Median:F1} ms, order={warm.OrderMilliseconds.Median:F1} ms, " +
                    $"input gap p95={warm.InputGapMilliseconds.P95:F1} ms, max={warm.InputGapMilliseconds.Max:F1} ms");
                if (baselineWarm is not null)
                    Console.WriteLine($"Baseline: sort median={baselineWarm.PublishMilliseconds.Median:F1} ms, " +
                        $"snapshot={baselineWarm.SnapshotMilliseconds.Median:F1} ms, order={baselineWarm.OrderMilliseconds.Median:F1} ms, " +
                        $"input gap p95={baselineWarm.InputGapMilliseconds.P95:F1} ms, max={baselineWarm.InputGapMilliseconds.Max:F1} ms");
                app.Shutdown(0);
            }
            catch (Exception error) { Console.Error.WriteLine(error); app.Shutdown(1); }
        };
        return app.Run();
    }

    private static Summary Summarize(List<Trial> trials) => new(
        Program.Statistics.From(trials.Skip(1).Select(t => t.PublishMilliseconds)),
        Program.Statistics.From(trials.Skip(1).Select(t => t.RenderingMilliseconds)),
        Program.Statistics.From(trials.Skip(1).SelectMany(t => t.InputGaps)),
        Program.Statistics.From(trials.Skip(1).Select(t => t.Timings.SnapshotMilliseconds)),
        Program.Statistics.From(trials.Skip(1).Select(t => t.Timings.OrderMilliseconds)),
        Program.Statistics.From(trials.Skip(1).Select(t => (double)t.UiAllocatedBytes)),
        Program.Statistics.From(trials.Skip(1).Select(t => (double)t.ProcessAllocatedBytes)));

    private static async Task<Trial> Measure(FastDataGrid grid, int trial, bool useCollationKeys, bool fresh,
        FastDataGridColumn column, bool useCachedPropertyGetter = true, bool useTypedSortKeys = true)
    {
        if (fresh) grid.ClearSort();
        var direction = trial % 2 == 0 ? ListSortDirection.Ascending : ListSortDirection.Descending;
        var selected = grid.SelectedItem;
        var gaps = new List<double>();
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = ProbeInterval };
        var start = Stopwatch.GetTimestamp();
        var previous = start;
        timer.Tick += (_, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            gaps.Add(Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds);
            previous = now;
        };
        double publish;
        double rendering;
        long uiAllocation;
        long processAllocation;
        var timings = default(SortTimings);
        try
        {
            timer.Start();
            long uiBefore = GC.GetAllocatedBytesForCurrentThread();
            long processBefore = GC.GetTotalAllocatedBytes(true);
            if (!await grid.SortCoreAsync(column, direction, default, useCollationKeys, value => timings = value,
                useCachedPropertyGetter, useTypedSortKeys))
                throw new InvalidOperationException("Sort did not complete.");
            publish = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            uiAllocation = GC.GetAllocatedBytesForCurrentThread() - uiBefore;
            processAllocation = GC.GetTotalAllocatedBytes(true) - processBefore;
            await Comparison.NextFrame(() => grid.Surface.IsScrollDrawingCurrent);
            rendering = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        finally { timer.Stop(); }
        var responses = gaps.Count;
        gaps.Add(Stopwatch.GetElapsedTime(previous).TotalMilliseconds);
        if (!ReferenceEquals(selected, grid.SelectedItem) || !ReferenceEquals(selected, grid.Row(grid.SelectedIndex)))
            throw new InvalidOperationException("Selected identity changed.");
        return new(trial, direction.ToString(), publish, rendering, responses, gaps.ToArray(), timings,
            VisualTreeHelper.GetDpi(grid).PixelsPerInchX, uiAllocation, processAllocation);
    }

    private sealed record Trial(int Number, string Direction, double PublishMilliseconds, double RenderingMilliseconds,
        int InputResponses, double[] InputGaps, SortTimings Timings, double Dpi,
        long UiAllocatedBytes, long ProcessAllocatedBytes);

    private sealed record Summary(Program.Statistics PublishMilliseconds, Program.Statistics RenderingMilliseconds,
        Program.Statistics InputGapMilliseconds, Program.Statistics SnapshotMilliseconds, Program.Statistics OrderMilliseconds,
        Program.Statistics UiAllocatedBytes, Program.Statistics ProcessAllocatedBytes);
    private sealed record BindingSortResult(string Column, Summary Baseline, Summary Optimized,
        Summary BaselineReverse, Summary OptimizedReverse, List<Trial> BaselineTrials, List<Trial> OptimizedTrials,
        List<Trial> BaselineReverseTrials, List<Trial> OptimizedReverseTrials);
}
