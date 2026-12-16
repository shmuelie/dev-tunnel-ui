using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Settings;

namespace DevTunnelUi.ViewModels.Messages;

public enum BannerSeverity
{
    Informational,
    Success,
    Warning,
    Error,
}

public sealed record BannerMessage(
    string Title,
    string Message,
    BannerSeverity Severity = BannerSeverity.Informational,
    bool ShowAccountAction = false);

public sealed record NavigateMessage(string PageTag, object? Parameter = null);

public sealed record AccountSessionChangedMessage(bool IsSignedIn, DevTunnelEnvironment Environment);

public sealed record SettingsChangedMessage(AppSettings Settings);

public sealed record NetworkReconnectedMessage(string ConnectionType);

