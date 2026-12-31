---
title: Cross-Platform Terminal UI (TUI)
description: Install and use the DevTunnel UI Terminal UI (devtunnel-ui) on Windows, macOS, Linux, WSL, and SSH sessions.
---

# Cross-Platform Terminal UI (TUI)

`devtunnel-ui` brings the DevTunnel UI experience to Windows, macOS, and Linux terminals — including SSH sessions, `tmux`/`screen`, WSL, dev containers, and headless servers — built on `Terminal.Gui` v2 and reusing `DevTunnelUi.Core` and `DevTunnelUi.ViewModels`.

## Installation

### .NET Global Tool (Windows, macOS, Linux)

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```bash
dotnet tool install -g DevTunnelUi.Tui
devtunnel-ui
```

### Standalone Native AOT Binaries (No .NET Runtime Required)

Download the archive for your platform from [GitHub Releases](https://github.com/shmuelie/dev-tunnel-ui/releases):

| Platform | Architecture | Archive |
| --- | --- | --- |
| Windows | x64 | `devtunnel-ui_<version>_win-x64.zip` |
| Windows | ARM64 | `devtunnel-ui_<version>_win-arm64.zip` |
| Linux | x64 | `devtunnel-ui_<version>_linux-x64.tar.gz` |
| Linux | ARM64 | `devtunnel-ui_<version>_linux-arm64.tar.gz` |
| macOS | Apple Silicon (ARM64) | `devtunnel-ui_<version>_osx-arm64.tar.gz` |

## Command-Line Options

```text
devtunnel-ui [options]
devtunnel-ui ssh-proxy devtunnel connect <tunnel> [-p|--port <port>] [--connect-timeout <seconds>] [--access-token <jwt>]
```

| Option or Subcommand | Purpose |
| --- | --- |
| `-h`, `--help` | Show usage help and exit. |
| `-v`, `--version` | Show the `devtunnel-ui` version and exit. |
| `--device-code` | Force Microsoft sign-in to use device-code flow (automatic over SSH or headless Linux). |
| `--allow-plaintext-token-cache` | Explicitly opt in to persisting tokens in a `0600`-permissioned file when no OS keyring (D-Bus / `libsecret`) is available. |
| `ssh-proxy` | Run the built-in OpenSSH `ProxyCommand` stdio bridge directly without starting the TUI. |

## Keyboard Shortcuts

| Shortcut | Action |
| --- | --- |
| `F1` | Switch to **Tunnels** (CRUD, ports, ACLs, tokens, pinning) |
| `F2` | Switch to **Sessions** (Quick Host, Connect, forwarded ports, live events) |
| `F3` | Switch to **SSH** (`~/.ssh/config` manager and machine SSH host snippets) |
| `F4` | Switch to **Account** (Microsoft, GitHub device code, access token) |
| `F5` | Refresh the active tab |
| `F6` | Switch to **Quotas & Logs** (limits, clusters, live diagnostic logs) |
| `F7` | Switch to **Settings** |
| `?` or `F10` | Open keyboard shortcut help |
| `Esc` | Cancel modal dialogs or dismiss status banners |
| `Ctrl+Q` | Quit and gracefully dispose all active tunnel sessions |

## Headless Linux Token Storage

On desktop Linux, macOS, and Windows, tokens are stored using the operating system's native secret store (Linux Secret Service via `libsecret`, macOS Keychain, or Windows DPAPI).

When running on headless Linux without a D-Bus session or keyring (such as containers, WSL, or minimal SSH servers), `devtunnel-ui` fails closed and keeps tokens **in memory for the current session only**. To opt in to persistent `0600` file storage across runs, pass `--allow-plaintext-token-cache` or enable the setting in the **Settings** tab.

## Built-In SSH ProxyCommand

`devtunnel-ui` includes a built-in OpenSSH `ProxyCommand` bridge (`devtunnel-ui ssh-proxy`) backed by `DtsshProxyBridge`, so `~/.ssh/config` entries created from the TUI work on Windows, macOS, and Linux without installing a separate [`dtssh`](https://github.com/zhzy0077/dtssh) binary:

```sshconfig
Host dt-workstation
    HostName my-tunnel.usw2
    Port 22
    ProxyCommand devtunnel-ui ssh-proxy devtunnel connect %h --port %p
```
