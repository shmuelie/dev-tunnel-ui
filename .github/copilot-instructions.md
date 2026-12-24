# DevTunnel UI — Copilot Instructions

## Project Overview

DevTunnel UI is a native **WinUI 3 + System Tray** companion for Microsoft Dev Tunnels, built directly on `Microsoft.DevTunnels.{Contracts,Management,Connections}` without wrapping `devtunnel.exe`.

## Solution Layout

- `src/DevTunnelUi.Core/` — Auth (MSAL WAM + GitHub device code + direct token), `TunnelManagementClient` wrapper, in-process Host/Client session supervisor, SSH services (`DtsshService`, `DtsshProxyBridge`, `SshConfigFileEditor`, `LocalSshServerService`, `UserModeSshServerManager`, `SshHostSetupSnippetBuilder`), settings persistence, and `TraceSource` diagnostics. Must remain WinUI-free with `<IsAotCompatible>true</IsAotCompatible>`, `<EnableAotAnalyzer>true</EnableAotAnalyzer>`, and `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`.
- `src/DevTunnelUi.ViewModels/` — WinUI-free `CommunityToolkit.Mvvm` ViewModels (C# 14 `partial` `[ObservableProperty]`, `[RelayCommand]`, `AsyncPageViewModelBase` 2-minute TTL caching + `SemaphoreSlim` deduplication, `StartupAutoHostCoordinator`, `SshHostViewModel`, `SshConfigViewModel`, explicit `IMessenger` registration, zero-reflection `ValidatableDialogViewModel`). Must remain AOT- and trim-analyzer clean.
- `src/DevTunnelUi.App/` — WinUI 3 single-project MSIX app (`PublishAot=true` / `PublishTrimmed=true` in `Release`, JIT in `Debug`, AOT/trim analyzers enabled, shared `TrimmerRoots.xml`), extended Mica title bar with compiled `{x:Bind}`, AOT-safe `CommunityToolkit.WinUI.*` controls (`SettingsControls`, `Sizers`, `Primitives`, `Segmented`, `MetadataControl`, `Extensions`, `Animations`, `Helpers`), `H.NotifyIcon.WinUI` system tray, single-instance activation, StartupTask, and Windows App SDK toast notifications.
- `src/DevTunnelUi.Proxy/` — Native AOT console OpenSSH `ProxyCommand` helper (`DevTunnelUi.Proxy.exe`, exposed via MSIX `uap5:AppExecutionAlias` `devtunnelui-ssh.exe`), sharing `DevTunnelUi.App/TrimmerRoots.xml`.
- `src/DevTunnelUi.Dsc/` — Native AOT Microsoft DSC v3 resource host (`DevTunnelUi.Dsc.exe`, exposed via MSIX `uap5:AppExecutionAlias` `devtunnelui-dsc.exe`, `JsonSerializerIsReflectionEnabledByDefault=false`) built on `Shmuelie.Dsc.Hosting` + `Shmuelie.Dsc.SchemaGen` with committed `Manifests/*.dsc.resource.json` packaged at the MSIX root.
- `tests/DevTunnelUi.Tests/` — xUnit v3 unit tests covering `Core` and `ViewModels` (do not add a project reference to `DevTunnelUi.App`).
- `docs/` — DocFX `modern` documentation site (pinned in `.config/dotnet-tools.json`, deployed via `.github/workflows/pages.yml`).
- `packaging/` — `Build-Msix.ps1` (builds `DevTunnelUi.Proxy.exe`, `DevTunnelUi.Dsc.exe`, `x64` / `arm64` MSIX packages, publish-PDB `.appxsym` archives, and `.msixbundle`) and `Verify-Msix.ps1`.
- `store/` & `scripts/` — Canonical Microsoft Store listing metadata (`store/listing.json`, Draft 2020-12 `store/listing.schema.json`), artwork (`store/assets/`), live-captured WinUI 3 screenshots (`store/screenshots/`), compliant MP4 trailer (`store/trailers/`), plain-text release notes (`store/release-notes/`), and cross-PowerShell (PS 7 + PS 5.1) Store automation scripts (`New-StoreAssets.ps1`, `New-StoreScreenshots.ps1`, `New-StoreTrailers.ps1`, `New-StoreReleaseNotes.ps1`, `Test-StoreListing.ps1`, `Build-StoreSubmissionBundle.ps1`, and `scripts/Ci/Submit-MicrosoftStore.mjs` + `.test.mjs`).

## Key Commands

```powershell
# Unit tests
dotnet test tests\DevTunnelUi.Tests\DevTunnelUi.Tests.csproj -p:Platform=x64 -c Release

# Release Native AOT MSIX build (requires Visual Studio MSBuild + MSVC tools)
.\packaging\Build-Msix.ps1 -Configuration Release -Platform x64
.\packaging\Build-Msix.ps1 -Configuration Release -Platform both -Bundle

# Local loose-file registration
.\packaging\Build-Msix.ps1 -Configuration Release -Platform x64 -Register

# Documentation site (strict)
dotnet tool restore
dotnet docfx docs/docfx.json --warningsAsErrors
```

## Engineering Rules

- **Native AOT**: Use `System.Text.Json` source generation (`JsonSerializerContext`) and generic `JsonStringEnumConverter<TEnum>`. Avoid reflection-based validation (`ObservableValidator` / `DataAnnotations`), `ObservableRecipient.IsActive`, `AdvancedCollectionView`, `{Binding}`, and `DisplayMemberPath` (use `{x:Bind}`, typed `DataTemplate`, and `Segmented.SelectionChanged` / typed ViewModel properties instead). Never bind `ComboBox.ItemsSource` to `string[]` / `IReadOnlyList<string>` backed by an array (CsWinRT marshals `string[]` as `IPropertyValue` `StringArray`, throwing `E_INVALIDARG` under Native AOT — populate explicit `ComboBoxItem` children instead). Avoid `CommunityToolkit.Labs.WinUI.*` pre-release packages that target older TFMs or require non-NuGet.org feeds. Mark all WinRT/WinUI subclasses `partial` to avoid `CsWinRT1028`.
- **MSIX packaging**: `DevTunnelUi.App` requires Visual Studio MSBuild (not `dotnet msbuild`) for MSIX packaging tasks. Use `packaging/Build-Msix.ps1` for Release Native AOT builds so `vcvarsall.bat` (`amd64` / `amd64_arm64`) and real publish-dir `.appxsym` PDBs are handled consistently.
- **Central package versions**: All NuGet versions are managed in `Directory.Packages.props`.
