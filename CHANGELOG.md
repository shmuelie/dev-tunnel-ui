# Changelog

All notable changes to DevTunnel UI will be documented in this file.

## [Unreleased]

## [1.2.0] - 2027-01-01

### Added
- Enforced SSH host tunnel access-control checks (`SshTunnelAccessEvaluator`): blocks anonymous tunnels from SSH hosting and startup auto-host (with a live `GetTunnelAsync` re-check and fail-closed multi-port evaluation), warns on shared authenticated tunnels, and adds one-click **Remove Anonymous Access** remediation (#104).
- Added SHA-256 SSH host key fingerprint display and one-click copy (`OpenSshHostKeyFingerprintReader`) for both user-mode `sshd` and Windows OpenSSH Server alongside client snippets in the desktop app and Terminal UI (#104).

### Changed
- Modernized the Windows notification area (system tray) context menu with a native WinUI 3 Fluent `MenuFlyout` featuring rounded corners, Segoe Fluent Icons, dynamic Light/Dark/High Contrast theme sync, per-monitor DPI scaling, and full keyboard and screen-reader accessibility (#88, #100).
- Refreshed all 7 Microsoft Store desktop screenshots and regenerated the overview trailer and thumbnail to reflect the latest UI and SSH host key fingerprint display (#103, #105). <!-- internal -->
- Added application screenshots and Microsoft Store / WinGet installation instructions to the documentation site and README, and linked `dtssh` references to `zhzy0077/dtssh` (#47, #77, #98, #99, #104). <!-- internal -->
- Updated SDK and runtime dependencies (`Microsoft.DevTunnels.Connections` 1.3.87, `Microsoft.Identity.Client` 4.94.0, `CommunityToolkit.WinUI.*` 8.3.261208, `Microsoft.Windows.SDK.BuildTools` 10.0.28000.3231, `Microsoft.Windows.CsWin32` 0.3.382) and reduced CI/release artifact retention with automatic PR cache cleanup (#89, #90, #92, #94, #96, #97, #101). <!-- internal -->

### Fixed
- Fixed a WinUI 3 startup crash in `TrayContextMenuHost` on desktop Windows caused by subscribing to `AccessibilitySettings.HighContrastChanged` without a UWP `CoreWindow` (#102).

## [1.1.0] - 2026-12-26

### Added
- Cross-platform `net10.0` support for `DevTunnelUi.Core`, `DevTunnelUi.ViewModels`, `DevTunnelUi.Dsc`, and `DevTunnelUi.Tests` with OS-guarded Windows APIs, macOS Keychain / Linux Secret Service token persistence, fail-closed in-memory headless Linux token caching (with explicit `AllowPlaintextTokenCache` `0600` opt-in), POSIX `0600` atomic file writes, and Windows/Linux/macOS CI testing (#40, #73).
- Cross-platform **Terminal UI (`src/DevTunnelUi.Tui`)** built on `Terminal.Gui` v2 for Windows, macOS, and Linux with full WinUI feature parity (Tunnels, Active Sessions, SSH config & host snippets, Account, Quotas & Logs, Settings), built-in `devtunnel-ui ssh-proxy` OpenSSH `ProxyCommand` subcommand, standalone Native AOT binaries (`win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-arm64`), and `.NET global tool` packaging (`DevTunnelUi.Tui` / `devtunnel-ui`) (#40).

### Changed
- Aligned Microsoft Store listing metadata (`store/listing.json`, closed Draft 2020-12 `store/listing.schema.json`), canonical kebab-case Partner Center artwork (`scripts/New-StoreAssets.ps1 -Scope All|Store|Msix`), authentic live-captured `1920×1080` WinUI 3 screenshots (`scripts/New-StoreScreenshots.ps1`), Partner Center-compliant overview MP4 trailer/thumbnail/WebVTT captions (`scripts/New-StoreTrailers.ps1`), cross-PowerShell release-notes/validator/delta-bundle scripts (`scripts/New-StoreReleaseNotes.ps1`, `scripts/Test-StoreListing.ps1`, `scripts/Build-StoreSubmissionBundle.ps1`), direct Partner Center Submission API automation (`scripts/Ci/Submit-MicrosoftStore.mjs`), and `Package.appxmanifest` (`mp:PhoneIdentity` + `uap17:UpdateWhileInUse=defer`) with the `shmuelie-microsoft-store` standard (#69). <!-- internal -->
- Removed internal implementation jargon (`WinUI 3`, `Native AOT`, `.NET SDK`, `self-contained`) and raw URLs from shopper-facing Microsoft Store copy, trailer assets, and release notes, and enforced hard-error jargon and URL validation in `scripts/Test-StoreListing.ps1` (#71). <!-- internal -->

## [1.0.0] - 2026-12-23

### Added
- Initial Microsoft Store release for Windows x64 and ARM64 with direct Microsoft Dev Tunnels integration, fast startup, and zero telemetry.
- Reproducible Partner Center Store listing artwork generator (`packaging/New-StoreAssets.ps1`), 7-size text-free artwork set under `store/assets/`, Store ID (`9NHFN4LMWL5M`) and package identity parity checks in `store/listing.json` / `packaging/Test-StoreListing.ps1`, and Partner Center identity + single-`<Application>` guards in `packaging/Verify-Msix.ps1` (#67). <!-- internal -->
- Tag-driven release workflow (`.github/workflows/release.yml`) producing Store `.msixupload` (dual-architecture `.msixbundle` + Native AOT `.appxsym` symbols), `SHA256SUMS.txt`, and SLSA build provenance attestation (#66). <!-- internal -->

### Changed
- Aligned `Package.appxmanifest` identity (`56889Shmuelie.DevTunnelUI`, Partner Center publisher GUID, `ProcessorArchitecture="neutral"`) and consolidated `devtunnelui-ssh.exe` and `devtunnelui-dsc.exe` App Execution Aliases under a single Microsoft Store-compliant `<Application>` element (with alias dispatch in `DevTunnelUi.Dsc.exe` forwarding SSH ProxyCommand invocations to `DevTunnelUi.Proxy.exe`) passing Windows App Certification Kit (WACK) (#67). <!-- internal -->

## [0.2.0] - 2026-12-22

### Added
- `AsyncPageViewModelBase` with 2-minute TTL caching, `SemaphoreSlim` in-flight deduplication, cancellable `RefreshCommand`, `LastUpdatedText`, `OnNavigatedTo`/`OnNavigatedFrom` parameterized navigation, and reactive `IMessenger` updates on sign-in/sign-out, settings changes, and network reconnects.
- Real-time Online/Offline connectivity indicator (`CommunityToolkit.WinUI.Helpers.NetworkHelper`) and automatic active-view refresh on offline-to-online transitions.
- Custom extended Mica title bar (`ExtendsContentIntoTitleBar`), global `NavigationView.AutoSuggestBox` tunnel search, and reusable `StatusBannerControl`.
- Native AOT-safe `CommunityToolkit.WinUI.*` (`8.2.251219`) UI upgrades: `SettingsCard` / `SettingsExpander` on Settings & Account, `GridSplitter` resizable panes on Tunnels & Diagnostics, `Segmented` filters (Owned/All tunnels, trace log severity), `WrapPanel` fluid action/summary strips, `MetadataControl`, `DispatcherQueueTimer.Debounce` tunnel filtering, and `Implicit` entrance animations.
- `EnableAotAnalyzer` and `EnableTrimAnalyzer` across `Core`, `ViewModels`, and `App`.
- Optional `dtssh` OpenSSH `ProxyCommand` integration: `PATH`/custom executable detection and `--connect-timeout` setting in Settings (with CLI token cache interoperability hint), dedicated conditional **SSH (`dtssh`)** configuration view when `dtssh` is installed (listing/editing/removing `~/.ssh/config` `Host` entries with `%h`/`%p` OpenSSH tokens, Dev Tunnel quick-fill, live preview, and one-click terminal launch), plus `TunnelsPage` port actions.
- DocFX documentation site (`docs/` + `.github/workflows/pages.yml`) published to GitHub Pages with pinned `.config/dotnet-tools.json`, vector SVG navbar logo, dual favicons, Open Graph/Twitter Card social previews, canonical URLs, progressive Web Share, and root `PRIVACY.md` / `CHANGELOG.md` pages.
- Built-in Native AOT OpenSSH `ProxyCommand` helper (`DevTunnelUi.Proxy.exe`, exposed via MSIX `AppExecutionAlias` `devtunnelui-ssh.exe`) so `dtssh`-compatible SSH terminal launch and `~/.ssh/config` entries work out of the box with no separate `dtssh` install, with explicit custom-path override precedence (#42).
- Read-only Windows OpenSSH Server (`sshd`) readiness diagnostics (`ILocalSshServerService`, AOT-safe Win32 SCM & UAC split-token probes, `SshdConfigParser`, `OpenSshPublicKeyValidator`, `LocalSshSetupCommandBuilder`) and optional UAC-elevated setup launcher (`ILocalSshServerSetupLauncher`) with copyable PowerShell and Settings deep-link fallbacks (#37).
- Elevation-free user-mode local `sshd` hosting (`UserSshdConfigGenerator`, `IUserModeSshServerManager` / `UserModeSshServerManager`): generates a hardened loopback-only (`127.0.0.1`) per-user `sshd_config` and Ed25519 host key under `%LOCALAPPDATA%\DevTunnelUi\ssh\`, supervises `sshd.exe` inside a Windows `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` Job Object, streams stderr to `TraceSource`, and stops cleanly on app exit (#41).
- Startup auto-hosting for designated pinned tunnels (`PinnedTunnelEntry.AutoHostOnStartup`, `StartupAutoHostCoordinator` with per-tunnel failure isolation, user-mode `sshd` pre-start integration, and `NetworkReconnectedMessage` offline-startup retry) with toggles in **Settings** and **Tunnels** (#38).
- Unified always-visible **SSH** page with `Segmented` switching between guided **This Machine (Host)** setup (elevation-free user-mode `sshd` default + Windows `sshd` service diagnostics/UAC helpers, owner-only machine tunnel creation, port sync, startup auto-host toggle, and synchronized `dtssh` / `devtunnel` CLI / VS Code Remote-SSH client snippets) and **Remote Hosts (`dtssh`)** (`~/.ssh/config` editor) (#39).
- Microsoft DSC v3 configuration support powered by `Shmuelie.Dsc` (`1.2.1`): dedicated Native AOT `DevTunnelUi.Dsc.exe` (`devtunnelui-dsc.exe` MSIX `AppExecutionAlias`) with root `*.dsc.resource.json` manifests for `Shmuelie.DevTunnelUi/Settings`, `Shmuelie.DevTunnelUi/PinnedTunnel`, and `Shmuelie.DevTunnelUi/SshHostEntry` supporting CLI (`get`/`test`/`set`/`delete`/`export`/`schema`/`--what-if`) and JSON-RPC 2.0 transports with mutex-guarded atomic persistence (#56).

### Fixed
- Native AOT Release builds now root `Microsoft.DevTunnels.{Connections,Ssh,Ssh.Tcp}`, `System.Security.Cryptography.Cng`, and `System.Security.Cryptography.ECDiffieHellmanCng` (via `TrimmerRoots.xml`) and normalize null `Tunnel.Ports` before hosting (#43).
- Bounded initial-connect retries, immediate retry cancellation on non-transient runtime errors, retry error propagation to Active Sessions and tray warnings, and `ConnectionStatus`-aware badges/counts/actions across Tunnels, Active Sessions, and the system tray (#44).

## [0.1.0] - 2026-12-14

### Added
- Native WinUI 3 Mica dashboard (`DevTunnelUi.App`) with single-instance activation, `H.NotifyIcon.WinUI` system tray companion, Windows StartupTask support, and Windows App SDK toast notifications with app icon.
- Direct integration with the official `Microsoft.DevTunnels.{Contracts,Management,Connections}` (`1.3.85`) NuGet SDK — no `devtunnel.exe` subprocess wrapper.
- Authentication (`DevTunnelUi.Core`): MSAL + Windows Account Manager (WAM) anchored to the WinUI window HWND using the Dev Tunnels Entra public client ID, shared unvirtualized `devtunnel` CLI DPAPI token cache (toggleable to app-isolated), GitHub OAuth device-code sign-in, and direct tunnel access token support.
- Tunnel management & in-process sessions: CRUD for tunnels, forwarded ports, access control rules, scoped token minting, concurrent `TunnelRelayTunnelHost` and `TunnelRelayTunnelClient` supervision with auto-reconnect, live `RefreshPortsAsync`, and graceful `DisposeAsync` on exit.
- WinUI-free `DevTunnelUi.ViewModels` layer using `CommunityToolkit.Mvvm` source generators (C# 14 partial `[ObservableProperty]`, `[RelayCommand]`, `ObservableRecipient` + `WeakReferenceMessenger`, and `ObservableValidator` dialogs) with xUnit v3 tests.
- Standalone `packaging\Build-Msix.ps1` script for `x64` / `arm64` MSIX and `.msixbundle` packaging.
