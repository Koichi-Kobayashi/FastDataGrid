using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Threading;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private static async Task AutomationClientLifetime()
    {
        var pipeName = $"fdg-lifetime-{Guid.NewGuid():N}";
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var client = StartTestClient("--lifetime-client", pipeName);
        try
        {
            await pipe.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(10));
            using var reader = new StreamReader(pipe, leaveOpen: true);
            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            var closed = new List<WeakReference>();
            for (var i = 0; i < 30; i++)
                closed.Add(await QueryAndClose(reader, writer));

            // Check collection before the external client exits and releases its automation references.
            await WaitForCollection(closed);
            Equal(false, client.HasExited);
            Equal("stale", await ClientCommand(reader, writer, "closed"));

            // A control can unload and load again without the window being closed.
            var grid = LifetimeGrid();
            var window = new Window { Width = 380, Height = 310, Content = grid, ShowInTaskbar = false };
            try
            {
                await Paint(window.Show);
                var handle = new WindowInteropHelper(window).Handle.ToInt64().ToString();
                Equal("held", await ClientCommand(reader, writer, handle));
                await Paint(() => window.Content = null);
                Equal("stale", await ClientCommand(reader, writer, "closed"));
                await Paint(() => { grid.ScrollToOffsets(0, 0); window.Content = grid; });
                Equal("held", await ClientCommand(reader, writer, handle));
            }
            finally { window.Close(); }

            await writer.WriteLineAsync("exit");
            await client.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Equal(0, client.ExitCode);
            Console.WriteLine("PASS: 30 closed grids collected while the UIA client still held their elements.");
        }
        finally
        {
            if (!client.HasExited) client.Kill();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> QueryAndClose(StreamReader reader, StreamWriter writer)
    {
        var grid = LifetimeGrid();
        var window = new Window { Width = 380, Height = 310, Content = grid, ShowInTaskbar = false };
        try
        {
            await Paint(window.Show);
            var handle = new WindowInteropHelper(window).Handle.ToInt64().ToString();
            Equal("held", await ClientCommand(reader, writer, handle));
        }
        finally { window.Close(); }
        return new WeakReference(grid);
    }

    private static FastDataGrid LifetimeGrid()
    {
        var grid = new FastDataGrid { ItemsSource = Enumerable.Repeat("probe", 80).ToArray() };
        AutomationProperties.SetAutomationId(grid, "LifetimeGrid");
        grid.Columns.Add(new FastDataGridTextColumn { Width = 120, Binding = new Binding(".") });
        return grid;
    }

    private static async Task WaitForCollection(List<WeakReference> closed)
    {
        var start = Stopwatch.GetTimestamp();
        do
        {
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.SystemIdle);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            if (closed.All(reference => !reference.IsAlive)) return;
            await Task.Delay(50);
        } while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5));
        Equal(0, closed.Count(reference => reference.IsAlive));
    }

    private static async Task<string?> ClientCommand(StreamReader reader, StreamWriter writer, string command)
    {
        await writer.WriteLineAsync(command);
        return await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static Process StartTestClient(params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return Process.Start(start)!;
    }

    private static void RunLifetimeClient(string pipeName)
    {
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
        pipe.Connect(10000);
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        var held = new List<(AutomationElement Cell, AutomationElement Row, AutomationElement Placeholder,
            GridItemPattern Item, GridPattern Grid, ScrollPattern Scroll, ScrollItemPattern ScrollItem,
            TablePattern Table, TableItemPattern TableItem, AutomationElement Header)>();
        while (reader.ReadLine() is { } command && command != "exit")
        {
            if (command == "closed")
            {
                var last = held[^1];
                CheckUnavailable(() => _ = last.Cell.Current.Name);
                CheckUnavailable(() => _ = last.Row.Current.Name);
                CheckUnavailable(() => _ = last.Placeholder.Current.Name);
                CheckUnavailable(() => _ = last.Item.Current.Row);
                CheckUnavailable(() => _ = last.Grid.Current.RowCount);
                CheckUnavailable(() => _ = last.Scroll.Current.VerticalScrollPercent);
                CheckUnavailable(last.ScrollItem.ScrollIntoView);
                CheckUnavailable(() => _ = last.Table.Current.GetColumnHeaders());
                CheckUnavailable(() => _ = last.TableItem.Current.GetColumnHeaderItems());
                CheckUnavailable(() => _ = last.Header.Current.Name);
                writer.WriteLine("stale");
                continue;
            }

            var window = AutomationElement.FromHandle(new nint(long.Parse(command)));
            var grid = Find(window, "LifetimeGrid")!;
            var gridPattern = (GridPattern)grid.GetCurrentPattern(GridPattern.Pattern);
            var firstCell = Find(grid, "row/0/column/0")!;
            Equal(firstCell, gridPattern.GetItem(0, 0));
            Equal("probe", firstCell.Current.Name);
            var item = (GridItemPattern)firstCell.GetCurrentPattern(GridItemPattern.Pattern);
            var container = (ItemContainerPattern)grid.GetCurrentPattern(ItemContainerPattern.Pattern);
            var row = container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row/79");
            ((VirtualizedItemPattern)row.GetCurrentPattern(VirtualizedItemPattern.Pattern)).Realize();
            SelectionItem(row).Select();
            var selection = (SelectionPattern)grid.GetCurrentPattern(SelectionPattern.Pattern);
            Equal("row/79", selection.Current.GetSelection().Single().Current.AutomationId);
            var placeholder = container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row/0");
            Equal(true, placeholder.TryGetCurrentPattern(VirtualizedItemPattern.Pattern, out _));
            var scroll = (ScrollPattern)grid.GetCurrentPattern(ScrollPattern.Pattern);
            var scrollItem = (ScrollItemPattern)row.GetCurrentPattern(ScrollItemPattern.Pattern);
            var table = (TablePattern)grid.GetCurrentPattern(TablePattern.Pattern);
            var tableItem = (TableItemPattern)firstCell.GetCurrentPattern(TableItemPattern.Pattern);
            var header = tableItem.Current.GetColumnHeaderItems().Single();
            Equal(header, table.Current.GetColumnHeaders().Single());
            held.Add((firstCell, row, placeholder, item, gridPattern, scroll, scrollItem, table, tableItem, header));
            writer.WriteLine("held");
        }
        GC.KeepAlive(held);
    }

    private static void CheckUnavailable(Action read)
    {
        try { read(); }
        catch (ElementNotAvailableException) { return; }
        throw new InvalidOperationException("An element from a detached grid was still available.");
    }
}
