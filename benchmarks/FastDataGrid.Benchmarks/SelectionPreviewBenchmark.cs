using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FastDataGrid.Demo;

namespace FastDataGrid.Benchmarks;

internal static class SelectionPreviewBenchmark
{
    private const int RowCount = 100_000;
    private const int Columns = 7;
    private const int ChangesPerTrial = 80;
    private const int WarmTrials = 3;

    internal static int Run(string output)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var source = Comparison.Data(RowCount);
                var trials = new List<Trial>();
                foreach (var mutableBrush in new[] { false, true })
                    for (var trial = 0; trial <= WarmTrials; trial++)
                    {
                        trials.Add(await Measure(source, mutableBrush, trial % 2 != 0, trial));
                        trials.Add(await Measure(source, mutableBrush, trial % 2 == 0, trial));
                    }

                var summaries = trials.Where(t => t.Number > 0).GroupBy(t => (t.MutableBrush, t.Retained))
                    .Select(group => new
                    {
                        group.Key.MutableBrush,
                        group.Key.Retained,
                        BodyDraws = group.Sum(t => t.BodyDraws),
                        TextFormats = group.Sum(t => t.TextFormats),
                        AllocationBytesPerChange = Program.Statistics.From(group.Select(t => t.AllocatedBytes / (double)ChangesPerTrial)),
                        SetRowMs = Program.Statistics.From(group.SelectMany(t => t.SetRowMs)),
                        ToRenderingCallbackMs = Program.Statistics.From(group.SelectMany(t => t.ToRenderingCallbackMs))
                    }).ToArray();
                output = Path.GetFullPath(output);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllText(output, JsonSerializer.Serialize(new
                {
                    Runtime = RuntimeInformation.FrameworkDescription, Rows = RowCount, Columns,
                    Window = "1080×680 DIP client", WarmTrials, ChangesPerTrial, Summaries = summaries, Trials = trials
                }, new JsonSerializerOptions { WriteIndented = true }));
                foreach (var result in summaries)
                    Console.WriteLine($"Mutable brush={result.MutableBrush}, retained={result.Retained}: " +
                        $"body={result.BodyDraws}, formatted={result.TextFormats}, " +
                        $"render callback median={result.ToRenderingCallbackMs.Median:F2} ms, " +
                        $"UI allocation median={result.AllocationBytesPerChange.Median:F0} bytes/change");
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }

    private static async Task<Trial> Measure(SampleRow[] source, bool mutableBrush, bool retained, int number)
    {
        var adapter = Comparison.Create(GridKind.Fast, 28, Columns);
        var grid = (FastDataGrid)adapter.Element;
        if (mutableBrush) grid.SetValue(Control.ForegroundProperty, new SolidColorBrush(Colors.Black));
        var preview = grid.Surface.EnableSelectionPreview(retained);
        adapter.SetItems(source);

        var window = new Window
        {
            Width = 1080, Height = 680, ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, Title = "FastDataGrid selection drawing benchmark", Content = grid
        };
        try
        {
            var firstFrame = Comparison.NextFrame();
            window.Show();
            await firstFrame;
            await grid.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var setTimes = new double[ChangesPerTrial];
            var callbackTimes = new double[ChangesPerTrial];
            var bodyDraws = preview.BodyDraws;
            var textFormats = preview.TextFormats;
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < ChangesPerTrial; i++)
            {
                var next = Comparison.NextFrame();
                var started = Stopwatch.GetTimestamp();
                grid.Surface.SetSelectionPreviewRow(i % 8);
                setTimes[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                await next;
                callbackTimes[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                await grid.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            }
            return new(mutableBrush, retained, number, preview.BodyDraws - bodyDraws,
                preview.TextFormats - textFormats, GC.GetAllocatedBytesForCurrentThread() - allocated,
                setTimes, callbackTimes, VisualTreeHelper.GetDpi(grid).PixelsPerInchX);
        }
        finally { window.Close(); }
    }

    private sealed record Trial(bool MutableBrush, bool Retained, int Number, int BodyDraws, int TextFormats,
        long AllocatedBytes, double[] SetRowMs, double[] ToRenderingCallbackMs, double Dpi);
}
