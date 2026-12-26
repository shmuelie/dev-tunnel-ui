# Microsoft Store Desktop Screenshots

All screenshots in this directory are authentic, live-captured **1920 × 1080 PNG** renders of the real **DevTunnel UI** WinUI 3 desktop application running with offline, non-PII demo data (no synthetic marketing headers, taglines, pill badges, or external logos).

## Screenshot Inventory

| File | View | Partner Center Caption |
|------|------|------------------------|
| `01-tunnels.png` | Tunnels dashboard | Manage Dev Tunnels, forwarded HTTP/HTTPS ports, access control rules, pinned auto-host tunnels, and scoped tokens in a fast, keyboard-friendly Windows dashboard. |
| `02-active-sessions.png` | Active Sessions | Run concurrent in-process Host and Client tunnel sessions with live status, Quick Host, automatic reconnect, and per-session event logs. |
| `03-ssh-host.png` | SSH — This Machine (Host) | Expose your Windows machine over a private Dev Tunnel with elevation-free loopback user-mode sshd hosting and synchronized OpenSSH client snippets. |
| `04-ssh-remote.png` | SSH — Remote Hosts (`dtssh`) | Manage outbound ~/.ssh/config Host blocks backed by the built-in devtunnelui-ssh.exe ProxyCommand helper with live preview and terminal launch. |
| `05-account.png` | Account & Environment | Sign in via Microsoft Windows Account Manager (WAM), GitHub device-code flow, or scoped JWT with optional devtunnel.exe DPAPI token cache sharing. |
| `06-diagnostics.png` | Quotas & Logs | Inspect Dev Tunnels user quotas, available regional clusters, and live in-memory diagnostic logs with severity filtering. |
| `07-settings.png` | Settings | Configure light, dark, and system themes, system tray hide-on-close, Windows StartupTask, auto-reconnect, and OpenSSH ProxyCommand integration. |

## Regenerating Screenshots

On a Windows desktop with an active interactive display session (`>= 1920×1080` at 100% scaling):

```powershell
pwsh .\scripts\New-StoreScreenshots.ps1
```

The script builds `src/DevTunnelUi.App` in `Debug` (`x64`), registers the loose-file MSIX layout, activates the app with `--capture-screenshots`, and verifies exact `1920×1080` PNG dimensions. Demo services live strictly inside `#if DEBUG` (`DemoScreenshotHarness.cs`) and are excluded from Release Native AOT Store builds.
