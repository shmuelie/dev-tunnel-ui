using DevTunnelUi.ViewModels.Abstractions;
using Windows.ApplicationModel;

namespace DevTunnelUi.App.Services;

public sealed class StartupTaskService : IStartupTaskService
{
    private const string TaskId = "DevTunnelUiStartup";

    public async Task<StartupTaskStatusInfo> GetStatusAsync()
    {
        try
        {
            StartupTask task = await StartupTask.GetAsync(TaskId);
            return ToInfo(task.State);
        }
        catch
        {
            return new StartupTaskStatusInfo(
                IsSupported: false,
                IsEnabled: false,
                StatusText: "Available when installed as an MSIX package");
        }
    }

    public async Task<StartupTaskStatusInfo> SetEnabledAsync(bool enable)
    {
        try
        {
            StartupTask task = await StartupTask.GetAsync(TaskId);
            if (enable)
            {
                StartupTaskState state = await task.RequestEnableAsync();
                return ToInfo(state);
            }

            task.Disable();
            return ToInfo(task.State);
        }
        catch
        {
            return new StartupTaskStatusInfo(
                IsSupported: false,
                IsEnabled: false,
                StatusText: "Available when installed as an MSIX package");
        }
    }

    private static StartupTaskStatusInfo ToInfo(StartupTaskState state) => state switch
    {
        StartupTaskState.Enabled => new(true, true, "Enabled"),
        StartupTaskState.EnabledByPolicy => new(true, true, "Enabled by group policy"),
        StartupTaskState.Disabled => new(true, false, "Disabled"),
        StartupTaskState.DisabledByUser => new(true, false, "Disabled in Windows Startup Apps settings"),
        StartupTaskState.DisabledByPolicy => new(true, false, "Disabled by group policy"),
        _ => new(true, false, state.ToString()),
    };
}
