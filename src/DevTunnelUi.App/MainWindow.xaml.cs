using CommunityToolkit.WinUI.Helpers;
using DevTunnelUi.App.Services;
using DevTunnelUi.App.Views;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.ViewModels;
using DevTunnelUi.ViewModels.Messages;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace DevTunnelUi.App;

public sealed partial class MainWindow : Window
{
    private readonly IAppSettingsStore settingsStore;
    private readonly AppWindow appWindow;
    private readonly nint windowHandle;
    private RectInt32 lastNormalBounds;
    private bool hasNormalBounds;

    public MainWindow(
        MainWindowViewModel viewModel,
        IAppSettingsStore settingsStore,
        WindowHandleService windowHandleService)
    {
        ViewModel = viewModel;
        this.settingsStore = settingsStore;

        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        windowHandleService.Handle = windowHandle;

        WindowId windowId = Win32Interop.GetWindowIdFromWindow(windowHandle);
        appWindow = AppWindow.GetFromWindowId(windowId);
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            appWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
            appWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        }

        RestoreWindowBounds();
        appWindow.Changed += AppWindow_Changed;
        appWindow.Closing += AppWindow_Closing;
        Closed += MainWindow_Closed;
        ApplyWindowIcon();

        ApplyTheme(settingsStore.Current.Theme);
        settingsStore.SettingsChanged += OnSettingsChanged;

        bool initialOnline = NetworkHelper.Instance.ConnectionInformation.IsInternetAvailable;
        ViewModel.UpdateNetworkStatus(initialOnline, NetworkHelper.Instance.ConnectionInformation.ConnectionType.ToString());
        NetworkHelper.Instance.NetworkChanged += OnNetworkChanged;

        ViewModel.NavigationWithParameterRequested += OnNavigationRequested;
        NavigateTo(ViewModel.SelectedNavTag);
    }

    public MainWindowViewModel ViewModel { get; }

    public XamlRoot? RootXamlRoot => Content?.XamlRoot;

#if DEBUG
    internal nint GetNativeHandleForScreenshot() => windowHandle;

    internal void PrepareForExactScreenshotCapture(int width, int height)
    {
        DemoScreenshotHarness.AdjustWindowToExactVisibleSize(windowHandle, appWindow, width, height);
    }

    internal void SelectSshRemoteTabForScreenshot()
    {
        if (ContentFrame.Content is SshPage sshPage)
        {
            sshPage.SelectRemoteTabForScreenshot();
        }
    }
