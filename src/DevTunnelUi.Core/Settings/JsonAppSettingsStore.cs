using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevTunnelUi.Core.Settings;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;

public sealed class JsonAppSettingsStore : IAppSettingsStore
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public JsonAppSettingsStore(string? filePath = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DevTunnelUi",
                "settings.json")
            : filePath;
    }

    public string FilePath { get; }
    public AppSettings Current { get; private set; } = new();
    public event EventHandler<AppSettings>? SettingsChanged;

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(FilePath))
            {
                Current = new AppSettings();
                return Current;
            }

            await using FileStream stream = File.OpenRead(FilePath);
            AppSettings? loaded = await JsonSerializer
                .DeserializeAsync(stream, AppSettingsJsonContext.Default.AppSettings, cancellationToken)
                .ConfigureAwait(false);
            Current = loaded ?? new AppSettings();
            return Current;
        }
        catch (JsonException)
        {
            Current = new AppSettings();
            return Current;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string? directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tempPath = $"{FilePath}.{Guid.NewGuid():N}.tmp";
            await using (FileStream stream = File.Create(tempPath))
            {
                await JsonSerializer
                    .SerializeAsync(stream, settings, AppSettingsJsonContext.Default.AppSettings, cancellationToken)
                    .ConfigureAwait(false);
            }

            File.Move(tempPath, FilePath, overwrite: true);
            Current = settings;
        }
        finally
        {
            gate.Release();
        }

        SettingsChanged?.Invoke(this, settings);
    }
}
