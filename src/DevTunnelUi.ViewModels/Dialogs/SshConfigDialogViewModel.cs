using CommunityToolkit.Mvvm.ComponentModel;
using DevTunnelUi.Core.Ssh;

namespace DevTunnelUi.ViewModels.Dialogs;

public sealed record SshConfigSaveResult(string HostAlias, string Snippet, bool CopyOnly);

public sealed partial class SshConfigDialogViewModel : ValidatableDialogViewModel
{
    private readonly IDtsshService dtsshService;
    private readonly string tunnelTarget;
    private readonly ushort port;
    private readonly string? executablePath;
    private readonly int? connectTimeoutSeconds;

    public SshConfigDialogViewModel(
        IDtsshService dtsshService,
        string defaultHostAlias,
        string tunnelTarget,
        ushort port,
        string configFilePath,
        string? executablePath = null,
        int? connectTimeoutSeconds = null)
    {
        this.dtsshService = dtsshService;
        this.tunnelTarget = tunnelTarget;
        this.port = port;
        this.executablePath = executablePath;
        this.connectTimeoutSeconds = connectTimeoutSeconds;

        ConfigFilePath = configFilePath;
        HostAlias = defaultHostAlias;
        UserName = string.Empty;
        PreviewSnippet = string.Empty;

        UpdatePreview();
    }

    public string ConfigFilePath { get; }

    [ObservableProperty]
    public partial string HostAlias { get; set; }

    [ObservableProperty]
    public partial string UserName { get; set; }

    [ObservableProperty]
    public partial string PreviewSnippet { get; set; }

    partial void OnHostAliasChanged(string value) => UpdatePreview();

    partial void OnUserNameChanged(string value) => UpdatePreview();

    protected override void ValidateAllProperties()
    {
        try
        {
            DtsshService.ValidateHostAlias(HostAlias);
            SetPropertyError(nameof(HostAlias), null);
        }
        catch (ArgumentException ex)
        {
            SetPropertyError(nameof(HostAlias), ex.Message);
        }

        if (!string.IsNullOrWhiteSpace(UserName) && UserName.Trim().Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            SetPropertyError(nameof(UserName), "Username cannot contain whitespace or control characters.");
        }
        else
        {
            SetPropertyError(nameof(UserName), null);
        }
    }

    public SshConfigSaveResult BuildResult(bool copyOnly = false)
    {
        string alias = DtsshService.ValidateHostAlias(HostAlias);
        string? user = string.IsNullOrWhiteSpace(UserName) ? null : UserName.Trim();
        string snippet = dtsshService.BuildSshConfigSnippet(
            alias,
            tunnelTarget,
            port,
            user,
            executablePath,
            connectTimeoutSeconds);
        return new SshConfigSaveResult(alias, snippet, copyOnly);
    }

    private void UpdatePreview()
    {
        try
        {
            string alias = DtsshService.ValidateHostAlias(HostAlias);
            string? user = string.IsNullOrWhiteSpace(UserName) ? null : UserName.Trim();
            PreviewSnippet = dtsshService.BuildSshConfigSnippet(
                alias,
                tunnelTarget,
                port,
                user,
                executablePath,
                connectTimeoutSeconds);
        }
        catch
        {
            PreviewSnippet = "# Enter a valid Host alias (letters, digits, '.', '_', '-') to preview.";
        }
    }
}
