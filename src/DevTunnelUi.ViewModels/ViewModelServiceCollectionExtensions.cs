using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace DevTunnelUi.ViewModels;

public static class ViewModelServiceCollectionExtensions
{
    public static IServiceCollection AddDevTunnelViewModels(this IServiceCollection services)
    {
        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<StartupAutoHostCoordinator>();
        services.AddSingleton<TunnelsViewModel>();
        services.AddSingleton<SessionsViewModel>();
        services.AddSingleton<SshConfigViewModel>();
        services.AddSingleton<SshHostViewModel>();
        services.AddSingleton<AccountViewModel>();
        services.AddSingleton<DiagnosticsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        return services;
    }
}
