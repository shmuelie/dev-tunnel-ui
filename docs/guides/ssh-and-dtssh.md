---
title: SSH & dtssh Integration
description: Configure OpenSSH ProxyCommand entries in ~/.ssh/config and launch SSH terminals over Microsoft Dev Tunnels with dtssh.
---

# SSH & `dtssh` Integration

DevTunnel UI integrates with `dtssh` to streamline OpenSSH connections over Microsoft Dev Tunnels using OpenSSH's `ProxyCommand` mechanism.

## Configuring `dtssh`

DevTunnel UI ships with a built-in Native AOT OpenSSH `ProxyCommand` helper (`devtunnelui-ssh.exe`, registered as an upgrade-safe MSIX App Execution Alias) that reuses your DevTunnel UI sign-in automatically — no separate `dtssh` installation is required.

1. Leave **Custom dtssh executable path** blank in **Settings** to use the built-in `devtunnelui-ssh.exe` helper (or point it to an external `dtssh` binary to override).
2. Optionally set a default **Connect timeout (seconds)** in **Settings** (`--connect-timeout`).
3. If you override with an external `dtssh` binary, keep **Share DPAPI token cache with `devtunnel.exe` CLI** enabled in **Settings** so sign-in stays aligned. The built-in `devtunnelui-ssh.exe` works in both shared and app-isolated token cache modes.

## SSH (`dtssh`) Configuration View

When `dtssh` is detected, the **SSH (`dtssh`)** page appears in the navigation rail and provides:

- **Managed `~/.ssh/config` editor**: Inspect, create, update, and remove `Host` entries in `%USERPROFILE%\.ssh\config` without disturbing unrelated entries.
- **Dev Tunnel quick-fill**: Pick an existing tunnel and SSH port to populate `HostName` and `Port`, supporting OpenSSH `%h` / `%p` token substitution.
- **Live snippet preview & copy**: Review the exact `Host` block before saving or copying to the clipboard.
- **One-click terminal launch**: Open an SSH session directly in Windows Terminal / `ssh.exe`.

## Quick Port Actions on Tunnels

On the **Tunnels** page, SSH-candidate ports (such as port `22` or protocol `ssh`) expose quick actions to:

- Copy a one-line `ssh -o ProxyCommand=...` command
- Copy a `~/.ssh/config` snippet
- Save a managed `Host` entry into `~/.ssh/config`
- Launch an SSH terminal immediately
