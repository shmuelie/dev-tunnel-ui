using System.Runtime.InteropServices;
using DevTunnelUi.Core.Models;

namespace DevTunnelUi.Core.Auth;

public sealed class TokenCachePathResolver
{
    private readonly string? customRootDirectory;
    private readonly OSPlatform platform;
    private readonly Func<string, string?> getEnvironmentVariable;
    private readonly Func<Environment.SpecialFolder, string> getFolderPath;

    public TokenCachePathResolver(string? customRootDirectory = null)
        : this(
            customRootDirectory,
            HeadlessEnvironmentDetector.GetCurrentPlatform(),
            Environment.GetEnvironmentVariable,
            Environment.GetFolderPath)
    {
    }

    internal TokenCachePathResolver(
        string? customRootDirectory,
        OSPlatform platform,
        Func<string, string?> getEnvironmentVariable,
        Func<Environment.SpecialFolder, string> getFolderPath)
    {
        this.customRootDirectory = customRootDirectory;
        this.platform = platform;
        this.getEnvironmentVariable = getEnvironmentVariable;
        this.getFolderPath = getFolderPath;
    }

    /// <summary>
    /// Resolves the directory containing token cache files. When sharing with devtunnel CLI on Windows,
    /// derives the path from UserProfile so MSIX AppData virtualization does not isolate writes.
    /// On macOS and Linux, uses standard Application Support / XDG data directories.
    /// </summary>
    public string GetCacheDirectory(bool shareCliTokenCache)
    {
        if (!string.IsNullOrWhiteSpace(customRootDirectory))
        {
            return customRootDirectory;
        }

        if (platform == OSPlatform.Windows)
        {
            if (shareCliTokenCache)
            {
                string userProfile = getFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(userProfile))
                {
                    return Path.Combine(userProfile, "AppData", "Local", "DevTunnels");
                }

                return Path.Combine(
                    getFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DevTunnels");
            }

            return Path.Combine(
                getFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DevTunnelUi",
                "tokens");
        }

        string unixDataRoot = GetUnixDataRoot();
        return shareCliTokenCache
            ? Path.Combine(unixDataRoot, "DevTunnels")
            : Path.Combine(unixDataRoot, "DevTunnelUi", "tokens");
    }

    /// <summary>
    /// Returns the exact MSAL cache filename compatible with devtunnel CLI.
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
        string extension = platform == OSPlatform.Windows ? "dpapi" : "token";
        return Path.Combine(dir, $"devtunnelui-github-{environment.ToCliName()}.{extension}");
    }

    private string GetUnixDataRoot()
    {
        if (platform == OSPlatform.OSX)
        {
            string? home = getEnvironmentVariable("HOME");
            if (string.IsNullOrWhiteSpace(home))
            {
                home = getFolderPath(Environment.SpecialFolder.UserProfile);
            }

            if (!string.IsNullOrWhiteSpace(home))
            {
                return Path.Combine(home, "Library", "Application Support");
            }
        }
        else
        {
            string? xdgDataHome = getEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(xdgDataHome))
            {
                return xdgDataHome.Trim();
            }

            string? home = getEnvironmentVariable("HOME");
            if (string.IsNullOrWhiteSpace(home))
            {
                home = getFolderPath(Environment.SpecialFolder.UserProfile);
            }

            if (!string.IsNullOrWhiteSpace(home))
            {
                return Path.Combine(home, ".local", "share");
            }
        }

        return getFolderPath(Environment.SpecialFolder.LocalApplicationData);
    }
}
