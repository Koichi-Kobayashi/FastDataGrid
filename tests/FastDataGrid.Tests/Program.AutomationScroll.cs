using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace FastDataGrid.Tests;

internal static partial class Program
{
    private static async Task AutomationScrollLimits()
    {
        var grid = new FastDataGrid { ItemsSource = new[] { "row" } };
        for (var i = 0; i < 3; i++)
            grid.Columns.Add(new FastDataGridTextColumn { Width = 120 });
        var window = new Window { Width = 510, Height = 270, Content = grid, ShowInTaskbar = false };
        try
        {
            await Paint(window.Show);
            var peer = UIElementAutomationPeer.CreatePeerForElement(grid);
            var scroll = (IScrollProvider)peer.GetPattern(PatternInterface.Scroll);
            Equal(false, scroll.HorizontallyScrollable);
            Equal(false, scroll.VerticallyScrollable);
            Equal(ScrollPatternIdentifiers.NoScroll, scroll.HorizontalScrollPercent);
            Equal(ScrollPatternIdentifiers.NoScroll, scroll.VerticalScrollPercent);
            Equal(100d, scroll.HorizontalViewSize);
            Equal(100d, scroll.VerticalViewSize);
            scroll.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, ScrollPatternIdentifiers.NoScroll);
            scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.NoAmount);
            ExpectException<InvalidOperationException>(() => scroll.SetScrollPercent(0, ScrollPatternIdentifiers.NoScroll));
            ExpectException<InvalidOperationException>(() => scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.SmallIncrement));

            await Paint(() => grid.ItemsSource = Enumerable.Repeat("row", 40).ToArray());
            Equal(false, scroll.HorizontallyScrollable);
            Equal(true, scroll.VerticallyScrollable);
            var surface = grid.Surface;
            Near(100 * (surface.ActualHeight - GridSurface.HeaderHeight) / surface.ExtentHeight, scroll.VerticalViewSize);
            scroll.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, 40);
            Near(40, scroll.VerticalScrollPercent);
            ExpectException<InvalidOperationException>(() => scroll.Scroll(ScrollAmount.SmallIncrement, ScrollAmount.SmallIncrement));
            ExpectException<ArgumentOutOfRangeException>(() => scroll.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, double.NaN));
            ExpectException<ArgumentOutOfRangeException>(() => scroll.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, 101));
            ExpectException<ArgumentOutOfRangeException>(() => scroll.Scroll(ScrollAmount.NoAmount, (ScrollAmount)123));
            Near(40, scroll.VerticalScrollPercent);

            await Paint(() => grid.IsEnabled = false);
            Equal(true, scroll.VerticallyScrollable);
            ExpectException<ElementNotEnabledException>(() => scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.SmallIncrement));
            ExpectException<ElementNotEnabledException>(() => scroll.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, 0));
            var row = peer.GetChildren().First(child => child.GetAutomationControlType() == AutomationControlType.DataItem);
            var item = (IScrollItemProvider)row.GetPattern(PatternInterface.ScrollItem);
            ExpectException<ElementNotEnabledException>(item.ScrollIntoView);

            await Paint(() =>
            {
                grid.IsEnabled = true;
                grid.FlowDirection = FlowDirection.RightToLeft;
                for (var i = 0; i < 4; i++)
                    grid.Columns.Add(new FastDataGridTextColumn { Width = 120 });
            });
            scroll.SetScrollPercent(0, ScrollPatternIdentifiers.NoScroll);
            Equal(0d, grid.HorizontalOffset);
            Equal(true, surface.Bounds(-1, 0).Right > surface.Bounds(-1, 1).Right);
            scroll.SetScrollPercent(100, ScrollPatternIdentifiers.NoScroll);
            Equal(surface.ExtentWidth - surface.ViewportWidth, grid.HorizontalOffset);
            Equal(true, surface.Bounds(-1, 6).Left < surface.Bounds(-1, 5).Left);
        }
        finally { window.Close(); }
    }

    private static void RunScrollClient(AutomationElement grid)
    {
        var scroll = (ScrollPattern)grid.GetCurrentPattern(ScrollPattern.Pattern);
        var before = scroll.Current;
        Equal(true, before.HorizontallyScrollable);
        Equal(true, before.VerticallyScrollable);
        Equal(0d, before.HorizontalScrollPercent);
        Equal(0d, before.VerticalScrollPercent);
        Equal(true, before.HorizontalViewSize is > 0 and < 100);
        Equal(true, before.VerticalViewSize is > 0 and < 100);
        var first = Find(grid, "row-key/0")!;
        var firstCell = Find(grid, "row-key/0/column-key/c1")!;
        var tableItem = (TableItemPattern)firstCell.GetCurrentPattern(TableItemPattern.Pattern);
        var firstHeader = tableItem.Current.GetColumnHeaderItems().Single();
        var scrollItem = (ScrollItemPattern)first.GetCurrentPattern(ScrollItemPattern.Pattern);
        var selection = (SelectionPattern)grid.GetCurrentPattern(SelectionPattern.Pattern);
        Equal(first, selection.Current.GetSelection().Single());

        using var horizontalChanged = new ManualResetEventSlim();
        using var verticalChanged = new ManualResetEventSlim();
        AutomationPropertyChangedEventHandler onChanged = (_, change) =>
        {
            if (change.NewValue is not double value) return;
            if (change.Property == ScrollPattern.HorizontalScrollPercentProperty && Math.Abs(value - 25) < 1e-9)
                horizontalChanged.Set();
            if (change.Property == ScrollPattern.VerticalScrollPercentProperty && Math.Abs(value - 50) < 1e-9)
                verticalChanged.Set();
        };
        Automation.AddAutomationPropertyChangedEventHandler(grid, TreeScope.Element, onChanged,
            ScrollPattern.HorizontalScrollPercentProperty, ScrollPattern.VerticalScrollPercentProperty);
        try
        {
            scroll.SetScrollPercent(25, 50);
            Equal(true, horizontalChanged.Wait(TimeSpan.FromSeconds(3)));
            Equal(true, verticalChanged.Wait(TimeSpan.FromSeconds(3)));
        }
        finally { Automation.RemoveAutomationPropertyChangedEventHandler(grid, onChanged); }
        Near(25, scroll.Current.HorizontalScrollPercent);
        Near(50, scroll.Current.VerticalScrollPercent);

        var horizontalPage = 100 * scroll.Current.HorizontalViewSize / (100 - scroll.Current.HorizontalViewSize);
        var verticalLine = 100d / (1_000_000 * (1 - scroll.Current.VerticalViewSize / 100));
        scroll.Scroll(ScrollAmount.LargeIncrement, ScrollAmount.SmallDecrement);
        Near(25 + horizontalPage, scroll.Current.HorizontalScrollPercent);
        Near(50 - verticalLine, scroll.Current.VerticalScrollPercent);
        scroll.Scroll(ScrollAmount.LargeDecrement, ScrollAmount.SmallIncrement);
        Near(25, scroll.Current.HorizontalScrollPercent);
        Near(50, scroll.Current.VerticalScrollPercent);
        scroll.SetScrollPercent(ScrollPattern.NoScroll, 100);
        Near(25, scroll.Current.HorizontalScrollPercent);
        Near(100, scroll.Current.VerticalScrollPercent);
        scroll.SetScrollPercent(100, ScrollPattern.NoScroll);
        Near(100, scroll.Current.HorizontalScrollPercent);
        Near(100, scroll.Current.VerticalScrollPercent);
        var lastCell = Find(grid, "row-key/999999/column-key/c399")!;
        Equal(false, lastCell.Current.IsOffscreen);
        Equal(firstHeader, tableItem.Current.GetColumnHeaderItems().Single());
        Equal(true, firstHeader.Current.IsOffscreen);
        var lastTableItem = (TableItemPattern)lastCell.GetCurrentPattern(TableItemPattern.Pattern);
        var lastHeader = lastTableItem.Current.GetColumnHeaderItems().Single();
        Equal("column-key/c399", lastHeader.Current.AutomationId);
        Equal(false, lastHeader.Current.IsOffscreen);
        Equal(true, first.Current.IsOffscreen);
        Equal(0, selection.Current.GetSelection().Length);

        var container = (ItemContainerPattern)grid.GetCurrentPattern(ItemContainerPattern.Pattern);
        var placeholder = container.FindItemByProperty(null, AutomationElement.AutomationIdProperty, "row-key/1");
        Equal(false, placeholder.TryGetCurrentPattern(ScrollItemPattern.Pattern, out _));
        scrollItem.ScrollIntoView();
        Near(100, scroll.Current.HorizontalScrollPercent);
        Near(0, scroll.Current.VerticalScrollPercent);
        Equal(false, first.Current.IsOffscreen);
        Equal("row-key/0", selection.Current.GetSelection().Single().Current.AutomationId);
    }

    private static void Near(double expected, double actual)
    {
        if (Math.Abs(expected - actual) > 1e-8 || !double.IsFinite(actual))
            throw new InvalidOperationException($"Expected {expected}, got {actual}.");
        checks++;
    }

    private static void ExpectException<T>(Action operation) where T : Exception
    {
        try { operation(); }
        catch (T) { checks++; return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
