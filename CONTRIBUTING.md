# Contributing to DevTunnel UI

Thank you for your interest in contributing to **DevTunnel UI**!

## Prerequisites

- **Cross-platform (`Core`, `ViewModels`, `Tui`, `Dsc`, `Tests`):** [.NET 10 SDK](https://dotnet.microsoft.com/) (pinned in `global.json`) on Windows, macOS, or Linux (plus `clang` and `zlib1g-dev` on Linux for Native AOT publishing).
- **Windows WinUI 3 MSIX App (`DevTunnelUi.App`):** Windows 10 (19041+) or Windows 11 and Visual Studio 2026 (MSBuild 18) with the components listed in `.vsconfig`:
  - **Windows application development** / MSIX packaging workload
  - **Desktop development with C++** (x64 + ARM64 MSVC build tools for Native AOT Release builds)
  - Windows 11 SDK (`10.0.26100.0`)

## Building and Testing

```powershell
# Run unit tests on Windows, macOS, or Linux
dotnet test tests/DevTunnelUi.Tests/DevTunnelUi.Tests.csproj -c Release

# Run or publish the cross-platform Terminal UI (DevTunnelUi.Tui)
dotnet run --project src/DevTunnelUi.Tui/DevTunnelUi.Tui.csproj
dotnet pack src/DevTunnelUi.Tui/DevTunnelUi.Tui.csproj -c Release
dotnet publish src/DevTunnelUi.Tui/DevTunnelUi.Tui.csproj -c Release -r linux-x64 -p:PublishAot=true

# Build Native AOT Release MSIX packages + .appxsym symbols (Windows)
.\packaging\Build-Msix.ps1 -Platform x64
.\packaging\Build-Msix.ps1 -Platform both -Bundle

# Build a fast non-AOT Debug MSIX and register locally for development (Windows)
.\packaging\Build-Msix.ps1 -Configuration Debug -Platform x64 -Register
```

## Architecture & Coding Guidelines

- Keep `DevTunnelUi.Core` and `DevTunnelUi.ViewModels` free of WinUI (`Microsoft.UI.Xaml`) dependencies so business logic and ViewModels remain unit-testable via `dotnet test`.
- Keep both libraries AOT-compatible (`<IsAotCompatible>true</IsAotCompatible>`): use `System.Text.Json` source generation (`JsonSerializerContext`), avoid reflection-based validation or serialization, and verify zero `IL2xxx`/`IL3xxx` warnings.
- Use C# 14 `partial` `[ObservableProperty]` properties and compiled `{x:Bind}` in XAML views; mark WinUI/WinRT subclasses `partial` so CsWinRT AOT projections generate cleanly.
- Follow the formatting rules in `.editorconfig`.

## Pull Requests

1. Branch from `main` using a descriptive branch name.
2. Add or update focused unit tests in `tests/DevTunnelUi.Tests` for new behavior or bug fixes.
3. Verify `dotnet test` passes and Release MSIX packaging succeeds before opening a PR.
4. Keep PR descriptions concise and focused on the final behavior and validation performed.
