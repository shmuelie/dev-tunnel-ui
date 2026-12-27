using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Shmuelie.Dsc.Hosting;

namespace DevTunnelUi.Dsc.Storage;

internal static class SettingsFilePatcher
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonWriterOptions IndentedWriterOptions = new() { Indented = true };

    public static string GetDefaultSettingsPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DevTunnelUi",
            "settings.json");

    public static string ResolveSettingsPath(string? configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return GetDefaultSettingsPath();
        }

        if (configuredPath.IndexOf('\0') >= 0)
        {
            throw new DscResourceInputException("Property 'configPath' contains an invalid NUL character.");
        }

        try
        {
            return Path.GetFullPath(configuredPath.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new DscResourceInputException($"Property 'configPath' is not a valid path: {ex.Message}", ex);
        }
    }

    public static bool IsDefaultSettingsPath(string? configuredPath) =>
        string.IsNullOrWhiteSpace(configuredPath)
        || string.Equals(
            Path.GetFullPath(configuredPath.Trim()),
            Path.GetFullPath(GetDefaultSettingsPath()),
            StringComparison.OrdinalIgnoreCase);

    public static JsonObject ReadRootObject(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new JsonObject();
        }

        string text = File.ReadAllText(filePath, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new JsonObject();
        }

        JsonNode? parsed = JsonNode.Parse(text);
        return parsed as JsonObject ?? new JsonObject();
    }

    public static void PatchAtomic(string filePath, Action<JsonObject> mutate)
    {
        string fullPath = Path.GetFullPath(filePath);
        string mutexName = BuildMutexName(fullPath);

        using Mutex mutex = new(initiallyOwned: false, name: mutexName);
        bool acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(15));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                throw new TimeoutException($"Timed out acquiring lock for '{fullPath}'.");
            }

            JsonObject root = ReadRootObject(fullPath);
            mutate(root);

            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = SerializeObject(root);
            WriteFileAtomic(fullPath, json);
        }
        finally
        {
            if (acquired)
            {
                mutex.ReleaseMutex();
            }
        }
    }

    public static void WriteTextAtomic(string filePath, string content)
    {
        string fullPath = Path.GetFullPath(filePath);
        string mutexName = BuildMutexName(fullPath);

        using Mutex mutex = new(initiallyOwned: false, name: mutexName);
        bool acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(15));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                throw new TimeoutException($"Timed out acquiring lock for '{fullPath}'.");
            }

            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            WriteFileAtomic(fullPath, content);
        }
        finally
        {
            if (acquired)
            {
                mutex.ReleaseMutex();
            }
        }
    }

    private static string SerializeObject(JsonObject root)
    {
        using MemoryStream ms = new();
        using (Utf8JsonWriter writer = new(ms, IndentedWriterOptions))
        {
            root.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(ms.ToArray()) + Environment.NewLine;
    }

    private static void WriteFileAtomic(string fullPath, string content)
    {
        string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, Utf8NoBom);
            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    // Best-effort POSIX 0600 permission hardening.
                }
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup.
                }
            }
        }
    }

    internal static string BuildMutexName(string normalizedPath)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath.ToUpperInvariant()));
        string suffix = Convert.ToHexString(hash)[..24];
        return OperatingSystem.IsWindows()
            ? $"Local\\DevTunnelUi.Dsc.{suffix}"
            : $"DevTunnelUi.Dsc.{suffix}";
    }
}
