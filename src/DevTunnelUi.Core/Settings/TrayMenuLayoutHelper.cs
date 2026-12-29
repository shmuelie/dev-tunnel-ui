namespace DevTunnelUi.Core.Settings;

public enum TrayMenuThemeKind
{
    Default,
    Light,
    Dark,
}

public enum TrayMenuPlacementKind
{
    Top,
    Bottom,
    Left,
    Right,
}

/// <summary>
/// Pure theme, anchor clamping, and taskbar-edge placement helpers for the notification area context menu.
/// </summary>
public static class TrayMenuLayoutHelper
{
    public static TrayMenuThemeKind ResolveTheme(
        AppThemePreference preference,
        bool isHighContrast,
        bool isSystemDark)
    {
        if (isHighContrast)
        {
            return TrayMenuThemeKind.Default;
        }

        return preference switch
        {
            AppThemePreference.Light => TrayMenuThemeKind.Light,
            AppThemePreference.Dark => TrayMenuThemeKind.Dark,
            _ => isSystemDark ? TrayMenuThemeKind.Dark : TrayMenuThemeKind.Light,
        };
    }

    public static TrayMenuPlacementKind ResolvePlacement(
        int anchorX,
        int anchorY,
        DisplayWorkArea monitorBounds,
        DisplayWorkArea workArea)
    {
        if (monitorBounds.Width > 0 && monitorBounds.Height > 0 &&
            workArea.Width > 0 && workArea.Height > 0)
        {
            int bottomMargin = (monitorBounds.Y + monitorBounds.Height) - (workArea.Y + workArea.Height);
            int topMargin = workArea.Y - monitorBounds.Y;
            int leftMargin = workArea.X - monitorBounds.X;
            int rightMargin = (monitorBounds.X + monitorBounds.Width) - (workArea.X + workArea.Width);

            if (bottomMargin > 0 && anchorY >= workArea.Y + workArea.Height)
            {
                return TrayMenuPlacementKind.Top;
            }

            if (topMargin > 0 && anchorY < workArea.Y)
            {
                return TrayMenuPlacementKind.Bottom;
            }

            if (leftMargin > 0 && anchorX < workArea.X)
            {
                return TrayMenuPlacementKind.Right;
            }

            if (rightMargin > 0 && anchorX >= workArea.X + workArea.Width)
            {
                return TrayMenuPlacementKind.Left;
            }
        }

        if (monitorBounds.Height > 0)
        {
            int midY = monitorBounds.Y + (monitorBounds.Height / 2);
            return anchorY >= midY ? TrayMenuPlacementKind.Top : TrayMenuPlacementKind.Bottom;
        }

        return TrayMenuPlacementKind.Top;
    }

    public static (int X, int Y) ClampAnchorToMonitor(
        int cursorX,
        int cursorY,
        DisplayWorkArea monitorBounds)
    {
        if (monitorBounds.Width <= 0 || monitorBounds.Height <= 0)
        {
            return (cursorX, cursorY);
        }

        int maxX = monitorBounds.X + monitorBounds.Width - 1;
        int maxY = monitorBounds.Y + monitorBounds.Height - 1;

        int clampedX = Math.Clamp(cursorX, monitorBounds.X, maxX);
        int clampedY = Math.Clamp(cursorY, monitorBounds.Y, maxY);
        return (clampedX, clampedY);
    }
}
