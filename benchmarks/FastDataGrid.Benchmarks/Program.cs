using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FastDataGrid.Demo;

namespace FastDataGrid.Benchmarks;

internal static class Program
{
    private static readonly JsonSerializerOptions json = new() { WriteIndented = true };

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            return args switch
            {
                ["--worker", var kind, var count, var repeats, var frames, var columns, var uia, var path] =>
                    RunWorker(Enum.Parse<GridKind>(kind), int.Parse(count), int.Parse(repeats), int.Parse(frames),
                        int.Parse(columns), bool.Parse(uia), path),
                ["--uia-client", var handle, var stop, var result] => RunClient(long.Parse(handle), stop, result),
                ["--selection-preview", var output] => SelectionPreviewBenchmark.Run(output),
                ["--sort", var output] => SortBenchmark.Run(output),
                ["--sort-fresh", var output] => SortBenchmark.Run(output, fresh: true),
                ["--sort-compare", var output] => SortBenchmark.Run(output, compare: true),
                ["--binding-access", var output] => BindingBenchmark.Access(output),
                ["--binding-sort", var output] => SortBenchmark.RunBindingComparison(output),
                ["--typed-sort", var output] => SortBenchmark.RunBindingComparison(output, typed: true),
                ["--binding-ui-worker", var mode, var rows, var output] =>
                    BindingUi(mode, int.Parse(rows), output),
                _ => RunMatrix(args)
            };
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static int RunMatrix(string[] args)
    {
        if (args is ["--help"])
        {
            Console.WriteLine("Usage: FastDataGrid.Benchmarks [output.json] [counts] [warm-trials] [scroll-frames] [columns] [kinds] [uia:true|false]");
            Console.WriteLine("       FastDataGrid.Benchmarks --selection-preview output.json");
            Console.WriteLine("       FastDataGrid.Benchmarks --sort output.json");
            Console.WriteLine("       FastDataGrid.Benchmarks --sort-fresh output.json");
            Console.WriteLine("       FastDataGrid.Benchmarks --sort-compare output.json");
            Console.WriteLine("       FastDataGrid.Benchmarks --binding-access output.json");
            Console.WriteLine("       FastDataGrid.Benchmarks --binding-sort output.json");
            Console.WriteLine("       FastDataGrid.Benchmarks --typed-sort output.json");
            Console.WriteLine("       FastDataGrid.Benchmarks --binding-ui-worker mode rows output.json");
            return 0;
        }
        var output = Path.GetFullPath(args.ElementAtOrDefault(0) ?? "artifacts/benchmark.json");
        var counts = (args.ElementAtOrDefault(1) ?? "100,1000,10000,100000,1000000").Split(',').Select(int.Parse);
        var repeats = int.Parse(args.ElementAtOrDefault(2) ?? "3");
        var frames = int.Parse(args.ElementAtOrDefault(3) ?? "60");
        var columns = int.Parse(args.ElementAtOrDefault(4) ?? "7");
        var kinds = (args.ElementAtOrDefault(5) ?? "Standard,Optimized,ListView,Fast,Layered").Split(',').Select(Enum.Parse<GridKind>).ToArray();
        var measureUia = bool.Parse(args.ElementAtOrDefault(6) ?? "false");
        if (repeats < 1 || frames < 2 || columns < 1) throw new ArgumentOutOfRangeException(nameof(args));
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var scenarios = new List<Scenario>();
        foreach (var count in counts)
            foreach (var kind in kinds)
                foreach (var uia in measureUia && kind == GridKind.Fast ? new[] { false, true } : [false])
                {
                    Console.WriteLine($"{kind}  {count:N0} rows  {columns} columns  UIA={uia}");
                    var workerPath = output + ".worker.json";
                    // 先に計測したコントロールのキャッシュの影響を避けるため、各シナリオを別プロセスで実行する。
                    using var worker = Start("--worker", kind.ToString(), count.ToString(), repeats.ToString(),
                        frames.ToString(), columns.ToString(), uia.ToString(), workerPath);
                    if (!worker.WaitForExit(240_000))
                    {
                        worker.Kill(entireProcessTree: true);
                        throw new TimeoutException("WPF benchmark worker timed out.");
                    }
                    if (worker.ExitCode != 0) throw new InvalidOperationException($"Worker exited {worker.ExitCode}.");
                    scenarios.Add(JsonSerializer.Deserialize<Scenario>(File.ReadAllText(workerPath))!);
                    File.Delete(workerPath);
                    File.WriteAllText(output, JsonSerializer.Serialize(new
                    {
                        Utc = DateTimeOffset.UtcNow, OS = RuntimeInformation.OSDescription,
                        Runtime = RuntimeInformation.FrameworkDescription, CPU = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
                        LogicalProcessors = Environment.ProcessorCount, Window = "1080×680 DIP client", Font = "Segoe UI 14 DIP",
                        RowHeight = 28, HeaderHeight = 32, FramesPerTrial = frames, WarmTrials = repeats,
                        Scenarios = scenarios
                    }, json));
                }
        return 0;
    }

