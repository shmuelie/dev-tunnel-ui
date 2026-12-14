using System.Diagnostics;
using DevTunnelUi.Core.Diagnostics;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace DevTunnelUi.App.Services;

public sealed class ToastNotificationService : IDisposable
{
    private readonly TraceSourceRingBuffer traceBuffer;
    private bool registered;
    private Action? onActivated;

    public ToastNotificationService(TraceSourceRingBuffer traceBuffer)
    {
        this.traceBuffer = traceBuffer;
    }

    public void Initialize(Action onNotificationActivated)
    {
        onActivated = onNotificationActivated;
        try
        {
            AppNotificationManager manager = AppNotificationManager.Default;
            manager.NotificationInvoked += OnNotificationInvoked;
            manager.Register();
            registered = true;
        }
        catch (Exception ex)
        {
            traceBuffer.Log(TraceEventType.Verbose, "Toast", $"Toast registration unavailable in current launch context: {ex.Message}");
            registered = false;
        }
    }

    public void Show(string title, string message)
    {
        if (!registered)
        {
            return;
        }

        try
        {
            AppNotificationBuilder builder = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message);

            Uri? logoUri = ResolveAppLogoUri();
            if (logoUri is not null)
            {
                builder.SetAppLogoOverride(logoUri, AppNotificationImageCrop.Default);
            }

            AppNotification notification = builder.BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            traceBuffer.Log(TraceEventType.Verbose, "Toast", $"Unable to display toast: {ex.Message}");
        }
    }

    private static Uri? ResolveAppLogoUri()
    {
        string assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets");
        string preferred = Path.Combine(assetsDir, "AppLogo.png");
        if (File.Exists(preferred))
        {
            return new Uri(preferred);
        }

        string fallback = Path.Combine(assetsDir, "Square150x150Logo.png");
        return File.Exists(fallback) ? new Uri(fallback) : null;
    }

    public void Dispose()
    {
        if (!registered)
        {
            return;
        }

        try
        {
            AppNotificationManager.Default.NotificationInvoked -= OnNotificationInvoked;
            AppNotificationManager.Default.Unregister();
        }
        catch
        {
            // Ignore shutdown unregistration errors.
        }

        registered = false;
    }

    private void OnNotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) =>
        onActivated?.Invoke();
}
