using Terminal.Gui.App;

namespace DevTunnelUi.Tui.Services;

internal sealed record PendingExternalCommand(string FileName, IReadOnlyList<string> Arguments, string DisplayCommand);

/// <summary>
/// Holds the active <see cref="IApplication"/> instance and coordinates safe marshalling and
/// clean suspend/resume cycles when launching interactive child terminal commands (such as <c>ssh</c>).
/// </summary>
internal sealed class TuiAppContext
{
    private readonly Lock sync = new();
    private IApplication? activeApp;
    private PendingExternalCommand? pendingCommand;

    public IApplication? ActiveApplication
    {
        get
        {
            lock (sync)
            {
                return activeApp;
            }
        }
    }

    public bool IsRunning => ActiveApplication is not null;

    public void Attach(IApplication app)
    {
        lock (sync)
        {
            activeApp = app;
        }
    }

    public void Detach()
    {
        lock (sync)
        {
            activeApp = null;
        }
    }

    public void Invoke(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        IApplication? app = ActiveApplication;
        if (app is not null)
        {
            app.Invoke(action);
        }
        else
        {
            action();
        }
    }

    public void RequestExternalCommand(string fileName, IReadOnlyList<string> arguments, string displayCommand)
    {
        lock (sync)
        {
            pendingCommand = new PendingExternalCommand(fileName, arguments, displayCommand);
        }

        ActiveApplication?.RequestStop();
    }

    public PendingExternalCommand? TakePendingExternalCommand()
    {
        lock (sync)
        {
            PendingExternalCommand? cmd = pendingCommand;
            pendingCommand = null;
            return cmd;
        }
    }

    public void RequestQuit()
    {
        lock (sync)
        {
            pendingCommand = null;
        }

        ActiveApplication?.RequestStop();
    }
}
