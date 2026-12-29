---
title: Installation
description: System requirements and instructions for building, packaging, and registering DevTunnel UI on Windows 10 and Windows 11.
---

# Installation

## System Requirements

- **Operating System**: Windows 10 (version 2004 / build `19041` or later) or Windows 11
- **Architectures**: `x64` and `arm64`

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
