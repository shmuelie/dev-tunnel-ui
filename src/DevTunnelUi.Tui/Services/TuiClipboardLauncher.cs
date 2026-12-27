using System.Diagnostics;
using System.Text;
using DevTunnelUi.Core.Auth;
using DevTunnelUi.ViewModels.Abstractions;

namespace DevTunnelUi.Tui.Services;

internal sealed class TuiClipboardLauncher : IClipboardLauncher
{
    private readonly TuiAppContext appContext;
    private readonly Func<bool> isHeadlessSession;
    private readonly Action<string>? writeOsc52;
    private readonly Action<string>? launchProcess;

    public TuiClipboardLauncher(
        TuiAppContext appContext,
        Func<bool>? isHeadlessSession = null,
        Action<string>? writeOsc52 = null,
        Action<string>? launchProcess = null)
    {
        this.appContext = appContext;
        this.isHeadlessSession = isHeadlessSession ?? HeadlessEnvironmentDetector.IsHeadlessOrSshSession;
        this.writeOsc52 = writeOsc52;
        this.launchProcess = launchProcess;
    }

    public string? LastCopiedText { get; private set; }

    public void CopyText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        LastCopiedText = text;

        // 1. Try Terminal.Gui's OS clipboard integration first.
        try
        {
            if (appContext.ActiveApplication?.Clipboard is { } clipboard
                && clipboard.TrySetClipboardData(text))
            {
                return;
            }
        }
        catch
        {
            // Fall through to OSC 52.
        }

        // 2. Fallback to OSC 52 escape sequence for SSH / modern terminals (Windows Terminal, iTerm2, tmux, kitty, etc.).
        try
        {
            string osc52 = BuildOsc52Sequence(text);
            if (writeOsc52 is not null)
            {
                writeOsc52(osc52);
            }
            else if (!Console.IsOutputRedirected)
            {
                Console.Write(osc52);
            }
        }
        catch
        {
            // Best-effort clipboard copy; ViewModel banners also display the copied string.
        }
    }

    public void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        string trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme is not "https" and not "http" and not "file"))
        {
            return;
        }

        if (isHeadlessSession())
        {
            // In SSH/headless sessions, copy URL instead of failing on a missing desktop browser.
            CopyText(trimmed);
            return;
        }

        if (launchProcess is not null)
        {
            launchProcess(trimmed);
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo(trimmed) { UseShellExecute = true });
            }
            else if (OperatingSystem.IsMacOS())
            {
                ProcessStartInfo psi = new("open") { UseShellExecute = false };
                psi.ArgumentList.Add(trimmed);
                Process.Start(psi);
            }
            else
            {
                ProcessStartInfo psi = new("xdg-open") { UseShellExecute = false };
                psi.ArgumentList.Add(trimmed);
                Process.Start(psi);
            }
        }
        catch
        {
            CopyText(trimmed);
        }
    }

    internal static string BuildOsc52Sequence(string text)
    {
        string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        return $"\x1b]52;c;{b64}\x07";
    }
}
