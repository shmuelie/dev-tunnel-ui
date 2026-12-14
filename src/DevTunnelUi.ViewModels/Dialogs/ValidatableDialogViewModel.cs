using System.Collections;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DevTunnelUi.ViewModels.Dialogs;

/// <summary>
/// Zero-reflection, Native AOT-safe base class for validatable dialog ViewModels.
/// </summary>
public abstract partial class ValidatableDialogViewModel : ObservableObject, INotifyDataErrorInfo
{
    private readonly Dictionary<string, string> errors = new(StringComparer.Ordinal);

    protected ValidatableDialogViewModel()
    {
        ValidationMessage = string.Empty;
    }

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    [ObservableProperty]
    public partial string ValidationMessage { get; set; }

    public bool HasErrors => errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName)
    {
        if (string.IsNullOrEmpty(propertyName))
        {
            return errors.Values.ToArray();
        }

        return errors.TryGetValue(propertyName, out string? error)
            ? new[] { error }
            : Array.Empty<string>();
    }

    public bool ValidateAndReport()
    {
        ValidateAllProperties();
        ValidationMessage = HasErrors
            ? string.Join(" ", errors.Values)
            : string.Empty;
        return !HasErrors;
    }

    protected abstract void ValidateAllProperties();

    protected void SetPropertyError(string propertyName, string? errorMessage)
    {
        bool hadErrors = HasErrors;
        bool changed;

        if (string.IsNullOrWhiteSpace(errorMessage))
        {
            changed = errors.Remove(propertyName);
        }
        else if (!errors.TryGetValue(propertyName, out string? existing) || !string.Equals(existing, errorMessage, StringComparison.Ordinal))
        {
            errors[propertyName] = errorMessage;
            changed = true;
        }
        else
        {
            changed = false;
        }

        if (changed)
        {
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
            if (hadErrors != HasErrors)
            {
                OnPropertyChanged(nameof(HasErrors));
            }
        }
    }
}
