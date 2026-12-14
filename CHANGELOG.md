# Changelog

All notable changes to DevTunnel UI will be documented in this file.

## [0.1.0] - 2026-12-14

### Added
- Native WinUI 3 Mica dashboard (`DevTunnelUi.App`) with single-instance activation, `H.NotifyIcon.WinUI` system tray companion, Windows StartupTask support, and Windows App SDK toast notifications with app icon.
- Direct integration with the official `Microsoft.DevTunnels.{Contracts,Management,Connections}` (`1.3.85`) NuGet SDK — no `devtunnel.exe` subprocess wrapper.
- Authentication (`DevTunnelUi.Core`): MSAL + Windows Account Manager (WAM) anchored to the WinUI window HWND using the Dev Tunnels Entra public client ID, shared unvirtualized `devtunnel` CLI DPAPI token cache (toggleable to app-isolated), GitHub OAuth device-code sign-in, and direct tunnel access token support.
- Tunnel management & in-process sessions: CRUD for tunnels, forwarded ports, access control rules, scoped token minting, concurrent `TunnelRelayTunnelHost` and `TunnelRelayTunnelClient` supervision with auto-reconnect, live `RefreshPortsAsync`, and graceful `DisposeAsync` on exit.
- WinUI-free `DevTunnelUi.ViewModels` layer using `CommunityToolkit.Mvvm` source generators (C# 14 partial `[ObservableProperty]`, `[RelayCommand]`, `ObservableRecipient` + `WeakReferenceMessenger`, and `ObservableValidator` dialogs) with xUnit v3 tests.
- Standalone `packaging\Build-Msix.ps1` script for `x64` / `arm64` MSIX and `.msixbundle` packaging.
