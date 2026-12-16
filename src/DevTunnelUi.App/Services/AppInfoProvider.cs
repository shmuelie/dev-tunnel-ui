using System.Reflection;
using DevTunnelUi.ViewModels.Abstractions;
using Windows.ApplicationModel;

namespace DevTunnelUi.App.Services;

public sealed class AppInfoProvider : IAppInfoProvider
{
    public string AppVersion { get; } = ResolveAppVersion();

    public string? ThirdPartyNoticesFilePath
    {
        get
        {
            string candidate = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt");
            return File.Exists(candidate) ? candidate : null;
        }
    }

    private static string ResolveAppVersion()
    {
        try
        {
            PackageVersion v = Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
        }
        catch
        {
            Assembly? entry = Assembly.GetEntryAssembly() ?? typeof(AppInfoProvider).Assembly;
            string? info = entry.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plusIdx = info.IndexOf('+');
                return plusIdx > 0 ? info[..plusIdx] : info;
            }

            return entry.GetName().Version?.ToString() ?? "0.1.0.0";
        }
    }
}
