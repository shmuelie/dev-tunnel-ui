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

## Common Issues

### Sign-In Expired or Silent Auth Fails
- Open the **Account** page and sign in again (the tray icon switches to the warning state when a token expires).
- If `devtunnel.exe` or `dtssh` reports authentication errors while DevTunnel UI is signed in, verify **Share DPAPI token cache with `devtunnel.exe` CLI** is enabled in **Settings**.

### Tunnel Fails to Host or Connect
- Check the warning banner on **Active Sessions** and filter **Quotas & Logs** to **Warning** or **Error** for the exact relay exception.
- Verify your network/proxy allows outbound TLS/WebSocket connections to `*.tunnels.api.visualstudio.com` and Microsoft Dev Tunnels relay endpoints.
- Confirm the local service you are forwarding is listening on loopback (`127.0.0.1`) on the configured port.

### Window Minimized / Already Running
- DevTunnel UI is single-instance: launching it again activates the existing window.
- If **Minimize to system tray when closing the window** is enabled, click the DevTunnel UI icon in the Windows system tray to reopen the dashboard, or right-click and choose **Quit DevTunnel UI** to exit completely.

## Reporting Bugs & Security Issues

- **Bugs & feature requests**: [Open an issue on GitHub](https://github.com/shmuelie/dev-tunnel-ui/issues).
- **Security vulnerabilities**: Report privately via [GitHub Security Advisories](https://github.com/shmuelie/dev-tunnel-ui/security/advisories/new) (see `SECURITY.md`).
