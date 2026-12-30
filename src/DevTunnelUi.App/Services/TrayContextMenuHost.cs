using System.Runtime.InteropServices;
using DevTunnelUi.Core.Settings;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace DevTunnelUi.App.Services;

/// <summary>
/// Hosts a WinUI 3 Fluent <see cref="MenuFlyout"/> for the Windows notification area icon
/// using a single reusable, invisible 1x1 popup anchor <see cref="Window"/>.
/// </summary>
internal sealed class TrayContextMenuHost : IDisposable
{
    private readonly DispatcherQueue dispatcher;
    private readonly UISettings uiSettings = new();
    private readonly AccessibilitySettings accessibilitySettings = new();

    private AppThemePreference themePreference = AppThemePreference.System;
    private Window? anchorWindow;
    private Grid? anchorRoot;
    private AppWindow? anchorAppWindow;
    private HWND anchorHwnd;
    private bool isAnchorLoaded;
    private MenuFlyout? activeFlyout;
    private (MenuFlyout Flyout, FlyoutPlacementMode Placement)? pendingShow;
    private bool disposed;

    public TrayContextMenuHost(DispatcherQueue dispatcher)
    {
        this.dispatcher = dispatcher;
        // UISettings.ColorValuesChanged fires for both Light/Dark and High Contrast switches
        // on WinUI 3 desktop; AccessibilitySettings.HighContrastChanged requires a UWP CoreWindow
        // and throws 0x80070490 (ERROR_NOT_FOUND) in desktop apps.
        uiSettings.ColorValuesChanged += OnSystemThemeChanged;
    }

    public void ApplyTheme(AppThemePreference preference)
    {
        themePreference = preference;
        UpdateAnchorTheme();
    }

    public void Show(MenuFlyout flyout, nint trayWindowHandle = 0, Guid trayIconId = default, bool preferIconRect = false)
    {
        if (disposed)
        {
            return;
        }

        EnsureAnchorWindow();
        if (anchorWindow is null || anchorRoot is null || anchorAppWindow is null)
        {
            return;
        }

        DismissActiveFlyout();
        UpdateAnchorTheme();

        (int rawX, int rawY) = ResolveAnchorCoordinates(trayWindowHandle, trayIconId, preferIconRect);
        (DisplayWorkArea monitorBounds, DisplayWorkArea workArea) = GetMonitorAreas(rawX, rawY);
        (int anchorX, int anchorY) = TrayMenuLayoutHelper.ClampAnchorToMonitor(rawX, rawY, monitorBounds);
        TrayMenuPlacementKind placementKind = TrayMenuLayoutHelper.ResolvePlacement(anchorX, anchorY, monitorBounds, workArea);
        FlyoutPlacementMode placement = MapPlacement(placementKind);

        anchorAppWindow.MoveAndResize(new RectInt32(anchorX, anchorY, 1, 1));
        anchorAppWindow.Show();
        PInvoke.SetForegroundWindow(anchorHwnd);

        if (!isAnchorLoaded)
        {
            pendingShow = (flyout, placement);
            anchorWindow.Activate();
            return;
        }

        ShowFlyoutCore(flyout, placement);
    }

    public void DismissActiveFlyout()
    {
        pendingShow = null;

        if (activeFlyout is { } flyout)
        {
            activeFlyout = null;
            flyout.Closed -= OnFlyoutClosed;
            flyout.Hide();
        }

        anchorAppWindow?.Hide();
    }

    private void EnsureAnchorWindow()
    {
        if (anchorWindow is not null)
        {
            return;
        }

        Grid root = new()
        {
            Width = 1,
            Height = 1,
            Background = new SolidColorBrush(Colors.Transparent),
        };

        Window window = new()
        {
            Content = root,
        };

        nint hwndValue = WinRT.Interop.WindowNative.GetWindowHandle(window);
        HWND hwnd = new(hwndValue);

        Microsoft.UI.WindowId windowId = Win32Interop.GetWindowIdFromWindow(hwndValue);
        AppWindow appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.IsShownInSwitchers = false;

        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(false, false);
        }

        ConfigureTransparentPopupStyles(hwnd);

        root.Loaded += OnAnchorRootLoaded;
        window.Activated += OnAnchorWindowActivated;

        anchorWindow = window;
        anchorRoot = root;
        anchorAppWindow = appWindow;
        anchorHwnd = hwnd;

