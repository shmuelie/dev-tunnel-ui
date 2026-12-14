namespace DevTunnelUi.ViewModels.Abstractions;

public interface IClipboardLauncher
{
    void CopyText(string? text);
    void OpenUrl(string? url);
}
