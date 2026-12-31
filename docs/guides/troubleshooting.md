---
title: Troubleshooting & Diagnostics
description: Diagnose connection failures, inspect SDK trace logs, check service quotas and cluster health, and resolve common DevTunnel UI issues.
---

# Troubleshooting & Diagnostics

## Quotas & Logs Page

Open **Quotas & Logs** in the navigation rail to inspect:

- **Clusters**: Available Dev Tunnels service clusters, with the recommended lowest-latency cluster marked (`★`).
- **User Limits / Quotas**: Current tunnel, port, and connection usage against service limits.
- **Live Trace Logs**: An in-memory `TraceSource` ring buffer capturing auth, management, host/client relay, and tray events.
  - Filter by severity (`All`, `Info`, `Warning`, `Error`).
  - Click **Copy Logs** to copy redacted diagnostic lines for bug reports. Logs are never written to disk automatically.

<figure class="app-screenshot">
  <a href="../../store/screenshots/06-diagnostics.png">
    <img src="../../store/screenshots/06-diagnostics.png" alt="DevTunnel UI Diagnostics page showing Dev Tunnels user quotas, regional clusters, and live trace logs with severity filtering." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Inspect Dev Tunnels user quotas, available regional clusters, and live in-memory diagnostic logs with severity filtering.</figcaption>
</figure>

## Common Issues

### Sign-In Expired or Silent Auth Fails
- Open the **Account** page and sign in again (the tray icon switches to the warning state when a token expires).
- If `devtunnel.exe` or an external [`dtssh`](https://github.com/zhzy0077/dtssh) binary reports authentication errors while DevTunnel UI is signed in, verify **Share DPAPI token cache with `devtunnel.exe` CLI** is enabled in **Settings**. (The built-in `devtunnelui-ssh.exe` helper works in both shared and isolated cache modes.)

### Tunnel Fails to Host or Connect
- Check the warning banner on **Active Sessions** and filter **Quotas & Logs** to **Warning** or **Error** for the exact relay exception.
- Verify your network/proxy allows outbound TLS/WebSocket connections to `*.tunnels.api.visualstudio.com` and Microsoft Dev Tunnels relay endpoints.
- Confirm the local service you are forwarding is listening on loopback (`127.0.0.1`) on the configured port.

### User-Mode `sshd` Fails to Start
- **`sshd.exe` not found**: User-mode `sshd` reuses Windows' OpenSSH binary (`%SystemRoot%\System32\OpenSSH\sshd.exe`). Install the **OpenSSH Server** Windows Optional Feature from **SSH → This Machine (Host)** (or `ms-settings:optionalfeatures`) without needing to enable the system-wide service.
- **Port already in use**: Pick another unprivileged loopback port (`1024`–`65535`, default `2222`) on the **SSH** page and click **Start User-mode sshd**.
- **Auth rejected**: Ensure your client's OpenSSH public key has been added to `%USERPROFILE%\.ssh\authorized_keys` (via **Authorize a Client SSH Public Key** on the **SSH** page).

### Windows `sshd` Service & Administrator Key ACLs
- If you use **Windows Service** mode and belong to the local `Administrators` group, Windows OpenSSH defaults to `%ProgramData%\ssh\administrators_authorized_keys` with strict ACLs (`Administrators:F` and `SYSTEM:F` only, inheritance disabled). Use **Fix Admin Keys ACL (Admin)** or copy the `icacls.exe` PowerShell snippet from **SSH → This Machine (Host)**.

### Built-In `devtunnelui-ssh.exe` ProxyCommand Reports Not Signed In
- `devtunnelui-ssh.exe` runs headlessly for OpenSSH and never pops an interactive login window. Open DevTunnel UI and sign in on the **Account** page (or pass `--access-token <jwt>`).

### Startup Auto-Host Did Not Start Immediately After Reboot
- If Windows signs in before Wi-Fi or VPN connects, DevTunnel UI automatically retries pending auto-host tunnels once when network connectivity returns.
- If your token expired or you are signed out at launch, DevTunnel UI logs a warning and shows an actionable notification rather than popping a login dialog while minimized to the tray.

### Window Minimized / Already Running
- DevTunnel UI is single-instance: launching it again activates the existing window.
- If **Hide to system tray when closing main window** is enabled, click the DevTunnel UI icon in the Windows system tray to reopen the dashboard, or right-click and choose **Quit DevTunnel UI** to exit completely.

## Reporting Bugs & Security Issues

- **Bugs & feature requests**: [Open an issue on GitHub](https://github.com/shmuelie/dev-tunnel-ui/issues).
- **Security vulnerabilities**: Report privately via [GitHub Security Advisories](https://github.com/shmuelie/dev-tunnel-ui/security/advisories/new) (see the [Security Policy](../../SECURITY.md)).
