using System.ComponentModel;
using DevTunnelUi.Tui.Services;
using DevTunnelUi.ViewModels;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevTunnelUi.Tui.Views;

internal sealed class AccountTabView : View, ITuiTabView
{
    private readonly AccountViewModel viewModel;
    private readonly TuiAppContext appContext;

    private readonly Label usernameLabel;
    private readonly Label providerLabel;
    private readonly Label tenantLabel;
    private readonly Label expirationLabel;
    private readonly Label cachePathLabel;
    private readonly Label endpointLabel;
    private readonly OptionSelector? environmentSelector;

    private readonly Button signInMsBtn;
    private readonly Button signInMsDeviceBtn;
    private readonly Button signInGhBtn;
    private readonly Button signInTokenBtn;
    private readonly Button refreshBtn;
    private readonly Button signOutBtn;

    private readonly FrameView deviceCodeFrame;
    private readonly ReadOnlyLinesView deviceCodeMessageView;
    private readonly Label deviceCodeValueLabel;
    private readonly Button copyCodeBtn;
    private readonly Button openUrlBtn;
    private readonly Button cancelSignInBtn;

    private bool suppressEnvChange;

    public AccountTabView(AccountViewModel viewModel, TuiAppContext appContext)
    {
        this.viewModel = viewModel;
        this.appContext = appContext;

        Width = Dim.Fill();
        Height = Dim.Fill();

        FrameView accountFrame = new()
        {
            Title = "Current Account",
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = 9,
        };

        usernameLabel = new() { X = 1, Y = 0, Width = Dim.Fill(1) };
        providerLabel = new() { X = 1, Y = 1, Width = Dim.Fill(1) };
        tenantLabel = new() { X = 1, Y = 2, Width = Dim.Fill(1) };
        expirationLabel = new() { X = 1, Y = 3, Width = Dim.Fill(1) };
        cachePathLabel = new() { X = 1, Y = 4, Width = Dim.Fill(1) };
        endpointLabel = new() { X = 1, Y = 5, Width = Dim.Fill(1) };
        accountFrame.Add(usernameLabel, providerLabel, tenantLabel, expirationLabel, cachePathLabel, endpointLabel);

        Pos nextY = Pos.Bottom(accountFrame) + 1;

        if (viewModel.ShowEnvironmentSelector)
        {
            Label envLabel = new() { Text = "Environment:", X = 1, Y = nextY };
            environmentSelector = new()
            {
                X = 15,
                Y = nextY,
                Orientation = Orientation.Horizontal,
                Labels = [.. viewModel.EnvironmentChoices],
                Value = viewModel.SelectedEnvironmentIndex,
            };
            environmentSelector.ValueChanged += (_, e) =>
            {
                if (!suppressEnvChange && e.NewValue is int idx)
                {
                    viewModel.SelectedEnvironmentIndex = idx;
                }
            };
            Add(envLabel, environmentSelector);
            nextY = Pos.Bottom(environmentSelector) + 1;
        }

        signInMsBtn = new() { Text = "Sign in Microsoft", X = 1, Y = nextY };
        signInMsDeviceBtn = new() { Text = "Microsoft Device Code", X = Pos.Right(signInMsBtn) + 1, Y = nextY };
        signInGhBtn = new() { Text = "GitHub Device Code", X = Pos.Right(signInMsDeviceBtn) + 1, Y = nextY };

        signInTokenBtn = new() { Text = "Access Token", X = 1, Y = Pos.Bottom(signInMsBtn) + 1 };
        refreshBtn = new() { Text = "Refresh", X = Pos.Right(signInTokenBtn) + 1, Y = Pos.Top(signInTokenBtn) };
        signOutBtn = new() { Text = "Sign Out", X = Pos.Right(refreshBtn) + 1, Y = Pos.Top(signInTokenBtn) };

        deviceCodeFrame = new()
        {
            Title = "Device Code Sign-In",
            X = 0,
            Y = Pos.Bottom(signInTokenBtn) + 1,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            Visible = false,
        };

        deviceCodeValueLabel = new() { X = 1, Y = 0, Width = Dim.Fill(1), Text = string.Empty };
        deviceCodeMessageView = new()
        {
            X = 1,
            Y = 1,
            Width = Dim.Fill(1),
            Height = Dim.Fill(3),
        };
        copyCodeBtn = new() { Text = "Copy Code", X = 1, Y = Pos.AnchorEnd(1) };
        openUrlBtn = new() { Text = "Open Verification URL", X = Pos.Right(copyCodeBtn) + 1, Y = Pos.AnchorEnd(1) };
        cancelSignInBtn = new() { Text = "Cancel Sign-In", X = Pos.Right(openUrlBtn) + 1, Y = Pos.AnchorEnd(1) };
        deviceCodeFrame.Add(deviceCodeValueLabel, deviceCodeMessageView, copyCodeBtn, openUrlBtn, cancelSignInBtn);

        Add(accountFrame, signInMsBtn, signInMsDeviceBtn, signInGhBtn, signInTokenBtn, refreshBtn, signOutBtn, deviceCodeFrame);

        signInMsBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.SignInMicrosoftCommand.ExecuteAsync(null); };
        signInMsDeviceBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.SignInMicrosoftDeviceCodeCommand.ExecuteAsync(null); };
        signInGhBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.SignInGitHubCommand.ExecuteAsync(null); };
        signInTokenBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.SignInWithTokenCommand.ExecuteAsync(null); };
        refreshBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.RefreshCommand.ExecuteAsync(null); };
        signOutBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.SignOutCommand.ExecuteAsync(null); };
        copyCodeBtn.Accepting += (_, e) => { e.Handled = true; viewModel.CopyDeviceCodeCommand.Execute(null); };
        openUrlBtn.Accepting += (_, e) => { e.Handled = true; viewModel.OpenDeviceCodeUrlCommand.Execute(null); };
        cancelSignInBtn.Accepting += (_, e) => { e.Handled = true; viewModel.CancelActiveSignInCommand.Execute(null); };

        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Sync();
    }

    public string Tag => "account";
    public string TabTitle => "F4 Account";
    public View RootView => this;

    public Task ActivateAsync(object? parameter = null)
    {
        viewModel.Activate();
        appContext.Invoke(Sync);
        return Task.CompletedTask;
    }

    public void Deactivate() => viewModel.Deactivate();

    public Task RefreshAsync() => viewModel.RefreshCommand.ExecuteAsync(null);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        appContext.Invoke(Sync);

    private void Sync()
    {
        usernameLabel.Text = $"User:     {viewModel.UsernameText}";
        providerLabel.Text = viewModel.ProviderText;
        tenantLabel.Text = viewModel.TenantText;
        expirationLabel.Text = viewModel.ExpirationText;
        cachePathLabel.Text = viewModel.CachePathText;
        endpointLabel.Text = viewModel.ServiceUriText;

        if (environmentSelector is not null)
        {
            suppressEnvChange = true;
            environmentSelector.Value = viewModel.SelectedEnvironmentIndex;
            suppressEnvChange = false;
        }

        bool busy = viewModel.IsBusy;
        signInMsBtn.Enabled = !busy;
        signInMsDeviceBtn.Enabled = !busy;
        signInGhBtn.Enabled = !busy;
        signInTokenBtn.Enabled = !busy;
        refreshBtn.Enabled = !busy;
        signOutBtn.Enabled = !busy && viewModel.CanSignOut;

        deviceCodeFrame.Visible = viewModel.IsDeviceCodeVisible;
        deviceCodeValueLabel.Text = string.IsNullOrWhiteSpace(viewModel.DeviceCodeValue)
            ? string.Empty
            : $"Code: {viewModel.DeviceCodeValue}   URL: {viewModel.DeviceCodeVerificationUrl}";
        deviceCodeMessageView.SetText(viewModel.DeviceCodeMessage);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        base.Dispose(disposing);
    }
}
