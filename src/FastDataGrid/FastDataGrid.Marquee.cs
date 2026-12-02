using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace FastDataGrid;

public sealed partial class FastDataGrid
{
    private MarqueeDrag? marquee;
    private DispatcherTimer? marqueeScrollTimer;

    public static readonly DependencyProperty CanUserMarqueeSelectProperty = DependencyProperty.Register(
        nameof(CanUserMarqueeSelect), typeof(bool), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(false, (sender, e) =>
        {
            if (!(bool)e.NewValue) ((FastDataGrid)sender).CancelMarquee();
        }));

    public bool CanUserMarqueeSelect
    {
        get => (bool)GetValue(CanUserMarqueeSelectProperty);
        set => SetValue(CanUserMarqueeSelectProperty, value);
    }

    internal bool IsMarqueeStart(Point position, int row)
    {
        if (!CanUserMarqueeSelect || !IsEnabled || SelectionMode != DataGridSelectionMode.Extended ||
            !surface.IsBodyPoint(position)) return false;
        var column = Layout.Hit(position.X + HorizontalOffset);
        return row < 0 || column < 0 || Columns[column].CanStartMarqueeSelection;
    }

    private bool TryBeginMarquee(Point position, int row, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0 || !IsMarqueeStart(position, row))
            return false;
        var revision = Revision;
        var version = selectionVersion;
        Focus();
        if (Revision != revision || selectionVersion != version || !IsMarqueeStart(position, row)) return true;
        var clickRow = Layout.Hit(position.X + HorizontalOffset) >= 0 ? row : -1;
        var drag = new MarqueeDrag(position, MarqueeContentPoint(position), clickRow, modifiers);
        marquee = drag;
        var captured = CaptureMouse();
        if (!ReferenceEquals(marquee, drag) || (captured && IsMouseCaptured)) return true;
        CancelMarquee();
        return false;
    }

    // Anchor the drag in content coordinates so autoscroll extends the range from the original rows.
    private Point MarqueeContentPoint(Point position) => new(
        Math.Clamp(position.X, 0, surface.ViewportWidth) + HorizontalOffset,
        Math.Clamp(position.Y - GridSurface.HeaderHeight, 0, surface.ViewportHeight) + VerticalOffset);

    private void UpdateMarquee(MarqueeDrag drag, Point position)
    {
        if (!ReferenceEquals(marquee, drag)) return;
        drag.HasMoved |= PastDragThreshold(drag.Origin, position);
        if (!drag.HasMoved) return;

        var bounds = MarqueeBounds(drag, position);
        var rows = GetMarqueeRows(RowCount, RowHeight, bounds.Top, bounds.Bottom);
        bounds.Offset(-HorizontalOffset, GridSurface.HeaderHeight - VerticalOffset);
        // Preview through the drawing layer and publish the selection once on mouse-up.
        surface.ShowMarquee(bounds, rows, drag.Append);
        if (MarqueeScrollDirection(position) == 0)
        {
            marqueeScrollTimer?.Stop();
            return;
        }
        marqueeScrollTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(30),
            DispatcherPriority.Input, ScrollDuringMarquee, Dispatcher);
        marqueeScrollTimer.Start();
    }

    private Rect MarqueeBounds(MarqueeDrag drag, Point position) => new(drag.ContentOrigin, MarqueeContentPoint(position));

    internal static IndexRange GetMarqueeRows(int count, double rowHeight, double top, double bottom)
    {
        if (bottom > top) return IndexRange.Rows(count, top, bottom - top, rowHeight);
        var row = (int)Math.Min(count, Math.Floor(top / rowHeight));
        return new(row, row < count ? row + 1 : row);
    }

    private void OnMarqueeMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (marquee is not { } drag) return;
        e.Handled = true;
        var position = e.GetPosition(surface);
        var revision = Revision;
        var version = selectionVersion;
        CancelMarquee();
        // Releasing capture can call application handlers that change the view or selection before commit.
        if (Revision != revision || selectionVersion != version || !IsEnabled ||
            !CanUserMarqueeSelect || SelectionMode != DataGridSelectionMode.Extended) return;
        if (drag.HasMoved || PastDragThreshold(drag.Origin, position))
        {
            var bounds = MarqueeBounds(drag, position);
            ApplyMarqueeSelection(GetMarqueeRows(RowCount, RowHeight, bounds.Top, bounds.Bottom),
                drag.Append, MarqueeContentPoint(position).Y < drag.ContentOrigin.Y);
        }
        else if (drag.ClickRow >= 0)
        {
            SelectRowByInput(drag.ClickRow, drag.Modifiers);
        }
        else if (drag.Modifiers == ModifierKeys.None)
        {
            ClearSelection();
        }
    }

    internal void ApplyMarqueeSelection(IndexRange range, bool append, bool towardsStart)
    {
        var previous = selection.Count;
        var hasRows = range.Start < range.End;
        if (!hasRows && append) return;
        var changed = rowOrder is { } order && hasRows && range.End - range.Start != RowCount
            ? selection.ApplyMappedRanges(order.SourceRanges(range), append)
            : append ? selection.Add(range) : selection.Replace(range);
        currentIndex = anchorIndex = hasRows ? SourceIndex(towardsStart ? range.Start : range.End - 1) : -1;
        PublishSelection(previous, changed, currentIndex);
    }

    private void ScrollDuringMarquee(object? sender, EventArgs e)
    {
        if (marquee is not { } drag || !IsMouseCaptured || Mouse.LeftButton != MouseButtonState.Pressed)
        {
            CancelMarquee();
            return;
        }
        var position = Mouse.GetPosition(surface);
        ScrollMarqueeAt(position);
        UpdateMarquee(drag, position);
    }

    internal void ScrollMarqueeAt(Point position)
    {
        var direction = MarqueeScrollDirection(position);
        if (direction != 0) surface.SetVerticalOffset(VerticalOffset + RowHeight * direction);
    }

    private int MarqueeScrollDirection(Point position)
    {
        if (surface.ViewportHeight <= 0) return 0;
        var margin = Math.Min(18, surface.ViewportHeight / 3);
        if (position.Y < GridSurface.HeaderHeight + margin && VerticalOffset > 0) return -1;
        var bottom = GridSurface.HeaderHeight + surface.ViewportHeight;
        return position.Y >= bottom - margin &&
            VerticalOffset < Math.Max(0, surface.ExtentHeight - surface.ViewportHeight) ? 1 : 0;
    }

    private void CancelMarquee()
    {
        if (marquee is null) return;
        marquee = null;
        marqueeScrollTimer?.Stop();
        surface.ClearMarquee();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private sealed record MarqueeDrag(Point Origin, Point ContentOrigin, int ClickRow, ModifierKeys Modifiers)
    {
        internal bool HasMoved { get; set; }
        internal bool Append => (Modifiers & ModifierKeys.Control) != 0;
    }
}
