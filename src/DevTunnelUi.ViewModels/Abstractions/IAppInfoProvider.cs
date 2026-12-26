namespace DevTunnelUi.ViewModels.Abstractions;

public interface IAppInfoProvider
{
    string AppVersion { get; }
    string? ThirdPartyNoticesFilePath { get; }
    string AboutDescription => "Native WinUI 3 companion built directly on the official Microsoft.DevTunnels .NET SDK.";
    string IdleSessionBadgeText => "Idle — ready in tray";
}
