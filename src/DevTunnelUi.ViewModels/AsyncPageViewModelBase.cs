using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;

namespace DevTunnelUi.ViewModels;

/// <summary>
/// AOT-safe base ViewModel providing TTL-cached auto-loading, in-flight request deduplication,
/// cancellable refresh, and reactive messenger subscriptions for account, settings, and network changes.
/// </summary>
public abstract partial class AsyncPageViewModelBase
    : ObservableObject,
      IRecipient<AccountSessionChangedMessage>,
      IRecipient<SettingsChangedMessage>,
      IRecipient<NetworkReconnectedMessage>
{
    private readonly SemaphoreSlim loadGate = new(1, 1);
    private readonly TimeProvider timeProvider;
    private DateTimeOffset? lastLoadedUtc;

    protected AsyncPageViewModelBase(
        IUiDispatcher dispatcher,
        IMessenger messenger,
        TimeProvider? timeProvider = null)
    {
        Dispatcher = dispatcher;
        Messenger = messenger;
        this.timeProvider = timeProvider ?? TimeProvider.System;

        LastUpdatedText = string.Empty;

        Messenger.Register<AccountSessionChangedMessage>(this);
        Messenger.Register<SettingsChangedMessage>(this);
        Messenger.Register<NetworkReconnectedMessage>(this);
    }

    protected IUiDispatcher Dispatcher { get; }

    protected IMessenger Messenger { get; }

    protected virtual TimeSpan CacheDuration => TimeSpan.FromMinutes(2);

    protected virtual bool RequiresAuthentication => false;

    public bool IsActiveView { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool HasLoadedOnce { get; set; }

    [ObservableProperty]
    public partial string LastUpdatedText { get; set; }

    public Task ActivateAsync(object? parameter = null, CancellationToken cancellationToken = default) =>
        OnNavigatedToAsync(parameter, cancellationToken);

    public void Deactivate() => OnNavigatedFrom();

    public async Task OnNavigatedToAsync(object? parameter = null, CancellationToken cancellationToken = default)
    {
        IsActiveView = true;
        OnActivated();

        bool handled = await HandleNavigationParameterAsync(parameter, cancellationToken);
        if (!handled)
        {
            await EnsureLoadedAsync(forceRefresh: false, cancellationToken);
        }
    }

    public void OnNavigatedFrom()
    {
        IsActiveView = false;
        RefreshCancelCommand.Execute(null);
        OnDeactivated();
    }

    [RelayCommand(IncludeCancelCommand = true)]
    public Task RefreshAsync(CancellationToken cancellationToken = default) =>
        EnsureLoadedAsync(forceRefresh: true, cancellationToken);

    public async Task EnsureLoadedAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (!forceRefresh
            && HasLoadedOnce
            && lastLoadedUtc is { } loadedAt
            && (timeProvider.GetUtcNow() - loadedAt) < CacheDuration)
        {
            return;
        }

        if (!await loadGate.WaitAsync(0, cancellationToken))
        {
            return;
        }

        IsBusy = true;
        try
        {
            bool succeeded = await LoadDataAsync(cancellationToken);
            if (succeeded && !cancellationToken.IsCancellationRequested)
            {
                HasLoadedOnce = true;
                lastLoadedUtc = timeProvider.GetUtcNow();
                LastUpdatedText = $"Updated {timeProvider.GetLocalNow():t}";
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when user cancels or navigates away.
        }
        finally
        {
            IsBusy = false;
            loadGate.Release();
        }
    }

    public void InvalidateCache()
    {
        lastLoadedUtc = null;
    }

    protected abstract Task<bool> LoadDataAsync(CancellationToken cancellationToken);

    protected virtual Task<bool> HandleNavigationParameterAsync(object? parameter, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    protected virtual void OnActivated() { }

    protected virtual void OnDeactivated() { }

    protected virtual void OnSignedOut()
    {
        lastLoadedUtc = null;
        HasLoadedOnce = false;
        LastUpdatedText = string.Empty;
    }

    protected virtual void OnAccountSessionChanged(AccountSessionChangedMessage message) { }

    protected virtual void OnSettingsChanged(AppSettings settings) { }

    public void Receive(AccountSessionChangedMessage message)
    {
        InvalidateCache();
        Dispatcher.TryEnqueue(() =>
        {
            if (!message.IsSignedIn)
            {
                OnSignedOut();
            }

            OnAccountSessionChanged(message);

            if (IsActiveView && (message.IsSignedIn || !RequiresAuthentication))
            {
                _ = EnsureLoadedAsync(forceRefresh: true);
            }
        });
    }

    public void Receive(SettingsChangedMessage message)
    {
        Dispatcher.TryEnqueue(() => OnSettingsChanged(message.Settings));
    }

    public void Receive(NetworkReconnectedMessage message)
    {
        InvalidateCache();
        Dispatcher.TryEnqueue(() =>
        {
            if (IsActiveView)
            {
                _ = EnsureLoadedAsync(forceRefresh: true);
            }
        });
    }
}
