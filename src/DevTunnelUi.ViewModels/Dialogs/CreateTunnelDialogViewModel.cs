using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels.Dialogs;

public sealed record ClusterChoice(string DisplayName, string ClusterId);

public sealed partial class CreateTunnelDialogViewModel : ObservableValidator
{
    private readonly IDevTunnelManagementService managementService;

    public CreateTunnelDialogViewModel(
        IDevTunnelManagementService managementService,
        IReadOnlyList<ClusterDetails> clusters,
        string? recommendedClusterId,
        string defaultProtocol)
    {
        this.managementService = managementService;

        List<ClusterChoice> choices = [new("Auto (Recommended)", string.Empty)];
        foreach (ClusterDetails c in clusters)
        {
            string suffix = string.Equals(c.ClusterId, recommendedClusterId, StringComparison.OrdinalIgnoreCase)
                ? " (Recommended)"
                : string.Empty;
            choices.Add(new ClusterChoice($"{c.ClusterId} — {c.AzureLocation}{suffix}", c.ClusterId ?? string.Empty));
        }

        ClusterChoices = choices;
        ProtocolChoices = [TunnelProtocol.Auto, TunnelProtocol.Http, TunnelProtocol.Https, "ssh"];

        TunnelName = string.Empty;
        NameAvailabilityText = string.Empty;
        Description = string.Empty;
        LabelsText = string.Empty;
        InitialPortText = string.Empty;
        ExpirationHours = double.NaN;
        SelectedClusterIndex = 0;

        int protoIdx = 0;
        for (int i = 0; i < ProtocolChoices.Count; i++)
        {
            if (string.Equals(ProtocolChoices[i], defaultProtocol, StringComparison.OrdinalIgnoreCase))
            {
                protoIdx = i;
                break;
            }
        }

        SelectedProtocolIndex = protoIdx;
        ValidationMessage = string.Empty;
    }

    public IReadOnlyList<ClusterChoice> ClusterChoices { get; }
    public IReadOnlyList<string> ProtocolChoices { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckNameAvailabilityCommand))]
    public partial string TunnelName { get; set; }

    [ObservableProperty]
    public partial string NameAvailabilityText { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    public partial string LabelsText { get; set; }

    [ObservableProperty]
    public partial int SelectedClusterIndex { get; set; }

    [ObservableProperty]
    public partial double ExpirationHours { get; set; }

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [CustomValidation(typeof(CreateTunnelDialogViewModel), nameof(ValidateOptionalPort))]
    public partial string InitialPortText { get; set; }

    [ObservableProperty]
    public partial int SelectedProtocolIndex { get; set; }

    [ObservableProperty]
    public partial bool AllowAnonymous { get; set; }

    [ObservableProperty]
    public partial bool EnableInspection { get; set; }

    [ObservableProperty]
    public partial string ValidationMessage { get; set; }

    public bool CanCheckName => !string.IsNullOrWhiteSpace(TunnelName);

    public static ValidationResult? ValidateOptionalPort(string? value, ValidationContext context)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ValidationResult.Success;
        }

        return ushort.TryParse(value.Trim(), out ushort port) && port >= 1
            ? ValidationResult.Success
            : new ValidationResult("Initial port must be a number between 1 and 65535.");
    }

    public bool ValidateAndReport()
    {
        ValidateAllProperties();
        ValidationMessage = HasErrors
            ? string.Join(" ", GetErrors().Select(e => e.ErrorMessage))
            : string.Empty;
        return !HasErrors;
    }

    [RelayCommand(CanExecute = nameof(CanCheckName))]
    private async Task CheckNameAvailabilityAsync()
    {
        string name = TunnelName.Trim();
        NameAvailabilityText = "Checking...";
        try
        {
            bool available = await managementService.CheckNameAvailabilityAsync(name);
            NameAvailabilityText = available ? "Available" : "Already taken";
        }
        catch (Exception ex)
        {
            NameAvailabilityText = $"Check failed: {ex.Message}";
        }
    }

    public CreateTunnelRequest BuildRequest()
    {
        string[] labels = (LabelsText ?? string.Empty)
            .Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        string? clusterId = SelectedClusterIndex >= 0 && SelectedClusterIndex < ClusterChoices.Count
            ? ClusterChoices[SelectedClusterIndex].ClusterId
            : null;

        uint? expirationSeconds = !double.IsNaN(ExpirationHours) && ExpirationHours >= 1
            ? (uint)(ExpirationHours * 3600)
            : null;

        string protocol = SelectedProtocolIndex >= 0 && SelectedProtocolIndex < ProtocolChoices.Count
            ? ProtocolChoices[SelectedProtocolIndex]
            : TunnelProtocol.Auto;

        List<UpsertPortRequest> initialPorts = [];
        if (ushort.TryParse(InitialPortText?.Trim(), out ushort port) && port > 0)
        {
            initialPorts.Add(new UpsertPortRequest
            {
                PortNumber = port,
                Protocol = protocol,
                IsInspectionEnabled = EnableInspection ? true : null,
            });
        }

        return new CreateTunnelRequest
        {
            Name = string.IsNullOrWhiteSpace(TunnelName) ? null : TunnelName.Trim(),
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            ClusterId = string.IsNullOrWhiteSpace(clusterId) ? null : clusterId,
            Labels = labels,
            CustomExpirationSeconds = expirationSeconds,
            AllowAnonymous = AllowAnonymous,
            EnableInspection = EnableInspection,
            InitialPorts = initialPorts,
        };
    }
}
