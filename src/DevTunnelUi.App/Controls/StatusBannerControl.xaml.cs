using System.Windows.Input;
using DevTunnelUi.App.Converters;
using DevTunnelUi.ViewModels.Messages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Controls;

public sealed partial class StatusBannerControl : UserControl
{
    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(
        nameof(IsBusy),
        typeof(bool),
        typeof(StatusBannerControl),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen),
        typeof(bool),
        typeof(StatusBannerControl),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(StatusBannerControl),
        new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message),
        typeof(string),
        typeof(StatusBannerControl),
        new PropertyMetadata(string.Empty, OnVisualPropertyChanged));

    public static readonly DependencyProperty SeverityProperty = DependencyProperty.Register(
        nameof(Severity),
        typeof(BannerSeverity),
        typeof(StatusBannerControl),
        new PropertyMetadata(BannerSeverity.Informational, OnVisualPropertyChanged));

    public static readonly DependencyProperty ShowAccountActionProperty = DependencyProperty.Register(
        nameof(ShowAccountAction),
        typeof(bool),
        typeof(StatusBannerControl),
        new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty OpenAccountCommandProperty = DependencyProperty.Register(
        nameof(OpenAccountCommand),
        typeof(ICommand),
        typeof(StatusBannerControl),
        new PropertyMetadata(null, OnVisualPropertyChanged));

    public StatusBannerControl()
    {
        InitializeComponent();
        SyncVisuals();
    }

    public bool IsBusy
    {
        get => (bool)GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public BannerSeverity Severity
    {
        get => (BannerSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public bool ShowAccountAction
    {
        get => (bool)GetValue(ShowAccountActionProperty);
        set => SetValue(ShowAccountActionProperty, value);
    }

    public ICommand? OpenAccountCommand
    {
        get => (ICommand?)GetValue(OpenAccountCommandProperty);
        set => SetValue(OpenAccountCommandProperty, value);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatusBannerControl control)
        {
            control.SyncVisuals();
        }
    }

    private void SyncVisuals()
    {
        BusyBar.Visibility = IsBusy ? Visibility.Visible : Visibility.Collapsed;
        BannerInfoBar.IsOpen = IsOpen;
        BannerInfoBar.Title = Title ?? string.Empty;
        BannerInfoBar.Message = Message ?? string.Empty;
        BannerInfoBar.Severity = XamlBind.ToInfoBarSeverity(Severity);
        AccountActionButton.Command = OpenAccountCommand;
        AccountActionButton.Visibility = ShowAccountAction ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BannerInfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (IsOpen)
        {
            IsOpen = false;
        }
    }
}
