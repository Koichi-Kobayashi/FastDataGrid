using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Provider;
using System.Windows.Threading;

namespace FastDataGrid;

internal sealed partial class FastDataGridAutomationPeer
{
    private static readonly object TrackedPeer = new();
    // Track peers weakly so unload can disconnect any still held by a client after leaving the viewport.
    private ConditionalWeakTable<GridPartPeer, object>? attachedParts;
    private bool detached;

    private void Track(GridPartPeer peer) => (attachedParts ??= new()).Add(peer, TrackedPeer);

    internal void Attach()
    {
        if (!detached) return;
        detached = false;
        ResetChildrenCache();
    }

    internal void Detach()
    {
        if (detached) return;
        detached = true;
        var oldParts = attachedParts;
        attachedParts = null;
        placeholder?.Expire();
        placeholder = null;
        parts.Clear();
        headerGroup = null;
        ResetChildrenCache();

        if (oldParts is null && GetParent() is null) return;
        // Windows UIA can call back into the dispatcher during disconnect. Run after the unload event.
        Dispatcher.InvokeAsync(() =>
        {
            if (oldParts is not null)
                foreach (var (peer, _) in oldParts)
                    if (peer.GetParent() is not null && ProviderFromPeer(peer) is { } provider)
                        UiaDisconnectProvider(provider);
            // The framework reuses the root peer if the control has already loaded again.
            if (detached && GetParent() is not null && ProviderFromPeer(this) is { } root)
                UiaDisconnectProvider(root);
        }, DispatcherPriority.Background);
    }

    private void CheckAttached()
    {
        if (detached) throw new ElementNotAvailableException();
    }

    [DllImport("UIAutomationCore.dll", ExactSpelling = true)]
    private static extern int UiaDisconnectProvider(
        [MarshalAs(UnmanagedType.Interface)] IRawElementProviderSimple provider);
}
