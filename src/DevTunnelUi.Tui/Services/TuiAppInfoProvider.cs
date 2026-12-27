using System.Reflection;
using DevTunnelUi.ViewModels.Abstractions;

namespace DevTunnelUi.Tui.Services;

internal sealed class TuiAppInfoProvider : IAppInfoProvider
{
    public TuiAppInfoProvider()
    {
        AppVersion = typeof(TuiAppInfoProvider).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion?.Split('+')[0]
            ?? typeof(TuiAppInfoProvider).Assembly.GetName().Version?.ToString()
            ?? "1.0.0";

        string noticesCandidate = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt");
        ThirdPartyNoticesFilePath = File.Exists(noticesCandidate) ? noticesCandidate : null;
    }

    public string AppVersion { get; }
    public string? ThirdPartyNoticesFilePath { get; }
    public string AboutDescription => "Cross-platform Terminal UI companion built directly on the official Microsoft.DevTunnels .NET SDK.";
    public string IdleSessionBadgeText => "Idle";
}
