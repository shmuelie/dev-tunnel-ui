namespace DevTunnelUi.ViewModels.Abstractions;

public interface IUiDispatcher
{
    void TryEnqueue(Action action);
}

public sealed class ImmediateUiDispatcher : IUiDispatcher
{
    public void TryEnqueue(Action action) => action();
}
