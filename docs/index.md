---
title: DevTunnel UI
description: Native WinUI 3 dashboard and system tray companion for Microsoft Dev Tunnels, built directly on the official .NET SDK with Native AOT and zero telemetry.
---

# DevTunnel UI

**DevTunnel UI** is a native **WinUI 3 + System Tray** Windows desktop companion for **Microsoft Dev Tunnels**, built directly on the official [`Microsoft.DevTunnels`](https://www.nuget.org/profiles/DevTunnelsTeam) .NET SDK (`Contracts`, `Management`, `Connections`) without wrapping `devtunnel.exe`.

## Highlights

- **Native Windows experience**: Extended Mica title bar, light/dark/system theme support, global tunnel search, tray icon with live status indicators, hide-on-close, single-instance activation, Windows StartupTask integration, and native toast notifications.
- **Seamless authentication**: Sign in with Microsoft Entra ID via Windows Account Manager (WAM), GitHub OAuth device-code flow, or a scoped tunnel JWT — sharing the `%USERPROFILE%\AppData\Local\DevTunnels` DPAPI token cache with `devtunnel.exe` by default (or app-isolated in Settings).
- **Full tunnel & session control**: Create, filter, pin, and delete tunnels; configure forwarded ports and access control rules; mint scoped tokens; and run concurrent in-process `TunnelRelayTunnelHost` and `TunnelRelayTunnelClient` sessions with automatic reconnect and live port refresh.
- **OpenSSH (`dtssh`) workflow**: Detect `dtssh`, manage `~/.ssh/config` `Host` entries with `%h`/`%p` tokens, copy commands, and launch SSH terminals directly from your tunnels.
- **Native AOT & zero telemetry**: Compiled to Native AOT for `x64` and `arm64` MSIX packages with zero telemetry, analytics, or backend servers.

## Documentation

| Guide | What You Will Find |
|-------|--------------------|
| [Installation](guides/installation.md) | System requirements, building & registering the Native AOT MSIX package from source |
| [Authentication & Token Cache](guides/authentication.md) | Microsoft WAM, GitHub device flow, direct tokens, and `devtunnel.exe` cache interoperability |
| [Tunnels, Ports & Access Control](guides/tunnels-and-sessions.md) | Creating tunnels, hosting & connecting in-process, port forwarding, ACLs, and tray quick-host |
| [SSH & `dtssh` Integration](guides/ssh-and-dtssh.md) | Managing `~/.ssh/config` entries and launching OpenSSH sessions over Dev Tunnels |
| [Troubleshooting & Diagnostics](guides/troubleshooting.md) | Quotas, clusters, in-memory SDK trace logs, and common connection fixes |
| [Privacy Policy](../PRIVACY.md) | Local storage, DPAPI encryption, and direct Microsoft/GitHub service connections |
| [Changelog](../CHANGELOG.md) | Notable changes across releases |
