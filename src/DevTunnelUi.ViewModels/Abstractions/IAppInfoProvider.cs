namespace DevTunnelUi.ViewModels.Abstractions;

public interface IAppInfoProvider
{
    string AppVersion { get; }
    string? ThirdPartyNoticesFilePath { get; }
}
