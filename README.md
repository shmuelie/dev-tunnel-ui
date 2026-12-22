# DevTunnel UI

A native **WinUI 3 + System Tray** desktop companion for **Microsoft Dev Tunnels**, built directly on the official [`DevTunnelsTeam`](https://www.nuget.org/profiles/DevTunnelsTeam) .NET NuGet SDK (`Microsoft.DevTunnels.Contracts`, `Microsoft.DevTunnels.Management`, `Microsoft.DevTunnels.Connections`) with no subprocess wrapper around `devtunnel.exe`.

**[Documentation](https://shmuelie.github.io/dev-tunnel-ui/)** · **[Privacy Policy](https://shmuelie.github.io/dev-tunnel-ui/PRIVACY.html)** · **[Security Policy](SECURITY.md)** · **[Changelog](CHANGELOG.md)**

## How It Works

- **Authentication (`DevTunnelUi.Core`)**: Uses MSAL + Windows Account Manager (`Microsoft.Identity.Client.Broker`) anchored to the WinUI 3 `MainWindow` HWND, with the same Entra public client ID as `devtunnel.exe` (`c0df98ca-23b4-4bce-bb9f-72039b28d3a5`). Shares the unvirtualized `%USERPROFILE%\AppData\Local\DevTunnels` DPAPI token cache with the `devtunnel` CLI by default (toggleable to app-isolated in Settings), plus GitHub OAuth device-code sign-in and direct `tunnel` JWT token support.
- **Management & Sessions**: Calls `TunnelManagementClient` for tunnel/port/ACL CRUD, cluster recommendations, and user limits, and runs `TunnelRelayTunnelHost` / `TunnelRelayTunnelClient` in-process with auto-reconnect, live `RefreshPortsAsync`, `TraceSource` diagnostics, and graceful `DisposeAsync()` on Quit.
- **System Tray & Shell (`DevTunnelUi.App`)**: Uses `H.NotifyIcon.WinUI` (`TaskbarIcon`) with status-aware icons, hide-on-close, single-instance activation (`AppInstance`), optional Windows StartupTask, Windows App SDK toast notifications (`AppNotificationManager`), extended custom Mica title bar with live environment/network/session/account status, `NetworkHelper` reconnect syncing, and Native AOT-safe `CommunityToolkit.WinUI.*` controls (`SettingsCard`, `SettingsExpander`, `GridSplitter`, `Segmented`, `WrapPanel`, `MetadataControl`, `Implicit` animations).

## Layout

| Path | Description |
|------|-------------|
| `src/DevTunnelUi.Core/` | Auth (MSAL WAM + GitHub + token), Management wrapper, in-process Host/Client session supervisor, settings, and diagnostics |
| `src/DevTunnelUi.ViewModels/` | WinUI-free `CommunityToolkit.Mvvm` ViewModels (C# 14 partial `[ObservableProperty]`, `[RelayCommand]`, `AsyncPageViewModelBase` 2-minute TTL caching & in-flight deduplication, explicit `IMessenger` registration, and zero-reflection `ValidatableDialogViewModel`) |
| `src/DevTunnelUi.App/` | WinUI 3 Mica dashboard with extended title bar, global tunnel search, compiled `{x:Bind}` / `ItemsRepeater`, AOT-safe Windows Community Toolkit controls, system tray icon/menu, dialogs, and single-project MSIX manifest |
| `tests/DevTunnelUi.Tests/` | xUnit v3 tests for auth, management, access control, session lifecycle, ViewModels, and dialog validation |
| `packaging/Build-Msix.ps1` | Standalone MSIX & `.msixbundle` build/signing/registration script |

## Prerequisites

- Windows 10 (19041+) or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Visual Studio 2026 (MSBuild 18) with the **Windows application development** / MSIX packaging workload, **Desktop development with C++** (x64 + ARM64 MSVC build tools for Native AOT Release builds), and Windows 11 SDK

## Building, Testing & Packaging

```powershell
# Run unit tests (Core + ViewModels + dialog validation)
dotnet test tests\DevTunnelUi.Tests\DevTunnelUi.Tests.csproj -p:Platform=x64 -c Release

# Build Native AOT Release MSIX packages + .appxsym symbols (x64, arm64, or both + .msixbundle)
.\packaging\Build-Msix.ps1 -Platform x64
.\packaging\Build-Msix.ps1 -Platform both -Bundle

# Register the Release x64 Native AOT layout for local development
.\packaging\Build-Msix.ps1 -Platform x64 -Register
```

## License

[MIT](LICENSE)
