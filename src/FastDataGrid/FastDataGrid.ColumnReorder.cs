using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace FastDataGrid;

public sealed partial class FastDataGrid
{
    private ColumnHeaderPress? headerPress;
    private DispatcherTimer? columnDragScrollTimer;

    public static readonly DependencyProperty CanUserReorderColumnsProperty = DependencyProperty.Register(
        nameof(CanUserReorderColumns), typeof(bool), typeof(FastDataGrid),
        new FrameworkPropertyMetadata(true, (sender, e) =>
        {
            if (!(bool)e.NewValue) ((FastDataGrid)sender).CancelColumnHeaderPress();
        }));

    public bool CanUserReorderColumns
    {
        get => (bool)GetValue(CanUserReorderColumnsProperty);
        set => SetValue(CanUserReorderColumnsProperty, value);
    }

    private bool TryBeginColumnHeaderPress(Point position)
    {
        if (surface.Hit(position) is not { Row: -1 } header) return false;
        if (!CanUserReorderColumns && (!CanUserSortColumns || !Columns[header.Column].SupportsSorting))
            return false;
        headerPress = new(header.Column, position);
        if (!CaptureMouse() || !IsMouseCaptured) CancelColumnHeaderPress();
        return true;
    }

    private void UpdateColumnHeaderPress(ColumnHeaderPress press, Point position)
    {
        if (!ReferenceEquals(headerPress, press)) return;
        press.HasMoved |= PastDragThreshold(press.Origin, position);
        if (!press.HasMoved || !CanUserReorderColumns) return;
        var slot = IsColumnDropPoint(position) ? Layout.InsertionSlot(position.X + HorizontalOffset) : -1;
        double? indicator = slot >= 0 && MoveIndex(press.Index, slot) != press.Index
            ? Math.Clamp(Layout.Start(slot) - HorizontalOffset, 1, surface.ViewportWidth - 1) : null;
        surface.ShowColumnDropIndicator(indicator);
        if (ColumnDragScrollDirection(position) == 0)
        {
            columnDragScrollTimer?.Stop();
            return;
        }
        columnDragScrollTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(30),
            DispatcherPriority.Input, ScrollDuringColumnDrag, Dispatcher);
        columnDragScrollTimer.Start();
    }

    private Task CompleteColumnHeaderPress(ColumnHeaderPress press, Point position)
    {
        var moved = press.HasMoved || PastDragThreshold(press.Origin, position);
        ClearColumnHeaderPress();
        // The same header press sorts as a click or commits a column move after crossing the drag threshold.
        try
        {
            if (moved)
            {
                if (CanUserReorderColumns && IsColumnDropPoint(position))
                {
                    var target = MoveIndex(press.Index, Layout.InsertionSlot(position.X + HorizontalOffset));
                    if (target != press.Index) Columns.Move(press.Index, target);
                }
            }
            else if (surface.Hit(position) is { Row: -1 } header && header.Column == press.Index)
                return SortHeaderAsync(press.Index);
            return Task.CompletedTask;
        }
        finally
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
        }
    }

    private void ScrollDuringColumnDrag(object? sender, EventArgs e)
    {
        if (headerPress is not { HasMoved: true } press || !IsMouseCaptured ||
            Mouse.LeftButton != MouseButtonState.Pressed)
        {
            CancelColumnHeaderPress();
            columnDragScrollTimer?.Stop();
            return;
        }
        var position = Mouse.GetPosition(surface);
        var direction = ColumnDragScrollDirection(position);
        if (direction != 0) surface.SetHorizontalOffset(HorizontalOffset + 32 * direction);
        UpdateColumnHeaderPress(press, position);
    }

    private int ColumnDragScrollDirection(Point position)
    {
        if (!IsColumnDropPoint(position)) return 0;
        var edge = Math.Min(18, surface.ViewportWidth / 3);
        if (position.X < edge && HorizontalOffset > 0) return -1;
        return position.X > surface.ViewportWidth - edge &&
            HorizontalOffset < Math.Max(0, surface.ExtentWidth - surface.ViewportWidth) ? 1 : 0;
    }

    private bool IsColumnDropPoint(Point position) =>
        surface.ViewportWidth >= 2 && position.X >= 0 && position.X < surface.ViewportWidth &&
        position.Y >= 0 && position.Y < Math.Min(GridSurface.HeaderHeight, surface.ActualHeight);

    private static bool PastDragThreshold(Point origin, Point position) =>
        Math.Abs(position.X - origin.X) >= SystemParameters.MinimumHorizontalDragDistance ||
        Math.Abs(position.Y - origin.Y) >= SystemParameters.MinimumVerticalDragDistance;

    internal static int MoveIndex(int source, int slot) => slot > source ? slot - 1 : slot;

    private void CancelColumnHeaderPress()
    {
        if (headerPress is null) return;
        ClearColumnHeaderPress();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void ClearColumnHeaderPress()
    {
        headerPress = null;
        columnDragScrollTimer?.Stop();
        surface.ShowColumnDropIndicator(null);
    }

    private sealed record ColumnHeaderPress(int Index, Point Origin)
    {
        internal bool HasMoved { get; set; }
    }
}
