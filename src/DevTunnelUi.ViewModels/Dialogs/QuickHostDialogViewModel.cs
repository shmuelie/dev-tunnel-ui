using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using DevTunnelUi.ViewModels.Abstractions;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels.Dialogs;

public sealed partial class QuickHostDialogViewModel : ObservableValidator
{
    public QuickHostDialogViewModel(string defaultProtocol = TunnelProtocol.Auto)
    {
        ProtocolChoices = [TunnelProtocol.Auto, TunnelProtocol.Http, TunnelProtocol.Https, "ssh"];
        PortsText = "5000";
        TunnelName = string.Empty;
        ValidationMessage = string.Empty;

        int idx = 0;
        for (int i = 0; i < ProtocolChoices.Count; i++)
        {
            if (string.Equals(ProtocolChoices[i], defaultProtocol, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }

        SelectedProtocolIndex = idx;
    }

    public IReadOnlyList<string> ProtocolChoices { get; }

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Enter at least one local port number (1-65535).")]
    [CustomValidation(typeof(QuickHostDialogViewModel), nameof(ValidatePorts))]
    public partial string PortsText { get; set; }

    [ObservableProperty]
    public partial int SelectedProtocolIndex { get; set; }

    [ObservableProperty]
    public partial string TunnelName { get; set; }

    [ObservableProperty]
    public partial bool AllowAnonymous { get; set; }

    [ObservableProperty]
    public partial string ValidationMessage { get; set; }

    public static ValidationResult? ValidatePorts(string? value, ValidationContext context)
    {
        ushort[] parsed = ParsePortList(value);
        return parsed.Length > 0
            ? ValidationResult.Success
            : new ValidationResult("Enter at least one valid port number between 1 and 65535.");
    }

    public static ushort[] ParsePortList(string? text) =>
        (text ?? string.Empty)
            .Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => ushort.TryParse(s, out ushort p) && p > 0 ? p : (ushort)0)
            .Where(p => p > 0)
            .Distinct()
            .ToArray();

    public bool ValidateAndReport()
    {
        ValidateAllProperties();
        ValidationMessage = HasErrors
            ? string.Join(" ", GetErrors().Select(e => e.ErrorMessage))
            : string.Empty;
        return !HasErrors;
    }

    public QuickHostResult BuildResult() => new(
        ParsePortList(PortsText),
        SelectedProtocolIndex >= 0 && SelectedProtocolIndex < ProtocolChoices.Count
            ? ProtocolChoices[SelectedProtocolIndex]
            : TunnelProtocol.Auto,
        string.IsNullOrWhiteSpace(TunnelName) ? null : TunnelName.Trim(),
        AllowAnonymous);
}
