---
_layout: landing
title: DevTunnel UI
description: Native WinUI 3 dashboard and system tray companion for Microsoft Dev Tunnels, built directly on the official .NET SDK with Native AOT and zero telemetry.
---

# DevTunnel UI

**DevTunnel UI** is a native **WinUI 3 + System Tray** Windows desktop companion for **Microsoft Dev Tunnels**, built directly on the official [`Microsoft.DevTunnels`](https://www.nuget.org/profiles/DevTunnelsTeam) .NET SDK (`Contracts`, `Management`, `Connections`) without wrapping `devtunnel.exe`.

<script type="module" src="https://get.microsoft.com/badge/ms-store-badge.bundled.js"></script>
<p>
  <ms-store-badge productid="9NHFN4LMWL5M" window-mode="direct" theme="auto" size="large"></ms-store-badge>
</p>

Install from the [Microsoft Store](https://apps.microsoft.com/detail/9NHFN4LMWL5M) or with Windows Package Manager (`winget`):

```powershell
winget install --id 9NHFN4LMWL5M --source msstore
```

<figure class="app-screenshot">
  <a href="../store/screenshots/01-tunnels.png">
    <img src="../store/screenshots/01-tunnels.png" alt="DevTunnel UI Tunnels dashboard showing forwarded HTTP/HTTPS ports, access control rules, pinned auto-host tunnels, and scoped tokens." width="1920" height="1080">
  </a>
  <figcaption>Manage Dev Tunnels, forwarded HTTP/HTTPS ports, access control rules, pinned auto-host tunnels, and scoped tokens in a fast, keyboard-friendly Windows dashboard.</figcaption>
</figure>

## Highlights

- **Native Windows experience**: Extended Mica title bar, light/dark/system theme support, global tunnel search, tray icon with live status indicators, hide-on-close, single-instance activation, Windows StartupTask integration, and native toast notifications.
- **Seamless authentication**: Sign in with Microsoft Entra ID via Windows Account Manager (WAM), GitHub OAuth device-code flow, or a scoped tunnel JWT — sharing the `%USERPROFILE%\AppData\Local\DevTunnels` DPAPI token cache with `devtunnel.exe` by default (or app-isolated in Settings).
- **Full tunnel & session control**: Create, filter, pin, auto-host on startup, and delete tunnels; configure forwarded ports and access control rules; mint scoped tokens; and run concurrent in-process `TunnelRelayTunnelHost` and `TunnelRelayTunnelClient` sessions with automatic reconnect and live port refresh.
- **Unified SSH workspace**: Expose *this* Windows machine over a private, owner-only Dev Tunnel using elevation-free user-mode `sshd` (default) or Windows OpenSSH Server diagnostics/setup helpers, manage outbound `~/.ssh/config` `Host` entries with `%h`/`%p` tokens, and connect out of the box with the built-in `devtunnelui-ssh.exe` Native AOT `ProxyCommand` helper.
- **Native AOT & zero telemetry**: Compiled to Native AOT for `x64` and `arm64` MSIX packages with zero telemetry, analytics, or backend servers.

## Screenshots

<div class="screenshot-grid">
  <figure class="app-screenshot">
    <a href="../store/screenshots/02-active-sessions.png">
      <img src="../store/screenshots/02-active-sessions.png" alt="DevTunnel UI Active Sessions page displaying concurrent Host and Client tunnel sessions with live status, Quick Host, and event logs." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>Run concurrent in-process Host and Client tunnel sessions with live status, Quick Host, automatic reconnect, and per-session event logs.</figcaption>
  </figure>
  <figure class="app-screenshot">
    <a href="../store/screenshots/03-ssh-host.png">
      <img src="../store/screenshots/03-ssh-host.png" alt="DevTunnel UI SSH Host workspace showing loopback user-mode sshd hosting and synchronized OpenSSH client snippets." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>Expose your Windows machine over a private Dev Tunnel with elevation-free loopback user-mode sshd hosting and synchronized OpenSSH client snippets.</figcaption>
  </figure>
  <figure class="app-screenshot">
    <a href="../store/screenshots/04-ssh-remote.png">
      <img src="../store/screenshots/04-ssh-remote.png" alt="DevTunnel UI SSH Remote Hosts page showing outbound ~/.ssh/config Host blocks with devtunnelui-ssh.exe ProxyCommand preview." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>Manage outbound ~/.ssh/config Host blocks backed by the built-in devtunnelui-ssh.exe ProxyCommand helper with live preview and terminal launch.</figcaption>
  </figure>
  <figure class="app-screenshot">
    <a href="../store/screenshots/07-settings.png">
      <img src="../store/screenshots/07-settings.png" alt="DevTunnel UI Settings page showing light, dark, and system themes, system tray behavior, StartupTask, and SSH integration options." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>Configure light, dark, and system themes, system tray hide-on-close, Windows StartupTask, auto-reconnect, and OpenSSH ProxyCommand integration.</figcaption>
  </figure>
</div>

## Documentation

| Guide | What You Will Find |
|-------|--------------------|
| [Installation](guides/installation.md) | System requirements, installing from the Microsoft Store or `winget`, building & registering the Native AOT MSIX package from source, and App Execution Aliases |
| [Authentication & Token Cache](guides/authentication.md) | Microsoft WAM, GitHub device flow, direct tokens, and `devtunnel.exe` cache interoperability |
| [Tunnels, Ports & Access Control](guides/tunnels-and-sessions.md) | Creating tunnels, hosting & connecting in-process, port forwarding, ACLs, tray quick-host, and startup auto-hosting |
| [SSH & `dtssh` Integration](guides/ssh-and-dtssh.md) | Hosting SSH on this machine (user-mode or Windows service `sshd`), built-in `devtunnelui-ssh.exe` ProxyCommand, and managing `~/.ssh/config` |
| [Microsoft DSC v3 Configuration](guides/dsc.md) | Declarative `.dsc.yaml` configuration for settings, pinned auto-host tunnels, and managed SSH Host entries (`devtunnelui-dsc.exe`) |
| [Troubleshooting & Diagnostics](guides/troubleshooting.md) | Quotas, clusters, in-memory SDK trace logs, and SSH / connection fixes |
| [Privacy Policy](../PRIVACY.md) | Local storage, DPAPI encryption, and direct Microsoft/GitHub service connections |
| [Security Policy](../SECURITY.md) | Full-trust MSIX boundaries, DPAPI token cache, SSH hosting security, and vulnerability reporting |
| [Changelog](../CHANGELOG.md) | Notable changes across releases |
