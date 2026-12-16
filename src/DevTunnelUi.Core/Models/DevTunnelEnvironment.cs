using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.Core.Models;

public enum DevTunnelEnvironment
{
    Production,
    Staging,
    Development,
}

public static class DevTunnelEnvironmentExtensions
{
    public static string ToCliName(this DevTunnelEnvironment environment) => environment switch
    {
        DevTunnelEnvironment.Production => "prod",
        DevTunnelEnvironment.Staging => "ppe",
        DevTunnelEnvironment.Development => "dev",
        _ => "prod",
    };

    public static string ToDisplayName(this DevTunnelEnvironment environment) => environment switch
    {
        DevTunnelEnvironment.Production => "Production",
        DevTunnelEnvironment.Staging => "Staging (PPE)",
        DevTunnelEnvironment.Development => "Development",
        _ => "Production",
    };

    public static TunnelServiceProperties GetServiceProperties(this DevTunnelEnvironment environment) => environment switch
    {
        DevTunnelEnvironment.Staging => TunnelServiceProperties.Staging,
        DevTunnelEnvironment.Development => TunnelServiceProperties.Development,
        _ => TunnelServiceProperties.Production,
    };

    public static string[] GetEntraScopes(this DevTunnelEnvironment environment)
    {
        string serviceAppId = Environment.GetEnvironmentVariable("DEVTUNNELS_SERVICE_APPID")
            ?? environment.GetServiceProperties().ServiceAppId;

        if (environment == DevTunnelEnvironment.Development)
        {
            string appIdUri = Environment.GetEnvironmentVariable("DEVTUNNELS_SERVICE_APP_ID_URI")
                ?? $"https://tunnelstest.onmicrosoft.com/{serviceAppId}";
            return [$"{appIdUri.TrimEnd('/')}/access_as_user"];
        }

        return [$"{serviceAppId}/.default"];
    }
}

public static class DevTunnelEnvironmentPolicy
{
    public const string AllowNonProductionEnvVar = "DEVTUNNELUI_ALLOW_NONPROD_ENVIRONMENTS";

    public static bool AreNonProductionEnvironmentsEnabled(Func<string, string?>? getEnvironmentVariable = null)
    {
        Func<string, string?> lookup = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        string? raw = lookup(AllowNonProductionEnvVar);
        if (!string.IsNullOrWhiteSpace(raw))
        {
            return IsTruthy(raw);
        }

#if DEBUG
        return true;
#else
        return false;
#endif
    }

    public static IReadOnlyList<DevTunnelEnvironment> GetAvailableEnvironments(bool allowNonProduction) =>
        allowNonProduction
            ? [DevTunnelEnvironment.Production, DevTunnelEnvironment.Staging, DevTunnelEnvironment.Development]
            : [DevTunnelEnvironment.Production];

    public static DevTunnelEnvironment Normalize(DevTunnelEnvironment requested, bool allowNonProduction) =>
        allowNonProduction ? requested : DevTunnelEnvironment.Production;

    private static bool IsTruthy(string value)
    {
        string trimmed = value.Trim();
        return string.Equals(trimmed, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase);
    }
}
