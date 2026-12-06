using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace FastDataGrid;

public sealed class FastDataGridSortFailedEventArgs(FastDataGridColumn column, Exception error) : EventArgs
{
    public FastDataGridColumn Column { get; } = column;
    public Exception Error { get; } = error;
}

internal readonly record struct SortTimings(double SnapshotMilliseconds, double OrderMilliseconds,
    double CollationMilliseconds, int CollationKeyBytes);

public sealed class FastDataGridSortingEventArgs(FastDataGridColumn column, ListSortDirection direction) : EventArgs
{
    public FastDataGridColumn Column { get; } = column;
    public ListSortDirection Direction { get; } = direction;
    public bool Handled { get; set; }
}

public sealed partial class FastDataGrid
{
    private RowOrder? rowOrder;
    private CancellationTokenSource? sortRequest;
    private FastDataGridColumn? pendingColumn;
    private ListSortDirection pendingDirection;

    public static readonly DependencyProperty CanUserSortColumnsProperty = DependencyProperty.Register(
        nameof(CanUserSortColumns), typeof(bool), typeof(FastDataGrid), new FrameworkPropertyMetadata(true));
    private static readonly DependencyPropertyKey IsSortingPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsSorting), typeof(bool), typeof(FastDataGrid), new FrameworkPropertyMetadata(false));
    public static readonly DependencyProperty IsSortingProperty = IsSortingPropertyKey.DependencyProperty;

    public bool CanUserSortColumns { get => (bool)GetValue(CanUserSortColumnsProperty); set => SetValue(CanUserSortColumnsProperty, value); }
    public bool IsSorting => (bool)GetValue(IsSortingProperty);
    public FastDataGridColumn? SortColumn { get; private set; }
    public ListSortDirection? SortDirection { get; private set; }
    public event EventHandler<FastDataGridSortFailedEventArgs>? SortFailed;
    public event EventHandler<FastDataGridSortingEventArgs>? Sorting;
    public FastDataGridColumn? SortIndicatorColumn { get; private set; }
    public ListSortDirection? SortIndicatorDirection { get; private set; }

    /// <summary>データソース側で管理しているソートの矢印を表示します。</summary>
    public void SetSortIndicator(FastDataGridColumn? column, ListSortDirection? direction)
    {
        VerifyAccess();
        if (column is not null && !Columns.Contains(column))
            throw new ArgumentException("Choose a column from this grid.", nameof(column));
        if (column is null ? direction is not null :
            direction is not (ListSortDirection.Ascending or ListSortDirection.Descending))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (ReferenceEquals(SortIndicatorColumn, column) && SortIndicatorDirection == direction) return;
        SortIndicatorColumn = column;
        SortIndicatorDirection = direction;
        surface.HeaderAppearanceChanged();
    }

    internal ListSortDirection? HeaderSortDirection(FastDataGridColumn column) =>
        SortIndicatorColumn is not null
            ? ReferenceEquals(SortIndicatorColumn, column) ? SortIndicatorDirection : null
            : ReferenceEquals(SortColumn, column) ? SortDirection : null;

    internal int SourceIndex(int view) => view < 0 ? -1 : rowOrder?.SourceAt(view) ?? view;
    internal int ViewIndex(int source) => source < 0 ? -1 : rowOrder?.ViewOf(source) ?? source;

    public Task<bool> SortAsync(FastDataGridColumn column, ListSortDirection direction,
        CancellationToken cancellationToken = default) =>
        SortCoreAsync(column, direction, cancellationToken);

    internal async Task<bool> SortCoreAsync(FastDataGridColumn column, ListSortDirection direction,
        CancellationToken cancellationToken, bool useCollationKeys = true, Action<SortTimings>? reportTimings = null,
        bool useCachedPropertyGetter = true, bool useTypedSortKeys = true)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(column);
        if (!Columns.Contains(column) || !column.SupportsSorting)
            throw new ArgumentException("Choose a sortable column from this grid.", nameof(column));
        if (direction is not (ListSortDirection.Ascending or ListSortDirection.Descending))
            throw new ArgumentOutOfRangeException(nameof(direction));
        // A grouped source owns the order within each group. Its Sorting handler can request that order.
        if (RowGroups is not null) return false;
        if (cancellationToken.IsCancellationRequested) return false;

        sortRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        sortRequest = request;
        pendingColumn = column;
        pendingDirection = direction;
        SetValue(IsSortingPropertyKey, true);
        var token = request.Token;
        try
        {
            // Read models and invoke application callbacks only on the dispatcher. Workers receive copied keys.
            var snapshotStart = Stopwatch.GetTimestamp();
            await Dispatcher.Yield(DispatcherPriority.Background);
            token.ThrowIfCancellationRequested();
            var count = RowCount;
            var culture = Culture;
            var keys = count > 0 && useCachedPropertyGetter && useTypedSortKeys
                ? column.TryCreateTypedSortKeys(IndexedItems.GetSealedRowType(ItemsSource), count) : null;
            keys ??= new ObjectSortKeySnapshot(count,
                useCachedPropertyGetter ? column.CreateSortKeyReader() : column.ReadSortKey, culture, useCollationKeys);
            var slice = Stopwatch.GetTimestamp();
            for (var row = 0; row < count; row++)
            {
                token.ThrowIfCancellationRequested();
                keys.Read(row, items[row]);
                // ソートキーの取得中も入力を処理できるよう、作業を分割してその合間に UI スレッドの制御を戻す。
                if ((row & 127) == 127 && Stopwatch.GetElapsedTime(slice).TotalMilliseconds >= 4)
                {
                    await Dispatcher.Yield(DispatcherPriority.Background);
                    slice = Stopwatch.GetTimestamp();
                }
            }

            var snapshotMs = Stopwatch.GetElapsedTime(snapshotStart).TotalMilliseconds;
            var orderStart = Stopwatch.GetTimestamp();
            var previousOrder = useCollationKeys && ReferenceEquals(SortColumn, column) ? rowOrder : null;
            var previousDirection = SortDirection.GetValueOrDefault();
            var order = count == 0 ? null :
                await Task.Run(() => keys.Order(previousOrder, previousDirection, direction, token), token);
            var orderMs = Stopwatch.GetElapsedTime(orderStart).TotalMilliseconds;
            // ワーカーの実行中に新しいソート要求やデータソースの変更があると、この結果は無効になる。
            if (token.IsCancellationRequested || sortRequest != request) return false;
            ApplyRowOrder(order, column, direction);
            reportTimings?.Invoke(new(snapshotMs, orderMs, order?.CollationMilliseconds ?? 0, order?.CollationKeyBytes ?? 0));
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        finally
        {
            if (sortRequest == request)
            {
                sortRequest = null;
                pendingColumn = null;
                SetValue(IsSortingPropertyKey, false);
            }
        }
    }

    public void ClearSort()
    {
        VerifyAccess();
        CancelPendingSort();
        if (SortColumn is not null) ApplyRowOrder(null, null, null);
    }

    internal async Task<bool> SortHeaderAsync(int viewColumn)
    {
        var column = Columns[viewColumn];
        if (!CanUserSortColumns || !column.SupportsSorting) return false;
        var previous = ReferenceEquals(pendingColumn, column) ? pendingDirection :
            HeaderSortDirection(column);
        var direction = previous == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        try
        {
            if (Sorting is { } handler)
            {
                var request = new FastDataGridSortingEventArgs(column, direction);
                handler(this, request);
                if (request.Handled) return true;
            }
            return await SortAsync(column, direction);
        }
        catch (Exception error)
        {
            SortFailed?.Invoke(this, new FastDataGridSortFailedEventArgs(column, error));
            return false;
        }
    }

    private void ApplyRowOrder(RowOrder? order, FastDataGridColumn? column, ListSortDirection? direction)
    {
        var visible = surface.VisibleRows;
        var oldFocus = ViewIndex(currentIndex);
        var revealFocus = oldFocus >= 0 && (IsKeyboardFocused || oldFocus >= visible.Start && oldFocus < visible.End);
        rowOrder = order;
        SortColumn = column;
        SortDirection = direction;
        selectionVersion++;
        InvalidateIdentity();
        if (revealFocus) ScrollIntoView(ViewIndex(currentIndex));
        else ScrollToOffsets(double.NaN, 0);
        surface.RequestDraw();
        PublishSelection(selection.Count, false, primaryIndex);
    }

    private void CancelPendingSort()
    {
        if (sortRequest is not { } request) return;
        request.Cancel();
        sortRequest = null;
        pendingColumn = null;
        SetValue(IsSortingPropertyKey, false);
    }

    private void ResetSortForSource()
    {
        CancelPendingSort();
        rowOrder = null;
        SortColumn = null;
        SortDirection = null;
    }

    private void CheckSortColumns()
    {
        if (pendingColumn is { } pending && !Columns.Contains(pending)) CancelPendingSort();
        if (SortColumn is { } sorted && !Columns.Contains(sorted)) ApplyRowOrder(null, null, null);
        if (SortIndicatorColumn is { } indicator && !Columns.Contains(indicator))
        {
            SortIndicatorColumn = null;
            SortIndicatorDirection = null;
        }
    }

    private void InvalidateSortKey(FastDataGridColumn column)
    {
        if (ReferenceEquals(pendingColumn, column)) CancelPendingSort();
        if (ReferenceEquals(SortColumn, column)) ApplyRowOrder(null, null, null);
    }

}
