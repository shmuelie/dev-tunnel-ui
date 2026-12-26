using System.Text;

namespace DevTunnelUi.Core.Settings;

/// <summary>
/// Cross-platform atomic file write helpers that enforce owner-only POSIX permissions (<c>0600</c>
/// for files and <c>0700</c> for newly created directories) on Unix before replacing the target file.
/// </summary>
internal static class SecureFileIO
{
    internal static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static void EnsureDirectory(string? directory, bool restrictPermissions = false)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        bool existed = Directory.Exists(directory);
        Directory.CreateDirectory(directory);

        if (restrictPermissions && !existed && !OperatingSystem.IsWindows())
        {
            TrySetUnixDirectoryMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public static async Task WriteAllTextAtomicAsync(
        string targetPath,
        string content,
        bool restrictPermissions = false,
        bool restrictNewDirectoryPermissions = false,
        CancellationToken cancellationToken = default)
    {
        byte[] bytes = Utf8NoBom.GetBytes(content);
        await WriteAllBytesAtomicAsync(
            targetPath,
            bytes,
            restrictPermissions,
            restrictNewDirectoryPermissions,
            cancellationToken).ConfigureAwait(false);
    }

    public static async Task WriteAllBytesAtomicAsync(
        string targetPath,
        byte[] data,
        bool restrictPermissions = false,
        bool restrictNewDirectoryPermissions = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ArgumentNullException.ThrowIfNull(data);

        string? directory = Path.GetDirectoryName(targetPath);
        EnsureDirectory(directory, restrictPermissions: restrictNewDirectoryPermissions);

        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(tempPath, data, cancellationToken).ConfigureAwait(false);
            if (restrictPermissions)
            {
                TryApplyOwnerOnlyFilePermissions(tempPath);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            TryDeleteTempFile(tempPath);
        }
    }

    public static void WriteAllBytesAtomic(
        string targetPath,
        byte[] data,
        bool restrictPermissions = false,
        bool restrictNewDirectoryPermissions = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ArgumentNullException.ThrowIfNull(data);

        string? directory = Path.GetDirectoryName(targetPath);
        EnsureDirectory(directory, restrictPermissions: restrictNewDirectoryPermissions);

        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempPath, data);
            if (restrictPermissions)
            {
                TryApplyOwnerOnlyFilePermissions(tempPath);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            TryDeleteTempFile(tempPath);
        }
    }

    public static void TryApplyOwnerOnlyFilePermissions(string filePath)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Best-effort POSIX permission hardening on filesystems that support modes.
        }
    }

    private static void TrySetUnixDirectoryMode(string directoryPath, UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(directoryPath, mode);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Best-effort POSIX permission hardening on filesystems that support modes.
        }
    }

    private static void TryDeleteTempFile(string tempPath)
    {
        if (!File.Exists(tempPath))
        {
            return;
        }

        try
        {
            File.Delete(tempPath);
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }
}
