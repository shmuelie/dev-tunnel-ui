using DevTunnelUi.Core.Abstractions;

namespace DevTunnelUi.App.Services;

public sealed class WindowHandleService : IWindowHandleProvider
{
    public nint Handle { get; set; }

    public nint GetWindowHandle() => Handle;
}
