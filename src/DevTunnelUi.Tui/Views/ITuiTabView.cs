using Terminal.Gui.ViewBase;

namespace DevTunnelUi.Tui.Views;

internal interface ITuiTabView
{
    string Tag { get; }
    string TabTitle { get; }
    View RootView { get; }

    Task ActivateAsync(object? parameter = null);
    void Deactivate();
    Task RefreshAsync();
}
