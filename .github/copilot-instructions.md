# DevTunnel UI — Copilot Instructions

## Project Overview

DevTunnel UI is a native **WinUI 3 + System Tray** companion for Microsoft Dev Tunnels, built directly on `Microsoft.DevTunnels.{Contracts,Management,Connections}` without wrapping `devtunnel.exe`.

## Solution Layout

- `src/DevTunnelUi.Core/` — Auth (MSAL WAM + GitHub device code + direct token), `TunnelManagementClient` wrapper, in-process Host/Client session supervisor, settings persistence, and `TraceSource` diagnostics. Must remain WinUI-free and `<IsAotCompatible>true</IsAotCompatible>`.
- `src/DevTunnelUi.ViewModels/` — WinUI-free `CommunityToolkit.Mvvm` ViewModels (C# 14 `partial` `[ObservableProperty]`, `[RelayCommand]`, explicit `IMessenger` registration, zero-reflection `ValidatableDialogViewModel`). Must remain `<IsAotCompatible>true</IsAotCompatible>`.
- `src/DevTunnelUi.App/` — WinUI 3 single-project MSIX app (`PublishAot=true` / `PublishTrimmed=true` in `Release`, JIT in `Debug`), Mica UI with compiled `{x:Bind}`, `H.NotifyIcon.WinUI` system tray, single-instance activation, StartupTask, and Windows App SDK toast notifications.
- `tests/DevTunnelUi.Tests/` — xUnit v3 unit tests covering `Core` and `ViewModels` (do not add a project reference to `DevTunnelUi.App`).
- `packaging/Build-Msix.ps1` — Builds `x64` / `arm64` MSIX packages, publish-PDB `.appxsym` archives, and `.msixbundle`.

## Key Commands

```powershell
# Unit tests
dotnet test tests\DevTunnelUi.Tests\DevTunnelUi.Tests.csproj -p:Platform=x64 -c Release

# Release Native AOT MSIX build (requires Visual Studio MSBuild + MSVC tools)
.\packaging\Build-Msix.ps1 -Configuration Release -Platform x64
.\packaging\Build-Msix.ps1 -Configuration Release -Platform both -Bundle

# Local loose-file registration
.\packaging\Build-Msix.ps1 -Configuration Release -Platform x64 -Register
```

## Engineering Rules

- **Native AOT**: Use `System.Text.Json` source generation (`JsonSerializerContext`) and generic `JsonStringEnumConverter<TEnum>`. Avoid reflection-based validation or `ObservableRecipient.IsActive`. Mark all WinRT/WinUI subclasses `partial` to avoid `CsWinRT1028`.
- **MSIX packaging**: `DevTunnelUi.App` requires Visual Studio MSBuild (not `dotnet msbuild`) for MSIX packaging tasks. Use `packaging/Build-Msix.ps1` for Release Native AOT builds so `vcvarsall.bat` (`amd64` / `amd64_arm64`) and real publish-dir `.appxsym` PDBs are handled consistently.
- **Central package versions**: All NuGet versions are managed in `Directory.Packages.props`.
