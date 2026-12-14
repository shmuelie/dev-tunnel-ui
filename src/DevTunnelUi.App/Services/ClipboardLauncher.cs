using DevTunnelUi.ViewModels.Abstractions;

namespace DevTunnelUi.App.Services;

public sealed class ClipboardLauncher : IClipboardLauncher
{
    public void CopyText(string? text) => ClipboardHelper.CopyText(text);

    public void OpenUrl(string? url) => ClipboardHelper.OpenUrl(url);
}
