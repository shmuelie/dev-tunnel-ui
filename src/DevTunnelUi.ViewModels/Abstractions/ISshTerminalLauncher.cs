namespace DevTunnelUi.ViewModels.Abstractions;

public interface ISshTerminalLauncher
{
    void LaunchSshWithProxyCommand(string proxyCommand, string destination);
    void LaunchSshHost(string hostAlias);
}
