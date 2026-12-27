using DevTunnelUi.ViewModels.Abstractions;

namespace DevTunnelUi.Tui.Services;

internal sealed class TuiUiDispatcher(TuiAppContext appContext) : IUiDispatcher
{
    public void TryEnqueue(Action action) => appContext.Invoke(action);
}