        UpdateAnchorTheme();
    }

    private static void ConfigureTransparentPopupStyles(HWND hwnd)
    {
        int style = PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        style &= ~(int)(WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_THICKFRAME);
        style |= unchecked((int)WINDOW_STYLE.WS_POPUP);
        _ = PInvoke.SetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE, style);

        int exStyle = PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        exStyle &= ~(int)WINDOW_EX_STYLE.WS_EX_APPWINDOW;
        exStyle |= (int)(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_LAYERED);
        _ = PInvoke.SetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, exStyle);

        // Keep the 1x1 anchor window fully transparent while the WinUI 3 MenuFlyout
        // renders at full opacity in its own top-level Fluent desktop popup window.
        _ = PInvoke.SetLayeredWindowAttributes(hwnd, new COLORREF(0), 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
    }

    private void OnAnchorRootLoaded(object sender, RoutedEventArgs e)
    {
        isAnchorLoaded = true;
        UpdateAnchorTheme();

        if (pendingShow is { } pending)
        {
            pendingShow = null;
            PInvoke.SetForegroundWindow(anchorHwnd);
            ShowFlyoutCore(pending.Flyout, pending.Placement);
        }
    }

    private void OnAnchorWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated && activeFlyout is not null)
        {
            DismissActiveFlyout();
        }
    }

    private void ShowFlyoutCore(MenuFlyout flyout, FlyoutPlacementMode placement)
    {
        if (anchorRoot is null)
        {
            return;
        }

        flyout.ShouldConstrainToRootBounds = false;
        flyout.AreOpenCloseAnimationsEnabled = true;
        flyout.Closed += OnFlyoutClosed;
        activeFlyout = flyout;

        flyout.ShowAt(anchorRoot, new FlyoutShowOptions
        {
            Placement = placement,
            ShowMode = FlyoutShowMode.Standard,
        });
    }

    private void OnFlyoutClosed(object? sender, object e)
    {
        if (sender is MenuFlyout flyout)
        {
            flyout.Closed -= OnFlyoutClosed;
            if (ReferenceEquals(activeFlyout, flyout))
            {
                activeFlyout = null;
            }
        }

        anchorAppWindow?.Hide();
    }

    private void OnSystemThemeChanged(UISettings sender, object args)
    {
        if (!disposed)
        {
            dispatcher.TryEnqueue(UpdateAnchorTheme);
        }
    }

    private void UpdateAnchorTheme()
    {
        if (disposed || anchorRoot is null)
        {
            return;
        }

        bool isHighContrast = IsHighContrastEnabled();
        bool isSystemDark = IsSystemDarkTheme();
        TrayMenuThemeKind resolved = TrayMenuLayoutHelper.ResolveTheme(themePreference, isHighContrast, isSystemDark);

        anchorRoot.RequestedTheme = resolved switch
        {
            TrayMenuThemeKind.Light => ElementTheme.Light,
            TrayMenuThemeKind.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    private bool IsHighContrastEnabled()
    {
        try
        {
            return accessibilitySettings.HighContrast;
        }
        catch (COMException)
        {
            return false;
        }
    }

    private bool IsSystemDarkTheme()
    {
        Color background = uiSettings.GetColorValue(UIColorType.Background);
        return (5 * background.G + 2 * background.R + background.B) <= (8 * 128);
    }

    private static (int X, int Y) ResolveAnchorCoordinates(nint trayWindowHandle, Guid trayIconId, bool preferIconRect)
    {
        if (preferIconRect && TryGetTrayIconCenter(trayWindowHandle, trayIconId, out int iconX, out int iconY))
        {
            return (iconX, iconY);
        }

        if (PInvoke.GetCursorPos(out System.Drawing.Point cursor))
        {
            return (cursor.X, cursor.Y);
        }

        if (TryGetTrayIconCenter(trayWindowHandle, trayIconId, out int fallbackX, out int fallbackY))
        {
            return (fallbackX, fallbackY);
        }

        return (0, 0);
    }

    private static bool TryGetTrayIconCenter(nint trayWindowHandle, Guid trayIconId, out int x, out int y)
    {
        x = 0;
        y = 0;

        if (trayWindowHandle == 0 && trayIconId == Guid.Empty)
        {
            return false;
        }

        NOTIFYICONIDENTIFIER identifier = new()
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            hWnd = new HWND(trayWindowHandle),
            guidItem = trayIconId,
        };

        HRESULT hr = PInvoke.Shell_NotifyIconGetRect(in identifier, out RECT rect);
        if (hr.Failed || (rect.right <= rect.left && rect.bottom <= rect.top))
        {
            return false;
        }

        x = rect.left + ((rect.right - rect.left) / 2);
        y = rect.top + ((rect.bottom - rect.top) / 2);
        return true;
    }

    private static (DisplayWorkArea MonitorBounds, DisplayWorkArea WorkArea) GetMonitorAreas(int x, int y)
    {
        HMONITOR monitor = PInvoke.MonitorFromPoint(new System.Drawing.Point(x, y), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        if (monitor.IsNull)
        {
            return (default, default);
        }

        MONITORINFO info = new()
        {
            cbSize = (uint)Marshal.SizeOf<MONITORINFO>(),
        };

        if (!PInvoke.GetMonitorInfo(monitor, ref info))
        {
            return (default, default);
        }

        DisplayWorkArea monitorBounds = new(
            info.rcMonitor.left,
            info.rcMonitor.top,
            info.rcMonitor.right - info.rcMonitor.left,
            info.rcMonitor.bottom - info.rcMonitor.top);

        DisplayWorkArea workArea = new(
            info.rcWork.left,
            info.rcWork.top,
            info.rcWork.right - info.rcWork.left,
            info.rcWork.bottom - info.rcWork.top);

        return (monitorBounds, workArea);
    }

    private static FlyoutPlacementMode MapPlacement(TrayMenuPlacementKind kind) => kind switch
    {
        TrayMenuPlacementKind.Bottom => FlyoutPlacementMode.BottomEdgeAlignedLeft,
        TrayMenuPlacementKind.Left => FlyoutPlacementMode.LeftEdgeAlignedBottom,
        TrayMenuPlacementKind.Right => FlyoutPlacementMode.RightEdgeAlignedBottom,
        _ => FlyoutPlacementMode.TopEdgeAlignedLeft,
    };

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        uiSettings.ColorValuesChanged -= OnSystemThemeChanged;

        DismissActiveFlyout();

        if (anchorRoot is not null)
        {
            anchorRoot.Loaded -= OnAnchorRootLoaded;
        }

        if (anchorWindow is not null)
        {
            anchorWindow.Activated -= OnAnchorWindowActivated;
            anchorWindow.Close();
        }

        anchorWindow = null;
        anchorRoot = null;
        anchorAppWindow = null;
        anchorHwnd = default;
    }
}
