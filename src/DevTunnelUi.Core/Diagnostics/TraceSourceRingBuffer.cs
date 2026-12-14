using System.Diagnostics;
using System.Text;

namespace DevTunnelUi.Core.Diagnostics;

public sealed record TraceLogEntry(
    DateTimeOffset Timestamp,
    TraceEventType Level,
    string Source,
    string Message)
{
    public string FormattedLine =>
        $"[{Timestamp.ToLocalTime():HH:mm:ss.fff}] [{Level,-11}] [{Source}] {Message}";
}

/// <summary>
/// Thread-safe bounded ring buffer capturing TraceSource output from Dev Tunnels SDK and app components.
/// </summary>
public sealed class TraceSourceRingBuffer : TraceListener
{
    private readonly object sync = new();
    private readonly Queue<TraceLogEntry> entries;
    private readonly int maxEntries;

    public TraceSourceRingBuffer(int maxEntries = 2000)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxEntries, 0);
        this.maxEntries = maxEntries;
        entries = new Queue<TraceLogEntry>(Math.Min(maxEntries, 256));
        TraceSource = new TraceSource("DevTunnelUi", SourceLevels.All);
        TraceSource.Listeners.Clear();
        TraceSource.Listeners.Add(this);
    }

    public TraceSource TraceSource { get; }

    public event EventHandler<TraceLogEntry>? EntryAdded;

    public void Log(TraceEventType level, string source, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        TraceLogEntry entry = new(DateTimeOffset.UtcNow, level, source, message.TrimEnd());
        lock (sync)
        {
            while (entries.Count >= maxEntries)
            {
                entries.Dequeue();
            }

            entries.Enqueue(entry);
        }

        EntryAdded?.Invoke(this, entry);
    }

    public IReadOnlyList<TraceLogEntry> GetSnapshot(TraceEventType? minimumLevel = null)
    {
        lock (sync)
        {
            if (minimumLevel is null)
            {
                return [.. entries];
            }

            return entries.Where(e => IsAtOrAbove(e.Level, minimumLevel.Value)).ToArray();
        }
    }

    public void Clear()
    {
        lock (sync)
        {
            entries.Clear();
        }
    }

    public string ExportText(TraceEventType? minimumLevel = null)
    {
        StringBuilder sb = new();
        foreach (TraceLogEntry entry in GetSnapshot(minimumLevel))
        {
            sb.AppendLine(entry.FormattedLine);
        }

        return sb.ToString();
    }

    public override void TraceEvent(
        TraceEventCache? eventCache,
        string source,
        TraceEventType eventType,
        int id,
        string? message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            Log(eventType, source, message);
        }
    }

    public override void TraceEvent(
        TraceEventCache? eventCache,
        string source,
        TraceEventType eventType,
        int id,
        string? format,
        params object?[]? args)
    {
        if (string.IsNullOrEmpty(format))
        {
            return;
        }

        string formatted = args is { Length: > 0 } ? string.Format(format, args) : format;
        Log(eventType, source, formatted);
    }

    public override void Write(string? message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            Log(TraceEventType.Verbose, "Trace", message);
        }
    }

    public override void WriteLine(string? message) => Write(message);

    private static bool IsAtOrAbove(TraceEventType actual, TraceEventType minimum)
    {
        // TraceEventType severity values are bitflags where Critical=1, Error=2, Warning=4, Information=8, Verbose=16.
        return actual <= minimum;
    }
}
