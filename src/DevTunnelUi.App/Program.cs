using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using WinRT;

namespace DevTunnelUi.App;

public static class Program
{
    private const string InstanceKey = "Shmuelie.DevTunnelUi.MainInstance";

    [STAThread]
    public static void Main(string[] args)
    {
        ComWrappersSupport.InitializeComWrappers();

#if DEBUG
        bool skipRedirection = Services.DemoScreenshotHarness.TryGetOutputDirectory(args) is not null;
        if (skipRedirection || !DecideRedirection())
#else
        if (!DecideRedirection())
#endif
        {
            Application.Start(_ =>
            {
                DispatcherQueueSynchronizationContext context = new(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
        }
    }

    private static bool DecideRedirection()
    {
        try
        {
            AppActivationArguments activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            AppInstance keyInstance = AppInstance.FindOrRegisterForKey(InstanceKey);
            if (!keyInstance.IsCurrent)
            {
                keyInstance.RedirectActivationToAsync(activationArgs).AsTask().GetAwaiter().GetResult();
                return true;
            }

            keyInstance.Activated += OnActivated;
        }
        catch
        {
            // Unpackaged/dev runs without Windows App SDK lifecycle registration proceed normally.
        }

        return false;
    }

    private static void OnActivated(object? sender, AppActivationArguments args)
    {
        App.NotifySecondInstanceActivated();
    }
}
