# DevTunnel UI

A native **WinUI 3 + System Tray** desktop companion and **cross-platform Terminal UI (`devtunnel-ui`)** for **Microsoft Dev Tunnels**, built directly on the official [`DevTunnelsTeam`](https://www.nuget.org/profiles/DevTunnelsTeam) .NET NuGet SDK (`Microsoft.DevTunnels.Contracts`, `Microsoft.DevTunnels.Management`, `Microsoft.DevTunnels.Connections`) with no subprocess wrapper around `devtunnel.exe`.

**[Documentation](https://shmuelie.github.io/dev-tunnel-ui/)** · **[Microsoft Store](https://apps.microsoft.com/detail/9NHFN4LMWL5M)** · **[Privacy Policy](https://shmuelie.github.io/dev-tunnel-ui/PRIVACY.html)** · **[Security Policy](https://shmuelie.github.io/dev-tunnel-ui/SECURITY.html)** · **[Changelog](CHANGELOG.md)**

## Installation

### Windows Desktop App (WinUI 3 + System Tray)

Install from the **[Microsoft Store](https://apps.microsoft.com/detail/9NHFN4LMWL5M)** or using Windows Package Manager (`winget`):

```powershell
winget install --id 9NHFN4LMWL5M --source msstore
```

Installing the MSIX package from the Microsoft Store or `winget` also registers the `devtunnelui-ssh.exe` OpenSSH `ProxyCommand` helper and `devtunnelui-dsc.exe` Microsoft DSC v3 resource host automatically.

### Cross-Platform Terminal UI (`devtunnel-ui`)

On Windows, macOS, and Linux, install the `.NET` global tool or download a standalone Native AOT archive from [GitHub Releases](https://github.com/shmuelie/dev-tunnel-ui/releases/latest):

```powershell
dotnet tool install -g DevTunnelUi.Tui
```

## How It Works

- **Authentication (`DevTunnelUi.Core`)**: Uses MSAL + Windows Account Manager (`Microsoft.Identity.Client.Broker`) on Windows, macOS Keychain, and Linux Secret Service, with the same Entra public client ID as `devtunnel` (`c0df98ca-23b4-4bce-bb9f-72039b28d3a5`). Shares the `devtunnel` CLI token cache by default (toggleable to app-isolated in Settings), defaults to device-code sign-in over SSH and headless terminals, fails closed to in-memory session storage on headless Linux without a keyring (with explicit opt-in to `0600` files), and supports GitHub OAuth device-code sign-in and direct `tunnel` JWT tokens.
- **Management & Sessions**: Calls `TunnelManagementClient` for tunnel/port/ACL CRUD, cluster recommendations, and user limits, and runs `TunnelRelayTunnelHost` / `TunnelRelayTunnelClient` in-process with auto-reconnect, bounded initial retries, startup auto-hosting for designated pinned tunnels, live `RefreshPortsAsync`, `TraceSource` diagnostics, and graceful `DisposeAsync()` on Quit.
- **Unified SSH Workspace & Built-In `ProxyCommand` (`DevTunnelUi.Proxy` / `DevTunnelUi.Tui`)**: Includes a Native AOT OpenSSH `ProxyCommand` helper (`devtunnelui-ssh.exe` on Windows MSIX and `devtunnel-ui ssh-proxy` cross-platform in the TUI) compatible with [`dtssh`](https://github.com/zhzy0077/dtssh) (`zhzy0077/dtssh`) with no separate install required, an `~/.ssh/config` editor for remote Dev Tunnels, and guided **This Machine (Host)** setup with owner-only access checks, SHA-256 host key fingerprints, and synchronized `dtssh` / `devtunnel` CLI / VS Code Remote-SSH client snippets.
- **Cross-Platform Terminal UI (`DevTunnelUi.Tui`)**: Powered by `Terminal.Gui` v2 on `.NET 10` for Windows, macOS, and Linux (including SSH, tmux/screen, WSL, and dev containers). Distributed both as standalone Native AOT binaries on GitHub Releases (`win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-arm64`) and as the `DevTunnelUi.Tui` .NET global tool (`dotnet tool install -g DevTunnelUi.Tui`).
- **System Tray & Shell (`DevTunnelUi.App`)**: Uses `H.NotifyIcon.WinUI` (`TaskbarIcon`) with status-aware icons, hide-on-close, single-instance activation (`AppInstance`), optional Windows StartupTask, Windows App SDK toast notifications (`AppNotificationManager`), extended custom Mica title bar with live environment/network/session/account status, `NetworkHelper` reconnect syncing, and Native AOT-safe `CommunityToolkit.WinUI.*` controls (`SettingsCard`, `SettingsExpander`, `GridSplitter`, `Segmented`, `WrapPanel`, `MetadataControl`, `Implicit` animations).

## Layout

| Path | Description |
|------|-------------|
| `src/DevTunnelUi.Core/` | Cross-platform `net10.0` auth (MSAL + WAM/Keychain/Secret Service + GitHub + token), Management wrapper, in-process Host/Client session supervisor, SSH (`dtssh` proxy bridge, local/user-mode `sshd`), settings, and diagnostics |
| `src/DevTunnelUi.ViewModels/` | Cross-platform `net10.0` `CommunityToolkit.Mvvm` ViewModels (`AsyncPageViewModelBase` 2-minute TTL caching, `StartupAutoHostCoordinator`, `SshHostViewModel`, `SshConfigViewModel`, explicit `IMessenger`, zero-reflection `ValidatableDialogViewModel`) |
| `src/DevTunnelUi.Tui/` | Cross-platform `Terminal.Gui` v2 Terminal UI (`devtunnel-ui`) with built-in `ssh-proxy` subcommand, Native AOT release binaries, and `.NET global tool` (`DevTunnelUi.Tui`) packaging |
| `src/DevTunnelUi.App/` | WinUI 3 Mica dashboard with extended title bar, global tunnel search, compiled `{x:Bind}` / `ItemsRepeater`, AOT-safe Windows Community Toolkit controls, system tray icon/menu, dialogs, and single-project MSIX manifest |
| `src/DevTunnelUi.Proxy/` | Native AOT console OpenSSH `ProxyCommand` helper (`DevTunnelUi.Proxy.exe` / MSIX `AppExecutionAlias` `devtunnelui-ssh.exe`) |
| `src/DevTunnelUi.Dsc/` | Native AOT Microsoft DSC v3 resource host (`DevTunnelUi.Dsc.exe` / MSIX `AppExecutionAlias` `devtunnelui-dsc.exe`) powered by `Shmuelie.Dsc` with root `*.dsc.resource.json` manifests |
| `tests/DevTunnelUi.Tests/` | Cross-platform xUnit v3 tests for auth, management, access control, session lifecycle, SSH/proxy/sshd, startup auto-host, TUI adapters, ViewModels, and dialog validation |
| `docs/` | DocFX `modern` documentation site published to GitHub Pages (pinned in `.config/dotnet-tools.json`) |
| `packaging/Build-Msix.ps1` | Standalone MSIX, `.appxsym`, & `.msixbundle` build/verification/registration script |

## Prerequisites

- **Terminal UI & Core/ViewModels/Tests (Windows, macOS, Linux):** [.NET 10 SDK](https://dotnet.microsoft.com/) (plus platform C/C++ linker tools for Native AOT publish)
- **WinUI 3 MSIX App (Windows):** Windows 10 (19041+) or Windows 11 and Visual Studio 2026 (MSBuild 18) with the **Windows application development** / MSIX packaging workload, **Desktop development with C++** (x64 + ARM64 MSVC build tools for Native AOT Release builds), and Windows 11 SDK

## Building, Testing & Packaging

```powershell
# Run cross-platform unit tests (Windows, macOS, Linux)
dotnet test tests/DevTunnelUi.Tests/DevTunnelUi.Tests.csproj -c Release

# Run the cross-platform Terminal UI from source
dotnet run --project src/DevTunnelUi.Tui/DevTunnelUi.Tui.csproj

# Publish standalone Native AOT TUI binary and pack the .NET global tool
dotnet publish src/DevTunnelUi.Tui/DevTunnelUi.Tui.csproj -c Release -r win-x64 -p:PublishAot=true
dotnet pack src/DevTunnelUi.Tui/DevTunnelUi.Tui.csproj -c Release

# Build Native AOT Release MSIX packages + .appxsym symbols (Windows)
.\packaging\Build-Msix.ps1 -Platform x64
.\packaging\Build-Msix.ps1 -Platform both -Bundle
```

## License

[MIT](LICENSE)
