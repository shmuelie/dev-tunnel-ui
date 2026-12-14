using DevTunnelUi.ViewModels.Abstractions;
using Microsoft.UI.Dispatching;

namespace DevTunnelUi.App.Services;

public sealed class WinUiDispatcher : IUiDispatcher
{
    public DispatcherQueue? Queue { get; set; }

    public void TryEnqueue(Action action)
    {
        if (Queue is null)
        {
            action();
            return;
        }

        if (Queue.HasThreadAccess)
        {
            action();
            return;
        }

        Queue.TryEnqueue(() => action());
    }
}
