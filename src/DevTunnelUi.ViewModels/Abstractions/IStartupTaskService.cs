namespace DevTunnelUi.ViewModels.Abstractions;

public sealed record StartupTaskStatusInfo(
    bool IsSupported,
    bool IsEnabled,
    string StatusText);

public interface IStartupTaskService
{
    Task<StartupTaskStatusInfo> GetStatusAsync();
    Task<StartupTaskStatusInfo> SetEnabledAsync(bool enable);
}
