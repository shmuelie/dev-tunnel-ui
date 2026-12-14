using System.Runtime.InteropServices;
using DevTunnelUi.App.Services;
using DevTunnelUi.App.Views;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.ViewModels;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace DevTunnelUi.App;

public sealed partial class MainWindow : Window
{
    private readonly IAppSettingsStore settingsStore;
    private readonly AppWindow appWindow;
    private readonly nint windowHandle;

    public MainWindow(
        MainWindowViewModel viewModel,
        IAppSettingsStore settingsStore,
        WindowHandleService windowHandleService)
    {
        ViewModel = viewModel;
        this.settingsStore = settingsStore;

        InitializeComponent();

        windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        windowHandleService.Handle = windowHandle;

        WindowId windowId = Win32Interop.GetWindowIdFromWindow(windowHandle);
        appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Resize(new SizeInt32(1240, 800));
        appWindow.Closing += AppWindow_Closing;
        ApplyWindowIcon(windowHandle);

        ViewModel.NavigationRequested += (_, tag) => NavigateTo(tag);
        NavigateTo(ViewModel.SelectedNavTag);
    }

    public MainWindowViewModel ViewModel { get; }

    public XamlRoot? RootXamlRoot => Content?.XamlRoot;

    public void HideToTray()
    {
        appWindow.Hide();
    }

    public void RestoreFromTray(string? navigateTag = null)
    {
        appWindow.Show();
        if (appWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }

        Activate();
        SetForegroundWindow(windowHandle);

        if (!string.IsNullOrWhiteSpace(navigateTag))
        {
            NavigateTo(navigateTag);
        }
    }

    public void NavigateTo(string tag)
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
            "account" => typeof(AccountPage),
            "diagnostics" => typeof(DiagnosticsPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(TunnelsPage),
        };

        if (ContentFrame.CurrentSourcePageType != pageType)
        {
            ContentFrame.Navigate(pageType);
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is string tag)
        {
            NavigateTo(tag);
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
            sender.Hide();
            return;
        }

        args.Cancel = true;
        _ = App.CurrentApp?.QuitApplicationAsync();
    }

    private void ApplyWindowIcon(nint hwnd)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return;
        }

        if (ExtractIconEx(exePath, 0, out nint largeIcon, nint.Zero, 1) <= 0 || largeIcon == 0)
        {
            return;
        }

        IconId iconId = Win32Interop.GetIconIdFromIcon(largeIcon);
        appWindow.SetIcon(iconId);
    }

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ExtractIconEx(string file, int iconIndex, out nint largeIcon, nint smallIcon, uint iconCount);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);
}
