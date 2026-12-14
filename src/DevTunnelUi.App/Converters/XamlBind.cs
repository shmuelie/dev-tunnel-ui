using DevTunnelUi.ViewModels.Messages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Converters;

public static class XamlBind
{
    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility Collapsed(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static bool Not(bool value) => !value;

    public static InfoBarSeverity ToInfoBarSeverity(BannerSeverity severity) => severity switch
    {
        BannerSeverity.Success => InfoBarSeverity.Success,
        BannerSeverity.Warning => InfoBarSeverity.Warning,
        BannerSeverity.Error => InfoBarSeverity.Error,
        _ => InfoBarSeverity.Informational,
    };
}
