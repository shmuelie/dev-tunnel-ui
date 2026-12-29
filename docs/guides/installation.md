---
title: Installation
description: Install DevTunnel UI from the Microsoft Store or Windows Package Manager (winget), or build and register the Native AOT MSIX package from source.
---

# Installation

## System Requirements

- **Operating System**: Windows 10 (version 2004 / build `19041` or later) or Windows 11
- **Architectures**: `x64` and `arm64`

## Install from Microsoft Store or WinGet (Recommended)

### Microsoft Store

<script type="module" src="https://get.microsoft.com/badge/ms-store-badge.bundled.js"></script>
<p>
  <ms-store-badge productid="9NHFN4LMWL5M" window-mode="direct" theme="auto" size="large"></ms-store-badge>
</p>

Install DevTunnel UI directly from the [Microsoft Store](https://apps.microsoft.com/detail/9NHFN4LMWL5M) for automatic updates and Microsoft-signed `x64` / `arm64` MSIX delivery.

### Windows Package Manager (`winget`)

Install DevTunnel UI from the command line using the `msstore` source:

```powershell
winget install --id 9NHFN4LMWL5M --source msstore
```

To check for or apply updates later:

```powershell
winget upgrade --id 9NHFN4LMWL5M --source msstore
```

> [!NOTE]
> Installing the MSIX package from the Microsoft Store or `winget` automatically registers the built-in `devtunnelui-ssh.exe` OpenSSH `ProxyCommand` helper and `devtunnelui-dsc.exe` Microsoft DSC v3 resource host as App Execution Aliases.

## Cross-Platform Terminal UI (Windows, macOS, Linux)

If you want a terminal interface on Windows, macOS, or Linux (including SSH, WSL, or containers), install the `.NET` global tool or download a standalone Native AOT binary from [GitHub Releases](https://github.com/shmuelie/dev-tunnel-ui/releases/latest):

```powershell
dotnet tool install -g DevTunnelUi.Tui
```

See [Cross-Platform Terminal UI (TUI)](tui.md) for standalone archive options and command-line flags.

## Building from Source

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) (see `global.json`)
- **Visual Studio 2026** (MSBuild 18) with the components in `.vsconfig`:
  - **Windows application development** / MSIX packaging workload
  - **Desktop development with C++** (`x64` and/or `arm64` MSVC build tools for Native AOT Release builds)
  - **Windows 11 SDK** (`10.0.26100.0`)

### Build & Register Locally

Clone the repository and use `packaging\Build-Msix.ps1`:

```powershell
git clone https://github.com/shmuelie/dev-tunnel-ui.git
cd dev-tunnel-ui

# Run unit tests (Core + ViewModels + dialog validation)
dotnet test tests\DevTunnelUi.Tests\DevTunnelUi.Tests.csproj -p:Platform=x64 -c Release

# Build a Release Native AOT MSIX and register the loose-file layout locally
.\packaging\Build-Msix.ps1 -Configuration Release -Platform x64 -Register
```

To build packages for both architectures and produce an `.msixbundle`:

```powershell
.\packaging\Build-Msix.ps1 -Configuration Release -Platform both -Bundle
```

For fast inner-loop development without Native AOT compilation:

```powershell
.\packaging\Build-Msix.ps1 -Configuration Debug -Platform x64 -Register
```

> [!NOTE]
> `DevTunnelUi.App` uses single-project MSIX packaging and requires Visual Studio MSBuild (invoked automatically by `packaging\Build-Msix.ps1`), not `dotnet msbuild`. Installing or registering the MSIX package also registers the built-in `devtunnelui-ssh.exe` OpenSSH `ProxyCommand` App Execution Alias automatically.

## Launch at Windows Sign-In

Once installed, open **Settings** inside DevTunnel UI to enable:

- **Start DevTunnel UI when I sign in to Windows** (managed via Windows StartupTask)
- **Start minimized to system tray**
- **Hide to system tray when closing main window**

You can also enable **Auto-host on Startup** on individual pinned tunnels (from **Tunnels**, **Settings**, or **SSH → This Machine (Host)**) so designated tunnels resume hosting automatically after sign-in — see [Tunnels, Ports & Access Control](tunnels-and-sessions.md).

<figure class="app-screenshot">
  <a href="../../store/screenshots/07-settings.png">
    <img src="../../store/screenshots/07-settings.png" alt="DevTunnel UI Settings page showing light, dark, and system themes, system tray behavior, StartupTask, and SSH integration options." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Configure light, dark, and system themes, system tray hide-on-close, Windows StartupTask, auto-reconnect, and OpenSSH ProxyCommand integration.</figcaption>
</figure>
