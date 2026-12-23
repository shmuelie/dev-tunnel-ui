# Privacy Policy for DevTunnel UI

_Last updated: December 22, 2026_

DevTunnel UI is an open-source Windows desktop application developed and distributed by Shmuelie (`https://github.com/shmuelie/dev-tunnel-ui`).

## 1. Data Collection & Telemetry

**DevTunnel UI does not collect, store, or transmit any telemetry, analytics, crash reports, advertising identifiers, or usage metrics.** The developer does not operate any backend server or receive any data from your installation of DevTunnel UI.

## 2. Local Data Stored on Your Device

DevTunnel UI stores only the data necessary to operate locally on your Windows device:

- **Application settings**: Stored in `%LOCALAPPDATA%\DevTunnelUi\settings.json` (theme preference, system tray behavior, startup preference, pinned/auto-host tunnel IDs, SSH host mode/port preferences, window bounds, and optional tool paths).
- **Authentication tokens**: Encrypted locally at rest using Windows Data Protection API (DPAPI, `CurrentUser` scope):
  - When **Share DPAPI token cache with `devtunnel.exe` CLI** is enabled (default), Microsoft Entra ID tokens are stored in `%USERPROFILE%\AppData\Local\DevTunnels` so sign-in state interoperates with the `devtunnel` CLI.
  - When cache sharing is disabled, tokens are stored in `%LOCALAPPDATA%\DevTunnelUi\tokens`.
  - GitHub OAuth device-flow tokens (if you choose GitHub sign-in) are stored DPAPI-encrypted in `%LOCALAPPDATA%\DevTunnelUi\tokens`.
- **User-mode local SSH files** (only if you use user-mode `sshd` hosting on the **SSH** page): Stored in `%LOCALAPPDATA%\DevTunnelUi\ssh\` (`sshd_config`, an auto-generated Ed25519 host key `ssh_host_ed25519_key` with owner-only ACLs, and `sshd.pid`).
- **User-initiated OpenSSH files** (only when you explicitly save entries or authorize keys on the **SSH** page): Managed `Host` blocks in `%USERPROFILE%\.ssh\config`, and appended public keys in `%USERPROFILE%\.ssh\authorized_keys` (or `%ProgramData%\ssh\administrators_authorized_keys` via opt-in UAC elevation for Windows Service mode).
- **In-memory diagnostics**: SDK trace logs shown on the **Quotas & Logs** page are held only in an in-memory ring buffer and are never written to disk or transmitted unless you explicitly click **Copy Logs**.

## 3. Direct Third-Party Service Connections

When you sign in or manage tunnels, DevTunnel UI connects **directly from your device** to the services you choose:

- **Microsoft Entra ID** (`login.microsoftonline.com` / Windows Account Manager) — when signing in with a Microsoft account.
- **GitHub** (`github.com` / `api.github.com`) — only when you explicitly choose GitHub sign-in.
- **Microsoft Dev Tunnels Service** (`*.tunnels.api.visualstudio.com` and Microsoft Dev Tunnels relay endpoints) — to list, create, configure, host, and connect to Dev Tunnels using the official `Microsoft.DevTunnels` SDK.

Your interactions with Microsoft and GitHub services are governed by their respective privacy statements:
- [Microsoft Privacy Statement](https://privacy.microsoft.com/privacystatement)
- [GitHub Privacy Statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)

## 4. Deleting Your Data

You can remove all local data at any time by:
1. Clicking **Sign Out** on the **Account** page to clear cached authentication tokens.
2. Deleting `%LOCALAPPDATA%\DevTunnelUi` (which removes `settings.json`, app-isolated tokens, and any user-mode SSH config/host keys under `ssh\`) and `%USERPROFILE%\AppData\Local\DevTunnels` if you no longer use `devtunnel.exe`.
3. Removing any DevTunnel UI-managed `Host` entries from `%USERPROFILE%\.ssh\config` (or authorized keys from `%USERPROFILE%\.ssh\authorized_keys`) if you used those SSH helpers.
4. Uninstalling DevTunnel UI from Windows Settings.

## 5. Contact

For privacy questions or concerns, please open an issue at `https://github.com/shmuelie/dev-tunnel-ui/issues`.