#endif

    public void HideToTray()
    {
        _ = SaveWindowBoundsAsync();
        appWindow.Hide();
    }

    public async Task SaveWindowBoundsAsync()
    {
        WindowBoundsState? current = CaptureWindowBounds();
        if (current is null || Equals(current, settingsStore.Current.WindowBounds))
        {
            return;
        }

        try
        {
            await settingsStore.SaveAsync(settingsStore.Current with { WindowBounds = current });
        }
        catch
        {
            // Ignore shutdown/hide persistence failures.
        }
    }

    public void RestoreFromTray(string? navigateTag = null)
    {
        appWindow.Show();
        if (appWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }

        Activate();
        PInvoke.SetForegroundWindow(new HWND(windowHandle));

        if (!string.IsNullOrWhiteSpace(navigateTag))
        {
            NavigateTo(navigateTag);
        }
    }

    public void NavigateTo(string tag, object? parameter = null)
    {
        ViewModel.SelectedNavTag = tag;

        NavigationViewItem? targetItem = NavView.MenuItems
            .Concat(NavView.FooterMenuItems)
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));

        if (targetItem is not null && !ReferenceEquals(NavView.SelectedItem, targetItem))
        {
            NavView.SelectedItem = targetItem;
        }

        Type pageType = tag.ToLowerInvariant() switch
        {
            "sessions" => typeof(SessionsPage),
            "ssh" => typeof(SshPage),
            "account" => typeof(AccountPage),
            "diagnostics" => typeof(DiagnosticsPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(TunnelsPage),
        };

        if (ContentFrame.CurrentSourcePageType != pageType || parameter is not null)
        {
            ContentFrame.Navigate(pageType, parameter);
        }
    }

    private void OnNavigationRequested(object? sender, NavigateMessage message)
    {
        NavigateTo(message.PageTag, message.Parameter);
    }

    private void GlobalSearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        string query = args.QueryText?.Trim() ?? string.Empty;
        sender.Text = string.Empty;
        NavigateTo("tunnels", query);
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is string tag)
        {
            NavigateTo(tag);
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        bool online = NetworkHelper.Instance.ConnectionInformation.IsInternetAvailable;
        string connectionType = NetworkHelper.Instance.ConnectionInformation.ConnectionType.ToString();
        DispatcherQueue.TryEnqueue(() => ViewModel.UpdateNetworkStatus(online, connectionType));
    }

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidPositionChange && !args.DidSizeChange)
        {
            return;
        }

        if (sender.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Restored)
        {
            SizeInt32 size = sender.Size;
            PointInt32 pos = sender.Position;
            if (size.Width > 0 && size.Height > 0)
            {
                lastNormalBounds = new RectInt32(pos.X, pos.Y, size.Width, size.Height);
                hasNormalBounds = true;
            }
        }
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (App.CurrentApp?.IsQuitting == true)
        {
            return;
        }

        if (settingsStore.Current.MinimizeToTrayOnClose)
        {
            args.Cancel = true;
            HideToTray();
            return;
        }

        args.Cancel = true;
        _ = App.CurrentApp?.QuitApplicationAsync();
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        NetworkHelper.Instance.NetworkChanged -= OnNetworkChanged;
        ViewModel.NavigationWithParameterRequested -= OnNavigationRequested;
        settingsStore.SettingsChanged -= OnSettingsChanged;
        appWindow.Changed -= AppWindow_Changed;
        appWindow.Closing -= AppWindow_Closing;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        DispatcherQueue.TryEnqueue(() => ApplyTheme(settings.Theme));
    }

    private void ApplyTheme(AppThemePreference preference)
    {
        if (Content is FrameworkElement root)
        {
            root.RequestedTheme = preference switch
            {
                AppThemePreference.Light => ElementTheme.Light,
                AppThemePreference.Dark => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };
        }

        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            appWindow.TitleBar.PreferredTheme = preference switch
            {
                AppThemePreference.Light => TitleBarTheme.Light,
                AppThemePreference.Dark => TitleBarTheme.Dark,
                _ => TitleBarTheme.UseDefaultAppMode,
            };
        }
    }

    private void RestoreWindowBounds()
    {
        List<DisplayWorkArea> displays = GetVisibleDisplayWorkAreas();
        WindowBoundsState? restored = WindowBoundsCalculator.ResolveRestoredBounds(
            settingsStore.Current.WindowBounds,
            displays);

        if (restored is not null)
        {
            appWindow.MoveAndResize(new RectInt32(restored.X, restored.Y, restored.Width, restored.Height));
            lastNormalBounds = new RectInt32(restored.X, restored.Y, restored.Width, restored.Height);
            hasNormalBounds = true;

            if (restored.IsMaximized && appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.Maximize();
            }

            return;
        }

        appWindow.Resize(new SizeInt32(WindowBoundsCalculator.DefaultWidth, WindowBoundsCalculator.DefaultHeight));
        SizeInt32 size = appWindow.Size;
        PointInt32 pos = appWindow.Position;
        if (size.Width > 0 && size.Height > 0)
        {
            lastNormalBounds = new RectInt32(pos.X, pos.Y, size.Width, size.Height);
            hasNormalBounds = true;
        }
    }

    private WindowBoundsState? CaptureWindowBounds()
    {
        bool isMaximized = appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        if (appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
        {
            SizeInt32 size = appWindow.Size;
            PointInt32 pos = appWindow.Position;
            if (size.Width > 0 && size.Height > 0)
            {
                lastNormalBounds = new RectInt32(pos.X, pos.Y, size.Width, size.Height);
                hasNormalBounds = true;
            }
        }

        if (!hasNormalBounds || lastNormalBounds.Width <= 0 || lastNormalBounds.Height <= 0)
        {
            return null;
        }

        return new WindowBoundsState(
            lastNormalBounds.X,
            lastNormalBounds.Y,
            lastNormalBounds.Width,
            lastNormalBounds.Height,
            isMaximized);
    }

    private static unsafe List<DisplayWorkArea> GetVisibleDisplayWorkAreas()
    {
        List<DisplayWorkArea> result = [];
        PInvoke.EnumDisplayMonitors(
            HDC.Null,
            (RECT?)null,
            (monitor, _, _, _) =>
            {
                MONITORINFO info = new()
                {
                    cbSize = (uint)sizeof(MONITORINFO),
                };
                if (PInvoke.GetMonitorInfo(monitor, ref info))
                {
                    RECT wa = info.rcWork;
                    DisplayWorkArea area = new(wa.left, wa.top, wa.right - wa.left, wa.bottom - wa.top);
                    if ((info.dwFlags & PInvoke.MONITORINFOF_PRIMARY) != 0)
                    {
                        result.Insert(0, area);
                    }
                    else
                    {
                        result.Add(area);
                    }
                }

                return true;
            },
            default);

        return result;
    }

    private void ApplyWindowIcon()
    {
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(iconPath))
        {
            appWindow.SetIcon(iconPath);
        }
    }
}