    private static Process Start(params string[] args)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start)!;
    }

    private static int RunWorker(GridKind kind, int count, int repeats, int frames, int columns, bool uia, string output)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var started = Stopwatch.GetTimestamp();
                var source = Comparison.Data(count);
                var replacement = (SampleRow[])source.Clone();
                var setup = Ms(started);
                var trials = new List<Trial>();
                for (var i = 0; i <= repeats; i++)
                    trials.Add(await Measure(kind, source, replacement, frames, columns, uia, output));
                var warm = new Dictionary<string, Statistics>();
                foreach (var name in trials[0].Metrics.Keys)
                    warm.Add(name, Statistics.From(trials.Skip(1).Select(t => t.Metrics[name])));
                var frameStats = Statistics.From(trials.Skip(1).SelectMany(t => t.RenderIntervals));
                File.WriteAllText(output, JsonSerializer.Serialize(
                    new Scenario(kind.ToString(), count, columns, uia, setup, trials[0], frameStats, warm, trials.Skip(1).ToArray()), json));
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }

    private static async Task<Trial> Measure(GridKind kind, Array items, Array replacement,
        int frames, int columns, bool uia, string path, Func<GridAdapter>? factory = null, Action? update = null)
    {
        var w = new Window { Width = 1080, Height = 680, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, Title = "FastDataGrid benchmark" };
        if (factory is not null) w.ShowActivated = false;
        var metrics = new Dictionary<string, double>();
        Process? client = null;
        var clientStop = path + ".uia-stop";
        var clientResult = path + ".uia-result";
        try
        {
            var heapBefore = GC.GetTotalMemory(true);
            using var process = Process.GetCurrentProcess();
            process.Refresh();
            var privateBefore = process.PrivateMemorySize64;
            var allocatedBefore = GC.GetTotalAllocatedBytes(true);
            var collections = Enumerable.Range(0, 3).Select(GC.CollectionCount).ToArray();
            var start = Stopwatch.GetTimestamp();
            var adapter = factory?.Invoke() ?? Comparison.Create(kind, 28, columns, fastFactory: () => CreateFastGrid(kind));
            metrics["CreateMs"] = Ms(start);
            w.Content = adapter.Element;
            var firstFrame = Comparison.NextFrame();
            var phaseStart = Stopwatch.GetTimestamp();
            adapter.SetItems(items);
            metrics["SourceSetMs"] = Ms(phaseStart);
            var layoutStart = Stopwatch.GetTimestamp();
            w.Show();
            w.UpdateLayout();
            metrics["ShowAndLayoutMs"] = Ms(layoutStart);
            await firstFrame;
            metrics["SourceToRenderCallbackMs"] = Ms(phaseStart);
            await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
            metrics["SourceToInputQueueMs"] = Ms(phaseStart);
            metrics["Visuals"] = Comparison.VisualCount(adapter.Element);
            var dpi = VisualTreeHelper.GetDpi(w);
            var tier = RenderCapability.Tier >> 16;

            if (uia)
            {
                File.Delete(clientStop);
                File.Delete(clientResult);
                client = Start("--uia-client", new WindowInteropHelper(w).Handle.ToInt64().ToString(), clientStop, clientResult);
                var waitStart = Stopwatch.GetTimestamp();
                while (!File.Exists(clientResult + ".ready"))
                {
                    if (client.HasExited || Ms(waitStart) > 6000) throw new InvalidOperationException("UIA sampler did not connect.");
                    await Task.Delay(20);
                }
            }

            phaseStart = Stopwatch.GetTimestamp();
            var replaceFrame = Comparison.NextFrame();
            adapter.SetItems(replacement);
            await replaceFrame;
            metrics["ReplaceToRenderCallbackMs"] = Ms(phaseStart);

            var intervals = new List<double>(frames);
            var response = new List<double>(frames);
            var completion = new List<double>(frames);
            var scrollAllocated = GC.GetAllocatedBytesForCurrentThread();
            var cpuStart = process.TotalProcessorTime;
            var scrollStart = Stopwatch.GetTimestamp();
            var previousFrame = await Comparison.NextFrame();
            // WPF の Rendering は、保留中の描画更新に要求したスクロール位置が反映される前に発生することがある。
            Func<bool>? renderedRequestedOffset = adapter.Element is FastDataGrid fast
                ? () => fast.Surface.IsScrollDrawingCurrent
                : null;
            for (var frame = 0; frame < frames; frame++)
            {
                var timestamp = Stopwatch.GetTimestamp();
                var top = items.Length > 30 ? Math.Min(items.Length - 28, frame * 3d) * 28 : 0;
                adapter.Scroll(frame / 12 % 2 == 0 ? 0 : 130, top);
                var next = Comparison.NextFrame(renderedRequestedOffset);
                var checkpoint = w.Dispatcher.InvokeAsync(() => Ms(timestamp), DispatcherPriority.Input);
                var rendered = await next;
                completion.Add(Ms(timestamp));
                var interval = (rendered - previousFrame).TotalMilliseconds;
                if (interval > 0) intervals.Add(interval);
                previousFrame = rendered;
                response.Add(await checkpoint);
            }
            var scrollMs = Ms(scrollStart);
            var scrollCpuMs = (process.TotalProcessorTime - cpuStart).TotalMilliseconds;
            metrics["ScrollUiAllocatedBytesPerRequest"] = (GC.GetAllocatedBytesForCurrentThread() - scrollAllocated) / (double)frames;
            metrics["ScrollCpuMsPerRequest"] = scrollCpuMs / frames;
            metrics["ScrollCpuPercentOfOneCore"] = 100 * scrollCpuMs / scrollMs;
            metrics["ScrollIntervalsAbove16_67Ms"] = intervals.Count(value => value > 1000d / 60);
            metrics["ScrollIntervalsAbove33_33Ms"] = intervals.Count(value => value > 2000d / 60);
            metrics["ScrollRequestToCallbackMs"] = Statistics.From(completion).Median;
            metrics["MaxInputQueueDelayMs"] = response.Max();
            process.Refresh();
            metrics["PrivateDeltaBytes"] = process.PrivateMemorySize64 - privateBefore;
            metrics["AllocationBytes"] = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
            for (var i = 0; i < 3; i++) metrics[$"Gen{i}Collections"] = GC.CollectionCount(i) - collections[i];
            metrics["RetainedManagedDeltaBytes"] = GC.GetTotalMemory(true) - heapBefore;
            if (update is not null)
            {
                adapter.Scroll(0, 0);
                await Comparison.NextFrame(renderedRequestedOffset);
                var updatedFrame = Comparison.NextFrame(renderedRequestedOffset);
                var updatedAt = Stopwatch.GetTimestamp();
                var updateCpu = process.TotalProcessorTime;
                var updateAllocated = GC.GetTotalAllocatedBytes(true);
                update();
                metrics["BatchNotifyMs"] = Ms(updatedAt);
                var input = w.Dispatcher.InvokeAsync(() => Ms(updatedAt), DispatcherPriority.Input);
                await updatedFrame;
                metrics["UpdateToRenderCallbackMs"] = Ms(updatedAt);
                metrics["UpdateToInputQueueMs"] = await input;
                metrics["UpdateCpuMs"] = (process.TotalProcessorTime - updateCpu).TotalMilliseconds;
                metrics["UpdateAllocatedBytes"] = GC.GetTotalAllocatedBytes(true) - updateAllocated;
            }
            var uiaQueries = 0;
            if (client is not null)
            {
                File.WriteAllText(clientStop, "");
                while (!client.HasExited)
                {
                    if (Ms(scrollStart) > scrollMs + 6000) throw new TimeoutException("UIA sampler did not stop.");
                    await Task.Delay(20);
                }
                if (client.ExitCode != 0) throw new InvalidOperationException("UIA sampler failed.");
                uiaQueries = int.Parse(File.ReadAllText(clientResult));
            }
            var fresh = factory?.Invoke() ?? Comparison.Create(kind, 28, columns,
                fastFactory: () => CreateFastGrid(kind));
            var emptyFrame = Comparison.NextFrame();
            w.Content = fresh.Element;
            await emptyFrame;
            await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var publishedFrame = Comparison.NextFrame();
            var publishStart = Stopwatch.GetTimestamp();
            fresh.SetItems(items);
            await publishedFrame;
            metrics["PublishedFirstToRenderCallbackMs"] = Ms(publishStart);
            await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
            metrics["PublishedFirstToInputQueueMs"] = Ms(publishStart);
            return new(metrics, intervals.ToArray(), Statistics.From(intervals), dpi.PixelsPerInchX, tier, uiaQueries);
        }
        finally
        {
            if (client is not null)
            {
                if (!client.HasExited) client.Kill();
                client.Dispose();
                File.Delete(clientStop);
                File.Delete(clientResult);
                File.Delete(clientResult + ".ready");
            }
            w.Close();
        }
    }

    private static int BindingUi(string mode, int count, string output)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var data = BindingBenchmark.Data(count);
                var replacement = (BindingBenchmark.Row[])data.Clone();
                var trials = new List<Trial>();
                const int repeats = 2;
                const int frames = 16;
                for (int i = 0; i <= repeats; i++)
                    trials.Add(await Measure(GridKind.Fast, data, replacement, frames, BindingBenchmark.ColumnCount,
                        false, output, () => BindingBenchmark.CreateGrid(mode), () => BindingBenchmark.Update(data)));
                var warm = trials[0].Metrics.Keys.ToDictionary(name => name,
                    name => Statistics.From(trials.Skip(1).Select(trial => trial.Metrics[name])));
                File.WriteAllText(output, JsonSerializer.Serialize(new
                {
                    Mode = mode, Rows = count, WarmTrials = repeats, ScrollFramesPerTrial = frames,
                    Runtime = RuntimeInformation.FrameworkDescription, OS = RuntimeInformation.OSDescription,
                    CPU = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
                    Cold = trials[0], Warm = warm,
                    WarmFrames = Statistics.From(trials.Skip(1).SelectMany(trial => trial.RenderIntervals)),
                    Trials = trials.Skip(1).ToArray()
                }, json));
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }

    private static FastDataGrid CreateFastGrid(GridKind kind)
    {
        var grid = new FastDataGrid { LayeredDrawing = kind == GridKind.Layered };
        grid.Surface.RetainScrollDrawing = kind != GridKind.LegacyScroll;
        return grid;
    }

    private static int RunClient(long handle, string stop, string result)
    {
        var window = AutomationElement.FromHandle(new nint(handle));
        var grid = window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "GalleryGrid"));
        if (grid is null) return 2;
        var pattern = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
        _ = pattern.Current.RowCount;
        var queries = 0;
        if (pattern.Current.RowCount > 0) _ = pattern.GetItem(0, 0).Current.Name;
        File.WriteAllText(result + ".ready", "");
        var headerType = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.HeaderItem);
        while (!File.Exists(stop))
        {
            _ = pattern.Current.RowCount;
            try
            {
                var header = grid.FindFirst(TreeScope.Children, headerType);
                if (header is not null) _ = header.Current.Name;
            }
            catch (ElementNotAvailableException)
            {
                // The source may have changed between enumeration and reading the header.
            }
            queries++;
            Thread.Sleep(16);
        }
        File.WriteAllText(result, queries.ToString());
        return 0;
    }

    private static double Ms(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    public sealed record Trial(Dictionary<string, double> Metrics, double[] RenderIntervals,
        Statistics ScrollRenderMs, double Dpi, int RenderTier, int UiaQueries);
    public sealed record Scenario(string Kind, int Rows, int Columns, bool UiaClient, double DataPreparationMs,
        Trial Cold, Statistics WarmRenderMs, Dictionary<string, Statistics> Warm, Trial[] WarmTrials);
    public sealed record Statistics(double Min, double Median, double P95, double Max)
    {
        internal static Statistics From(IEnumerable<double> samples)
        {
            var values = samples.Order().ToArray();
            if (values.Length == 0) return new(0, 0, 0, 0);
            var mid = values.Length / 2;
            var median = values.Length % 2 == 0 ? (values[mid - 1] + values[mid]) / 2 : values[mid];
            return new(values[0], median, values[(int)Math.Ceiling(values.Length * .95) - 1], values[^1]);
        }
    }
}





