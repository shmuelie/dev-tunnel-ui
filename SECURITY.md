# Security Policy

## Reporting a Vulnerability

If you discover a security vulnerability in DevTunnel UI, **please do not open a public issue**. Instead, report it privately using GitHub Security Advisories:

- `https://github.com/shmuelie/dev-tunnel-ui/security/advisories/new`

Please include a clear description of the issue, reproduction steps, affected version, and potential impact. We will acknowledge reports promptly and coordinate a fix before public disclosure.

## Security Model & User Considerations

### 1. Packaged Full-Trust Desktop App (`runFullTrust`)
DevTunnel UI is packaged as an MSIX desktop application with `runFullTrust`, `internetClient`, and `privateNetworkClientServer` capabilities. Full-trust execution is required to host `TunnelRelayTunnelHost` / `TunnelRelayTunnelClient` in-process, bind local loopback/TCP ports for port forwarding, integrate with Windows Account Manager (WAM), and host a system tray icon.

### 2. Local Authentication & DPAPI Token Cache
- Authentication tokens are encrypted at rest with Windows DPAPI (`DataProtectionScope.CurrentUser`), readable only by the signed-in Windows user account on the same machine.
- By default, DevTunnel UI shares the DPAPI token cache directory (`%USERPROFILE%\AppData\Local\DevTunnels`) with the official `devtunnel.exe` CLI so you do not have to sign in twice. If you prefer strict separation between CLI and UI credentials, turn off **Share DPAPI token cache with `devtunnel.exe` CLI** in **Settings**.
- Signing out clears both the Microsoft MSAL cache and the app-owned GitHub DPAPI token file for the active environment.

### 3. Exposing Local Ports via Dev Tunnels
- **Private by default**: Newly created tunnels restrict access to the tunnel owner unless you explicitly enable anonymous access or add access control rules.
- **Anonymous / public tunnels**: Enabling anonymous connect access exposes your forwarded local service to anyone who obtains the tunnel URL. Avoid exposing unauthenticated admin interfaces, databases, or development servers containing sensitive data over anonymous tunnels.
- **HTTP traffic inspection**: Enabling inspection exposes captured request/response metadata through the Dev Tunnels inspection URI—treat inspection URLs and sessions as sensitive.

### 4. Scoped Access Tokens & Clipboard
- The **Mint Token** action copies a scoped tunnel JWT directly to the Windows clipboard. Be mindful of clipboard history/sync features when minting tokens with `host` or `manage` scopes.

### 5. OAuth Client Configuration
- Microsoft Entra ID sign-in uses the public client ID shared with the official `devtunnel.exe` CLI (`c0df98ca-23b4-4bce-bb9f-72039b28d3a5`, no client secret) to enable shared DPAPI token caching. Advanced users may override it via `DEVTUNNELS_CLIENT_APPID` and `DEVTUNNELS_TENANTID`.
- GitHub device-code sign-in uses the public GitHub OAuth client ID provided by `Microsoft.DevTunnels.Contracts.TunnelServiceProperties` (no embedded client secret).

### 6. SSH Hosting & Built-In `ProxyCommand` (`devtunnelui-ssh.exe`)
- **Owner-only SSH tunnels**: Tunnels created from the **SSH → This Machine (Host)** workflow always enforce authenticated, owner-only access (`AllowAnonymous = false`).
- **User-mode local `sshd`**: Runs unprivileged as the current Windows user, binds strictly to loopback (`ListenAddress 127.0.0.1`) on an unprivileged port (`>= 1024`), enforces public-key authentication (`PubkeyAuthentication yes`, `PasswordAuthentication no`), hardens its generated Ed25519 host key to owner-only ACLs, attaches the child `sshd.exe` to a Windows Job Object (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`) to prevent orphaned processes, and never modifies Windows Firewall rules.
- **Optional UAC-elevated Windows OpenSSH Service helpers**: `Package.appxmanifest` stays at `uap10:TrustLevel="mediumIL"`. Elevation (`Verb = "runas"`) is strictly opt-in per action with fixed, reviewable PowerShell commands; validated OpenSSH public keys appended to `administrators_authorized_keys` are UTF-8 Base64-encoded so comment text cannot be interpreted by the shell.
- **Built-in `devtunnelui-ssh.exe` ProxyCommand**: Exposed via an MSIX `uap5:AppExecutionAlias`, connects directly over `ITunnelClient.ConnectToForwardedPortAsync` without opening a local TCP listening port, and reuses the user's DPAPI-encrypted DevTunnel UI token cache.
