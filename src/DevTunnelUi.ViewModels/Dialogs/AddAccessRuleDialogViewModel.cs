using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using DevTunnelUi.Core.Models;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels.Dialogs;

public sealed partial class AddAccessRuleDialogViewModel : ObservableValidator
{
    public AddAccessRuleDialogViewModel()
    {
        EntryTypes =
        [
            TunnelAccessControlEntryType.Anonymous,
            TunnelAccessControlEntryType.Organizations,
            TunnelAccessControlEntryType.Users,
            TunnelAccessControlEntryType.Groups,
        ];

        SelectedEntryTypeIndex = 0;
        SubjectsText = string.Empty;
        Organization = string.Empty;
        AllowConnect = true;
        ValidationMessage = string.Empty;
    }

    public IReadOnlyList<TunnelAccessControlEntryType> EntryTypes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedEntryType))]
    [NotifyPropertyChangedFor(nameof(ShowSubjectFields))]
    public partial int SelectedEntryTypeIndex { get; set; }

    public TunnelAccessControlEntryType SelectedEntryType =>
        SelectedEntryTypeIndex >= 0 && SelectedEntryTypeIndex < EntryTypes.Count
            ? EntryTypes[SelectedEntryTypeIndex]
            : TunnelAccessControlEntryType.Anonymous;

    public bool ShowSubjectFields => SelectedEntryType != TunnelAccessControlEntryType.Anonymous;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [CustomValidation(typeof(AddAccessRuleDialogViewModel), nameof(ValidateSubjects))]
    public partial string SubjectsText { get; set; }

    [ObservableProperty]
    public partial string Organization { get; set; }

    [ObservableProperty]
    public partial bool AllowConnect { get; set; }

    [ObservableProperty]
    public partial bool AllowHost { get; set; }

    [ObservableProperty]
    public partial bool AllowManage { get; set; }

    [ObservableProperty]
    public partial bool AllowInspect { get; set; }

    [ObservableProperty]
    public partial bool IsDeny { get; set; }

    [ObservableProperty]
    public partial string ValidationMessage { get; set; }

    public static ValidationResult? ValidateSubjects(string? value, ValidationContext context)
    {
        AddAccessRuleDialogViewModel vm = (AddAccessRuleDialogViewModel)context.ObjectInstance;
        if (vm.SelectedEntryType == TunnelAccessControlEntryType.Anonymous)
        {
            return ValidationResult.Success;
        }

        return !string.IsNullOrWhiteSpace(value)
            ? ValidationResult.Success
            : new ValidationResult($"Enter at least one subject for {vm.SelectedEntryType} rules.");
    }

    public bool ValidateAndReport()
    {
        ValidateAllProperties();
        ValidationMessage = HasErrors
            ? string.Join(" ", GetErrors().Select(e => e.ErrorMessage))
            : string.Empty;
        return !HasErrors;
    }

    public AccessRuleInput BuildInput()
    {
        List<string> scopes = [];
        if (AllowConnect) scopes.Add(TunnelAccessScopes.Connect);
        if (AllowHost) scopes.Add(TunnelAccessScopes.Host);
        if (AllowManage) scopes.Add(TunnelAccessScopes.Manage);
        if (AllowInspect) scopes.Add(TunnelAccessScopes.Inspect);
        if (scopes.Count == 0) scopes.Add(TunnelAccessScopes.Connect);

        string[] subjects = SelectedEntryType == TunnelAccessControlEntryType.Anonymous
            ? []
            : (SubjectsText ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new AccessRuleInput
        {
            EntryType = SelectedEntryType,
            Subjects = subjects,
            Scopes = scopes,
            Organization = string.IsNullOrWhiteSpace(Organization) ? null : Organization.Trim(),
            IsDeny = IsDeny,
        };
    }
}
