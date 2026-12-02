using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace FastDataGrid;

internal sealed partial class FastDataGridAutomationPeer
{
    private ScrollAxis HorizontalAxis
    {
        get
        {
            CheckAttached();
            var surface = Grid.Surface;
            return new(surface.ExtentWidth, surface.ViewportWidth, surface.HorizontalOffset);
        }
    }

    private ScrollAxis VerticalAxis
    {
        get
        {
            CheckAttached();
            var surface = Grid.Surface;
            return new(surface.ExtentHeight, surface.ViewportHeight, surface.VerticalOffset);
        }
    }

    bool IScrollProvider.HorizontallyScrollable => HorizontalAxis.Scrollable;
    bool IScrollProvider.VerticallyScrollable => VerticalAxis.Scrollable;
    double IScrollProvider.HorizontalScrollPercent => HorizontalAxis.Percent;
    double IScrollProvider.VerticalScrollPercent => VerticalAxis.Percent;
    double IScrollProvider.HorizontalViewSize => HorizontalAxis.ViewSize;
    double IScrollProvider.VerticalViewSize => VerticalAxis.ViewSize;

    void IScrollProvider.Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount)
    {
        CheckScrollEnabled();
        var horizontal = HorizontalAxis;
        var vertical = VerticalAxis;
        // Validate both axes before committing either offset so rejected requests leave the viewport intact.
        var x = horizontal.ScrollBy(horizontalAmount, GridSurface.HorizontalLineSize, nameof(horizontalAmount));
        var y = vertical.ScrollBy(verticalAmount, Grid.RowHeight, nameof(verticalAmount));
        Grid.Surface.SetOffsets(x, y);
    }

    void IScrollProvider.SetScrollPercent(double horizontalPercent, double verticalPercent)
    {
        CheckScrollEnabled();
        var x = HorizontalAxis.OffsetForPercent(horizontalPercent, nameof(horizontalPercent));
        var y = VerticalAxis.OffsetForPercent(verticalPercent, nameof(verticalPercent));
        Grid.Surface.SetOffsets(x, y);
    }

    private void CheckScrollEnabled()
    {
        CheckAttached();
        if (!Grid.IsEnabled) throw new ElementNotEnabledException();
    }

    internal void NotifyScrollChanged(ScrollChangedEventArgs change)
    {
        if (detached || !ListenerExists(AutomationEvents.PropertyChanged)) return;
        // Derive the previous metrics from WPF's deltas to publish only properties that changed.
        ScrollAxis horizontal = new(change.ExtentWidth, change.ViewportWidth, change.HorizontalOffset);
        ScrollAxis vertical = new(change.ExtentHeight, change.ViewportHeight, change.VerticalOffset);
        NotifyAxis(horizontal, new(horizontal.Extent - change.ExtentWidthChange,
            horizontal.Viewport - change.ViewportWidthChange, horizontal.Offset - change.HorizontalChange),
            ScrollPatternIdentifiers.HorizontallyScrollableProperty,
            ScrollPatternIdentifiers.HorizontalScrollPercentProperty, ScrollPatternIdentifiers.HorizontalViewSizeProperty);
        NotifyAxis(vertical, new(vertical.Extent - change.ExtentHeightChange,
            vertical.Viewport - change.ViewportHeightChange, vertical.Offset - change.VerticalChange),
            ScrollPatternIdentifiers.VerticallyScrollableProperty,
            ScrollPatternIdentifiers.VerticalScrollPercentProperty, ScrollPatternIdentifiers.VerticalViewSizeProperty);
    }

    private void NotifyAxis(ScrollAxis current, ScrollAxis previous, AutomationProperty scrollable,
        AutomationProperty percent, AutomationProperty viewSize)
    {
        if (current.Scrollable != previous.Scrollable)
            RaisePropertyChangedEvent(scrollable, previous.Scrollable, current.Scrollable);
        if (current.Percent != previous.Percent)
            RaisePropertyChangedEvent(percent, previous.Percent, current.Percent);
        if (current.ViewSize != previous.ViewSize)
            RaisePropertyChangedEvent(viewSize, previous.ViewSize, current.ViewSize);
    }

    private readonly record struct ScrollAxis(double Extent, double Viewport, double Offset)
    {
        internal bool Scrollable => Extent > Viewport;
        internal double Percent => Scrollable ? Math.Clamp(100 * Offset / (Extent - Viewport), 0, 100)
            : ScrollPatternIdentifiers.NoScroll;
        internal double ViewSize => Scrollable ? Math.Clamp(100 * Viewport / Extent, 0, 100) : 100;

        internal double ScrollBy(ScrollAmount amount, double lineSize, string parameter)
        {
            var delta = amount switch
            {
                ScrollAmount.SmallDecrement => -lineSize,
                ScrollAmount.SmallIncrement => lineSize,
                ScrollAmount.LargeDecrement => -Viewport,
                ScrollAmount.LargeIncrement => Viewport,
                ScrollAmount.NoAmount => 0,
                _ => throw new ArgumentOutOfRangeException(parameter)
            };
            if (amount != ScrollAmount.NoAmount) CheckScrollable();
            return Offset + delta;
        }

        internal double OffsetForPercent(double percent, string parameter)
        {
            if (percent == ScrollPatternIdentifiers.NoScroll) return Offset;
            if (!double.IsFinite(percent) || percent is < 0 or > 100) throw new ArgumentOutOfRangeException(parameter);
            CheckScrollable();
            return (percent / 100) * (Extent - Viewport);
        }

        private void CheckScrollable()
        {
            if (!Scrollable) throw new InvalidOperationException("The requested axis cannot be scrolled.");
        }
    }
}
