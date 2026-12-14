namespace DevTunnelUi.ViewModels.Messages;

public enum BannerSeverity
{
    Informational,
    Success,
    Warning,
    Error,
}

public sealed record BannerMessage(string Title, string Message, BannerSeverity Severity = BannerSeverity.Informational);

public sealed record NavigateMessage(string PageTag);
