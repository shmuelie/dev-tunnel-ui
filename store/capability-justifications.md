# Partner Center Capability Justifications

Use the notes below when completing **Submission options -> Notes for certification** and restricted-capability declarations in Microsoft Partner Center.

## `runFullTrust` (Restricted Capability)

**Why it is required:**
DevTunnel UI is a WinUI 3 (`packagedClassicApp`) Windows desktop companion for Microsoft Dev Tunnels. It requires `runFullTrust` to:

1. **Interoperate with the `devtunnel.exe` DPAPI token cache** (`%USERPROFILE%\AppData\Local\DevTunnels`) when the user keeps CLI cache sharing enabled (default) so sign-in state is shared seamlessly with Microsoft's official CLI.
2. **Expose bundled Native AOT command-line App Execution Aliases** (`devtunnelui-ssh.exe` for OpenSSH `ProxyCommand` and `devtunnelui-dsc.exe` for Microsoft DSC v3 declarative configuration).
3. **Manage user-initiated OpenSSH configuration files** (`%USERPROFILE%\.ssh\config` and `%USERPROFILE%\.ssh\authorized_keys`) on the **SSH** page and optionally run read-only Windows OpenSSH Server (`sshd`) diagnostics or an opt-in UAC-elevated setup script.
4. **Supervise an elevation-free, loopback-only (`127.0.0.1`) user-mode `sshd.exe` child process** inside a Windows `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` Job Object when the user explicitly starts SSH hosting on the **SSH** page, guaranteeing clean teardown when DevTunnel UI exits.
5. **Run a Win32 system tray companion (`H.NotifyIcon.WinUI`) and Windows StartupTask** (`DevTunnelUiStartup`, disabled by default until opted in via Settings).

**Security boundaries:**
- Zero telemetry, analytics, or developer-operated backend servers.
- All authentication tokens are encrypted at rest with Windows DPAPI (`CurrentUser`).
- User-mode SSH hosting binds exclusively to `127.0.0.1`, generates an owner-only Ed25519 host key, and creates owner-only private Dev Tunnels by default.

## `privateNetworkClientServer`

**Why it is required:**
DevTunnel UI runs in-process `TunnelRelayTunnelHost` and `TunnelRelayTunnelClient` sessions via the official `Microsoft.DevTunnels.Connections` SDK:
- **Host mode** connects to local developer services running on `localhost` / loopback ports to expose them through authenticated Microsoft Dev Tunnels.
- **Client mode** binds local TCP listeners on loopback ports so local tools (browsers, IDEs, SSH clients) can reach remote Dev Tunnel ports.

## `internetClient`

**Why it is required:**
DevTunnel UI communicates directly from the user's device to:
- **Microsoft Entra ID** (`login.microsoftonline.com`) for Microsoft account sign-in via MSAL / Windows Account Manager (WAM).
- **GitHub** (`github.com`, `api.github.com`) only when the user explicitly chooses GitHub OAuth device-code sign-in.
- **Microsoft Dev Tunnels Service** (`*.tunnels.api.visualstudio.com` and official Dev Tunnels relay endpoints) to list, create, configure, host, and connect to tunnels.

## Notes for Certification Testers

- **Sign-in:** Launch DevTunnel UI and open the **Account** page. You may sign in with a Microsoft account (WAM), a GitHub account (device-code flow), or paste a pre-minted Dev Tunnel access token. No developer-specific test account is required; any standard Microsoft or GitHub account with Dev Tunnels access works.
- **Startup Task:** Disabled by default (`Enabled="false"` in `Package.appxmanifest`). Can be toggled on/off from **Settings -> Start DevTunnel UI when I sign in to Windows**.
- **System Tray:** Closing the window hides to the system tray only when **Hide to system tray when closing main window** is enabled; right-click the tray icon and choose **Exit** to terminate cleanly.
- **Privacy Policy:** Hosted publicly at `https://shmuelie.github.io/dev-tunnel-ui/PRIVACY.html`.
