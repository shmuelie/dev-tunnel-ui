using System.Runtime.InteropServices;

namespace DevTunnelUi.Core.Auth;

/// <summary>
/// Detects SSH and headless terminal environments where launching a local desktop browser is
/// unavailable or undesirable, so interactive sign-in defaults to device-code flow.
/// </summary>
public static class HeadlessEnvironmentDetector
{
    public static bool IsHeadlessOrSshSession() =>
        IsHeadlessOrSshSession(Environment.GetEnvironmentVariable, GetCurrentPlatform());

    internal static bool IsHeadlessOrSshSession(
        Func<string, string?> getEnvironmentVariable,
        OSPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);

        if (!string.IsNullOrWhiteSpace(getEnvironmentVariable("SSH_CONNECTION"))
            || !string.IsNullOrWhiteSpace(getEnvironmentVariable("SSH_CLIENT"))
            || !string.IsNullOrWhiteSpace(getEnvironmentVariable("SSH_TTY")))
        {
            return true;
        }

        if (platform == OSPlatform.Linux)
        {
            bool hasX11 = !string.IsNullOrWhiteSpace(getEnvironmentVariable("DISPLAY"));
            bool hasWayland = !string.IsNullOrWhiteSpace(getEnvironmentVariable("WAYLAND_DISPLAY"));
            if (!hasX11 && !hasWayland)
            {
                return true;
            }
        }

        return false;
    }

    internal static OSPlatform GetCurrentPlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            return OSPlatform.Windows;
        }

        if (OperatingSystem.IsMacOS())
        {
            return OSPlatform.OSX;
        }

        return OSPlatform.Linux;
    }
}
