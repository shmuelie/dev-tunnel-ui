---
title: SSH & dtssh Integration
description: Configure OpenSSH ProxyCommand entries in ~/.ssh/config and launch SSH terminals over Microsoft Dev Tunnels with dtssh.
---

# SSH & `dtssh` Integration

DevTunnel UI integrates with `dtssh` to streamline OpenSSH connections over Microsoft Dev Tunnels using OpenSSH's `ProxyCommand` mechanism.

## Configuring `dtssh`

1. Install `dtssh` on your `PATH`, or open **Settings** in DevTunnel UI and configure a custom **dtssh executable path**.
2. Optionally set a default **Connect timeout (seconds)** in **Settings** (`--connect-timeout`).
3. Keep **Share DPAPI token cache with `devtunnel.exe` CLI** enabled in **Settings** so `dtssh` can reuse your existing sign-in state.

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
