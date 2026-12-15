namespace DevTunnelUi.Core.Settings;

public readonly record struct DisplayWorkArea(int X, int Y, int Width, int Height);

/// <summary>
/// Validates saved window bounds against currently active display work areas so windows
/// never restore off-screen after monitor disconnects or DPI/layout changes.
/// </summary>
public static class WindowBoundsCalculator
{
    public const int DefaultWidth = 1240;
    public const int DefaultHeight = 800;
    private const int MinWindowWidth = 640;
    private const int MinWindowHeight = 480;
    private const int MinVisibleOverlap = 64;

    public static WindowBoundsState? ResolveRestoredBounds(
        WindowBoundsState? saved,
        IReadOnlyList<DisplayWorkArea> displays)
    {
        if (saved is null || saved.Width <= 0 || saved.Height <= 0 || displays.Count == 0)
        {
            return null;
        }

        DisplayWorkArea? bestDisplay = null;
        long bestOverlapArea = 0;

        foreach (DisplayWorkArea display in displays)
        {
            if (display.Width <= 0 || display.Height <= 0)
            {
                continue;
            }

            int overlapW = Math.Min(saved.X + saved.Width, display.X + display.Width) - Math.Max(saved.X, display.X);
            int overlapH = Math.Min(saved.Y + saved.Height, display.Y + display.Height) - Math.Max(saved.Y, display.Y);
            if (overlapW >= MinVisibleOverlap && overlapH >= MinVisibleOverlap)
            {
                long area = (long)overlapW * overlapH;
                if (area > bestOverlapArea)
                {
                    bestOverlapArea = area;
                    bestDisplay = display;
                }
            }
        }

        if (bestDisplay is DisplayWorkArea target)
        {
            int width = ClampDimension(saved.Width, MinWindowWidth, target.Width);
            int height = ClampDimension(saved.Height, MinWindowHeight, target.Height);

            // Keep the title bar reachable inside the target work area.
            int minX = target.X - width + MinVisibleOverlap;
            int maxX = target.X + target.Width - MinVisibleOverlap;
            int x = Math.Clamp(saved.X, Math.Min(minX, target.X), Math.Max(maxX, target.X));

            int maxY = Math.Max(target.Y, target.Y + target.Height - MinVisibleOverlap);
            int y = Math.Clamp(saved.Y, target.Y, maxY);

            return new WindowBoundsState(x, y, width, height, saved.IsMaximized);
        }

        // Saved bounds are off-screen: clamp size and center on the primary display.
        DisplayWorkArea primary = displays[0];
        if (primary.Width <= 0 || primary.Height <= 0)
        {
            return null;
        }

        int fallbackW = ClampDimension(saved.Width, MinWindowWidth, primary.Width);
        int fallbackH = ClampDimension(saved.Height, MinWindowHeight, primary.Height);
        int centeredX = primary.X + Math.Max(0, (primary.Width - fallbackW) / 2);
        int centeredY = primary.Y + Math.Max(0, (primary.Height - fallbackH) / 2);

        return new WindowBoundsState(centeredX, centeredY, fallbackW, fallbackH, saved.IsMaximized);
    }

    private static int ClampDimension(int requested, int minimum, int workAreaMax)
    {
        if (workAreaMax <= 0)
        {
            return requested;
        }

        int effectiveMin = Math.Min(minimum, workAreaMax);
        return Math.Clamp(requested, effectiveMin, workAreaMax);
    }
}
