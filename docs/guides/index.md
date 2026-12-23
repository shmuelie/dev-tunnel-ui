---
title: Guides
description: User guides for installing, authenticating, hosting, connecting, and troubleshooting DevTunnel UI on Windows.
---

# DevTunnel UI Guides

Browse the guides below to get started with DevTunnel UI:

- **[Installation](installation.md)** — Prerequisites, building Native AOT MSIX packages for `x64` / `arm64`, local registration, and the bundled `devtunnelui-ssh.exe` alias.
- **[Authentication & Token Cache](authentication.md)** — Sign-in providers, Windows Account Manager (WAM), and sharing tokens with `devtunnel.exe`.
- **[Tunnels, Ports & Access Control](tunnels-and-sessions.md)** — Managing tunnels, forwarded ports, ACL rules, scoped tokens, startup auto-hosting, and active host/client sessions.
- **[SSH & `dtssh` Integration](ssh-and-dtssh.md)** — Hosting SSH on this machine (elevation-free user-mode `sshd` or Windows OpenSSH Server), using the built-in `devtunnelui-ssh.exe` ProxyCommand, and managing `~/.ssh/config`.
- **[Microsoft DSC v3 Configuration](dsc.md)** — Declaratively configuring settings, pinned auto-host tunnels, and `~/.ssh/config` entries via `dsc.exe` and `Shmuelie.Dsc`.
- **[Troubleshooting & Diagnostics](troubleshooting.md)** — Viewing cluster recommendations, service quotas, live SDK trace logs, and resolving SSH/relay issues.
- **[Releasing & Store Submission](../releasing.md)** — Version sync, Store release notes, deterministic icon generation, WACK/clean-VM verification, and Partner Center checklist.
