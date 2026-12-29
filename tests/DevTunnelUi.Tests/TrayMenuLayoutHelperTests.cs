using DevTunnelUi.Core.Settings;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class TrayMenuLayoutHelperTests
{
    [Theory]
    [InlineData(AppThemePreference.Light, false, false, TrayMenuThemeKind.Light)]
    [InlineData(AppThemePreference.Light, false, true, TrayMenuThemeKind.Light)]
    [InlineData(AppThemePreference.Dark, false, false, TrayMenuThemeKind.Dark)]
    [InlineData(AppThemePreference.Dark, false, true, TrayMenuThemeKind.Dark)]
    [InlineData(AppThemePreference.System, false, false, TrayMenuThemeKind.Light)]
    [InlineData(AppThemePreference.System, false, true, TrayMenuThemeKind.Dark)]
    [InlineData(AppThemePreference.Light, true, false, TrayMenuThemeKind.Default)]
    [InlineData(AppThemePreference.Dark, true, true, TrayMenuThemeKind.Default)]
    [InlineData(AppThemePreference.System, true, true, TrayMenuThemeKind.Default)]
    public void ResolveTheme_RespectsPreferenceSystemAndHighContrast(
        AppThemePreference preference,
        bool isHighContrast,
        bool isSystemDark,
        TrayMenuThemeKind expected)
    {
        TrayMenuThemeKind actual = TrayMenuLayoutHelper.ResolveTheme(preference, isHighContrast, isSystemDark);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ResolvePlacement_DetectsBottomTopLeftRightTaskbars()
    {
        DisplayWorkArea monitor = new(0, 0, 1920, 1080);

        Assert.Equal(
            TrayMenuPlacementKind.Top,
            TrayMenuLayoutHelper.ResolvePlacement(1800, 1060, monitor, new DisplayWorkArea(0, 0, 1920, 1032)));

        Assert.Equal(
            TrayMenuPlacementKind.Bottom,
            TrayMenuLayoutHelper.ResolvePlacement(1800, 20, monitor, new DisplayWorkArea(0, 48, 1920, 1032)));

        Assert.Equal(
            TrayMenuPlacementKind.Right,
            TrayMenuLayoutHelper.ResolvePlacement(24, 900, monitor, new DisplayWorkArea(64, 0, 1856, 1080)));

        Assert.Equal(
            TrayMenuPlacementKind.Left,
            TrayMenuLayoutHelper.ResolvePlacement(1890, 900, monitor, new DisplayWorkArea(0, 0, 1856, 1080)));
    }

    [Fact]
    public void ResolvePlacement_HandlesAutoHideTaskbarAndNegativeMultiMonitorCoords()
    {
        DisplayWorkArea leftMonitor = new(-1920, 0, 1920, 1080);

        Assert.Equal(
            TrayMenuPlacementKind.Top,
            TrayMenuLayoutHelper.ResolvePlacement(-100, 1070, leftMonitor, leftMonitor));

        Assert.Equal(
            TrayMenuPlacementKind.Bottom,
            TrayMenuLayoutHelper.ResolvePlacement(-100, 10, leftMonitor, leftMonitor));
    }

    [Fact]
    public void ClampAnchorToMonitor_KeepsCoordinatesInsideMonitorBounds()
    {
        DisplayWorkArea leftMonitor = new(-1920, 0, 1920, 1080);

        Assert.Equal((-1920, 0), TrayMenuLayoutHelper.ClampAnchorToMonitor(-2100, -50, leftMonitor));
        Assert.Equal((-1, 1079), TrayMenuLayoutHelper.ClampAnchorToMonitor(50, 1200, leftMonitor));
        Assert.Equal((-500, 600), TrayMenuLayoutHelper.ClampAnchorToMonitor(-500, 600, leftMonitor));
    }
}
