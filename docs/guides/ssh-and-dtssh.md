---
title: SSH & dtssh Integration
description: Configure OpenSSH ProxyCommand entries in ~/.ssh/config and launch SSH terminals over Microsoft Dev Tunnels with dtssh.
---

# SSH & `dtssh` Integration

DevTunnel UI includes an always-visible **SSH** workspace with two modes (external `dtssh` references use [`zhzy0077/dtssh`](https://github.com/zhzy0077/dtssh) CLI syntax: `dtssh devtunnel connect <tunnel> --port <port>`):

1. **This Machine (Host)** — Guided setup to expose *this* Windows machine over SSH via a private, owner-only Dev Tunnel, with **elevation-free user-mode `sshd`** (default, loopback `127.0.0.1` with per-user Ed25519 host key and Job Object lifecycle) or **Windows OpenSSH Server (`sshd` service)** diagnostics and optional UAC setup helpers, owner-only tunnel access checks, SHA-256 host key fingerprint display, and live client snippets ([`dtssh`](https://github.com/zhzy0077/dtssh), `devtunnel connect` + `ssh`, and VS Code Remote - SSH).
2. **Remote Hosts (`dtssh`)** — Manage outbound `~/.ssh/config` `Host` entries and launch SSH terminals to remote Dev Tunnels.

## Built-In `ProxyCommand` (`devtunnelui-ssh.exe`)

DevTunnel UI ships with a built-in Native AOT OpenSSH `ProxyCommand` helper (`devtunnelui-ssh.exe`, registered as an upgrade-safe MSIX App Execution Alias) that reuses your DevTunnel UI sign-in automatically — no separate [`dtssh`](https://github.com/zhzy0077/dtssh) installation is required.

1. Leave **Custom dtssh executable path** blank in **Settings** to use the built-in `devtunnelui-ssh.exe` helper (or point it to an external [`dtssh`](https://github.com/zhzy0077/dtssh) binary to override).
2. Optionally set a default **Connect timeout (seconds)** in **Settings** (`--connect-timeout`).
3. If you override with an external [`dtssh`](https://github.com/zhzy0077/dtssh) binary, keep **Share DPAPI token cache with `devtunnel.exe` CLI** enabled in **Settings** so sign-in stays aligned. The built-in `devtunnelui-ssh.exe` works in both shared and app-isolated token cache modes.

## Hosting SSH on This Machine

Open **SSH** → **This Machine (Host)** to:

- **Choose your local `sshd` mode**:
  - **User-mode (No Elevation — Default)**: Launches Windows' `sshd.exe` as your current user on loopback (`127.0.0.1`, default port `2222`), with an auto-generated per-user Ed25519 host key under `%LOCALAPPDATA%\DevTunnelUi\ssh\` and your `%USERPROFILE%\.ssh\authorized_keys` — no UAC prompt, no `%ProgramData%\ssh\` changes, and no Windows Firewall changes.
  - **Windows Service**: Inspects `OpenSSH.Server` installation, `sshd` service state/startup type, effective `%ProgramData%\ssh\sshd_config` port, and `administrators_authorized_keys` ACL requirements without elevation, with optional UAC-elevated one-click actions and copyable PowerShell commands.
- **Authorize client public keys**: Paste an OpenSSH public key (`ssh-ed25519`, `ssh-rsa`, `ecdsa-sha2-*`) to append safely.
- **Create or select a private Dev Tunnel**: Newly created machine SSH tunnels always enforce owner-only access (`AllowAnonymous = false`), forward your active SSH port, and can opt into **Auto-host on startup**. When selecting an existing tunnel (or auto-hosting at startup), DevTunnel UI checks both tunnel-level and port-level access control rules:
  - **Anonymous tunnels are blocked** from SSH hosting and startup auto-host (with a one-click **Remove Anonymous Access** action for removable tunnel-level rules and a **Manage Access Control...** link).
  - **Shared tunnels** (granting access to Organizations, Users, or Groups) display a warning — including a note when Windows Service `sshd` may permit password authentication.
- **Verify the host key fingerprint & copy client snippets**: View and copy the active `sshd` SHA-256 host key fingerprint(s) (matching OpenSSH's first-connect prompt) alongside ready-to-copy [`dtssh`](https://github.com/zhzy0077/dtssh) `~/.ssh/config`, `devtunnel connect` + `ssh`, and **VS Code Remote - SSH** commands synchronized with your selected tunnel target, port, and Windows username.

<figure class="app-screenshot">
  <a href="../../store/screenshots/03-ssh-host.png">
    <img src="../../store/screenshots/03-ssh-host.png" alt="DevTunnel UI SSH Host workspace showing loopback user-mode sshd hosting and synchronized OpenSSH client snippets." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Expose your Windows machine over a private Dev Tunnel with elevation-free loopback user-mode sshd hosting and synchronized OpenSSH client snippets.</figcaption>
</figure>

## Remote Hosts (`dtssh`) Configuration View

Switch to **SSH** → **Remote Hosts (`dtssh`)** to:

- **Managed `~/.ssh/config` editor**: Inspect, create, update, and remove `Host` entries in `%USERPROFILE%\.ssh\config` without disturbing unrelated entries.
- **Dev Tunnel quick-fill**: Pick an existing tunnel and SSH port to populate `HostName` and `Port`, supporting OpenSSH `%h` / `%p` token substitution.
- **Live snippet preview & copy**: Review the exact `Host` block before saving or copying to the clipboard.
- **One-click terminal launch**: Open an SSH session directly in Windows Terminal / `ssh.exe`.

<figure class="app-screenshot">
  <a href="../../store/screenshots/04-ssh-remote.png">
    <img src="../../store/screenshots/04-ssh-remote.png" alt="DevTunnel UI SSH Remote Hosts page showing outbound ~/.ssh/config Host blocks with devtunnelui-ssh.exe ProxyCommand preview." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Manage outbound ~/.ssh/config Host blocks backed by the built-in devtunnelui-ssh.exe ProxyCommand helper with live preview and terminal launch.</figcaption>
</figure>

## Quick Port Actions on Tunnels

On the **Tunnels** page, SSH-candidate ports (such as port `22` or protocol `ssh`) expose quick actions to:

- Copy a one-line `ssh -o ProxyCommand=...` command
- Copy a `~/.ssh/config` snippet
- Save a managed `Host` entry into `~/.ssh/config`
- Launch an SSH terminal immediately
