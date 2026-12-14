namespace DevTunnelUi.Core.Abstractions;

/// <summary>
/// Supplies the active native window handle (HWND) so MSAL WAM broker dialogs anchor to the WinUI 3 window.
/// </summary>
public interface IWindowHandleProvider
{
    nint GetWindowHandle();
}

public sealed class NullWindowHandleProvider : IWindowHandleProvider
{
    public nint GetWindowHandle() => nint.Zero;
}
