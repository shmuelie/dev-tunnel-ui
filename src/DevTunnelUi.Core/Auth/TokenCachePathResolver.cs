using DevTunnelUi.Core.Models;

namespace DevTunnelUi.Core.Auth;

public sealed class TokenCachePathResolver
{
    private readonly string? customRootDirectory;

    public TokenCachePathResolver(string? customRootDirectory = null)
    {
        this.customRootDirectory = customRootDirectory;
    }

    /// <summary>
    /// Resolves the directory containing token cache files. When sharing with devtunnel.exe CLI,
    /// derives the path from UserProfile so MSIX AppData virtualization does not isolate writes.
    /// </summary>
    public string GetCacheDirectory(bool shareCliTokenCache)
    {
        if (!string.IsNullOrWhiteSpace(customRootDirectory))
        {
            return customRootDirectory;
        }

        if (shareCliTokenCache)
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                return Path.Combine(userProfile, "AppData", "Local", "DevTunnels");
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DevTunnels");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DevTunnelUi",
            "tokens");
    }

    /// <summary>
    /// Returns the exact MSAL DPAPI cache filename compatible with devtunnel.exe.
    /// </summary>
    public string GetMsalCacheFileName(DevTunnelEnvironment environment, string providerName)
    {
        string normalizedProvider = providerName.ToLowerInvariant();
        if (environment == DevTunnelEnvironment.Production)
        {
            return $"devtunnels-tokens-{normalizedProvider}";
        }

        return $"devtunnels-tokens-{environment.ToCliName()}-{normalizedProvider}";
    }

    public string GetMsalCacheFilePath(DevTunnelEnvironment environment, string providerName, bool shareCliTokenCache) =>
        Path.Combine(GetCacheDirectory(shareCliTokenCache), GetMsalCacheFileName(environment, providerName));

    public string GetGitHubTokenFilePath(DevTunnelEnvironment environment)
    {
        string dir = GetCacheDirectory(shareCliTokenCache: false);
        return Path.Combine(dir, $"devtunnelui-github-{environment.ToCliName()}.dpapi");
    }
}
