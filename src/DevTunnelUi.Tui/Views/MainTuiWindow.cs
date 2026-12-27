using System.ComponentModel;
using DevTunnelUi.Tui.Services;
using DevTunnelUi.ViewModels;
using DevTunnelUi.ViewModels.Messages;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevTunnelUi.Tui.Views;

internal sealed class MainTuiWindow : Window
{
    private readonly MainWindowViewModel mainVm;
    private readonly TuiAppContext appContext;
    private readonly TuiDialogService dialogService;
    private readonly IReadOnlyList<ITuiTabView> tabs;

    private readonly Label headerStatusLabel;
    private readonly View bannerBar;
    private readonly Label bannerLabel;
    private readonly Button bannerAccountBtn;
    private readonly OptionSelector tabBar;
    private readonly View contentHost;

    private ITuiTabView? activeTab;
    private bool suppressTabBarChange;

    public MainTuiWindow(
        MainWindowViewModel mainVm,
        TuiAppContext appContext,
        TuiDialogService dialogService,
        IReadOnlyList<ITuiTabView> tabs)
    {
        this.mainVm = mainVm;
        this.appContext = appContext;
        this.dialogService = dialogService;
        this.tabs = tabs;

        Title = "DevTunnel UI";
        Width = Dim.Fill();
        Height = Dim.Fill();

        headerStatusLabel = new()
        {
            X = 1,
            Y = 0,
            Width = Dim.Fill(1),
            Text = string.Empty,
        };

        tabBar = new()
        {
            X = 1,
            Y = 1,
            Orientation = Orientation.Horizontal,
            Labels = tabs.Select(t => t.TabTitle).ToArray(),
            Value = 0,
        };

        bannerBar = new()
        {
            X = 1,
            Y = 2,
            Width = Dim.Fill(1),
            Height = 1,
            Visible = false,
        };
        bannerLabel = new() { X = 0, Y = 0, Width = Dim.Fill(24), Text = string.Empty };
        bannerAccountBtn = new() { Text = "Account", X = Pos.AnchorEnd(22), Y = 0, Visible = false };
        Button bannerDismissBtn = new() { Text = "Dismiss", X = Pos.AnchorEnd(10), Y = 0 };
        bannerBar.Add(bannerLabel, bannerAccountBtn, bannerDismissBtn);

        contentHost = new()
        {
            X = 0,
            Y = 3,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
        };

        StatusBar statusBar = new(
        [
            new Shortcut(Key.F1, "Tunnels", () => SelectTabByTag("tunnels")),
            new Shortcut(Key.F2, "Sessions", () => SelectTabByTag("sessions")),
            new Shortcut(Key.F3, "SSH", () => SelectTabByTag("ssh")),
            new Shortcut(Key.F4, "Account", () => SelectTabByTag("account")),
            new Shortcut(Key.F5, "Refresh", () => { if (activeTab is not null) _ = activeTab.RefreshAsync(); }),
            new Shortcut(Key.F6, "Logs", () => SelectTabByTag("diagnostics")),
            new Shortcut(Key.F7, "Settings", () => SelectTabByTag("settings")),
            new Shortcut(Key.F10, "Help", () => dialogService.ShowHelpDialog()),
            new Shortcut(Key.Q.WithCtrl, "Quit", () => appContext.RequestQuit()),
        ]);

        Add(headerStatusLabel, tabBar, bannerBar, contentHost, statusBar);

        tabBar.ValueChanged += (_, e) =>
        {
            if (!suppressTabBarChange && e.NewValue is int idx && idx >= 0 && idx < tabs.Count)
            {
                SelectTab(tabs[idx]);
            }
        };

        bannerAccountBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            mainVm.OpenAccountFromBannerCommand.Execute(null);
        };
        bannerDismissBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            mainVm.DismissBannerCommand.Execute(null);
        };

        KeyDown += OnWindowKeyDown;

        mainVm.PropertyChanged += OnMainVmPropertyChanged;
        mainVm.NavigationWithParameterRequested += OnNavigationRequested;

        SyncHeaderAndBanner();
        if (tabs.Count > 0)
        {
            SelectTab(tabs[0]);
        }
    }

    public void SelectTabByTag(string tag, object? parameter = null)
    {
        ITuiTabView? match = tabs.FirstOrDefault(t => string.Equals(t.Tag, tag, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            SelectTab(match, parameter);
        }
    }

    private void SelectTab(ITuiTabView nextTab, object? parameter = null)
    {
        if (ReferenceEquals(activeTab, nextTab) && parameter is null)
        {
            return;
        }

        activeTab?.Deactivate();
        contentHost.RemoveAll();

        activeTab = nextTab;
        mainVm.SelectedNavTag = nextTab.Tag;

        int tabIdx = -1;
        for (int i = 0; i < tabs.Count; i++)
        {
            if (ReferenceEquals(tabs[i], nextTab))
            {
                tabIdx = i;
                break;
            }
        }

        if (tabIdx >= 0)
        {
            suppressTabBarChange = true;
            tabBar.Value = tabIdx;
            suppressTabBarChange = false;
        }

        contentHost.Add(nextTab.RootView);
        _ = nextTab.ActivateAsync(parameter);
    }

    private void OnWindowKeyDown(object? sender, Key key)
    {
        if (key == Key.Esc && mainVm.IsBannerOpen)
        {
            mainVm.DismissBannerCommand.Execute(null);
            key.Handled = true;
            return;
        }

        if (key.AsRune.Value == '?' && Focused is not TextField)
        {
            dialogService.ShowHelpDialog();
            key.Handled = true;
        }
    }

    private void OnMainVmPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        appContext.Invoke(SyncHeaderAndBanner);

    private void OnNavigationRequested(object? sender, NavigateMessage message) =>
        appContext.Invoke(() => SelectTabByTag(message.PageTag, message.Parameter));

    private void SyncHeaderAndBanner()
    {
        headerStatusLabel.Text = $"[{mainVm.EnvironmentBadgeText}]  Account: {mainVm.AccountStatusText}  |  Sessions: {mainVm.SessionBadgeText}";

        bannerBar.Visible = mainVm.IsBannerOpen;
        if (mainVm.IsBannerOpen)
        {
            string prefix = mainVm.BannerSeverity switch
            {
                BannerSeverity.Error => "[ERROR]",
                BannerSeverity.Warning => "[WARN]",
                BannerSeverity.Success => "[OK]",
                _ => "[INFO]",
            };
            bannerLabel.Text = $"{prefix} {mainVm.BannerTitle}: {mainVm.BannerMessage}";
            bannerAccountBtn.Visible = mainVm.ShowBannerAccountAction;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            activeTab?.Deactivate();
            mainVm.PropertyChanged -= OnMainVmPropertyChanged;
            mainVm.NavigationWithParameterRequested -= OnNavigationRequested;
        }

        base.Dispose(disposing);
    }
}
