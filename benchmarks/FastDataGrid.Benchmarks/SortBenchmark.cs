using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using FastDataGrid.Demo;

namespace FastDataGrid.Benchmarks;

internal static class SortBenchmark
{
    private const int Rows = 1_000_000;
    private const int WarmTrials = 3;
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromMilliseconds(8);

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
                        if (compare && i % 2 == 0) baseline.Add(await Measure(grid, data, i, false, true));
                        trials.Add(await Measure(grid, data, i, true, fresh || compare));
                        if (compare && i % 2 != 0) baseline.Add(await Measure(grid, data, i, false, true));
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
        Program.Statistics.From(trials.Skip(1).Select(t => t.Timings.OrderMilliseconds)));

    private static async Task<Trial> Measure(FastDataGrid grid, SampleRow[] data, int trial, bool useCollationKeys, bool fresh)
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
        var timings = default(SortTimings);
        try
        {
            timer.Start();
            if (!await grid.SortCoreAsync(grid.Columns[1], direction, default, useCollationKeys, value => timings = value))
                throw new InvalidOperationException("Sort did not complete.");
            publish = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            await Comparison.NextFrame(() => grid.Surface.IsScrollDrawingCurrent);
            rendering = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        finally { timer.Stop(); }
        var responses = gaps.Count;
        gaps.Add(Stopwatch.GetElapsedTime(previous).TotalMilliseconds);
        if (!ReferenceEquals(selected, grid.SelectedItem) || !ReferenceEquals(selected, grid.Row(grid.SelectedIndex)))
            throw new InvalidOperationException("Selected identity changed.");
        if (data[0].Id != 0 || data[^1].Id != Rows - 1)
            throw new InvalidOperationException("Source order changed.");
        return new(trial, direction.ToString(), publish, rendering, responses, gaps.ToArray(), timings,
            VisualTreeHelper.GetDpi(grid).PixelsPerInchX);
    }

    private sealed record Trial(int Number, string Direction, double PublishMilliseconds, double RenderingMilliseconds,
        int InputResponses, double[] InputGaps, SortTimings Timings, double Dpi);

    private sealed record Summary(Program.Statistics PublishMilliseconds, Program.Statistics RenderingMilliseconds,
        Program.Statistics InputGapMilliseconds, Program.Statistics SnapshotMilliseconds, Program.Statistics OrderMilliseconds);
}
