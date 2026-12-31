---
title: Authentication & Token Cache
description: Sign in to DevTunnel UI with Microsoft Entra ID (WAM), GitHub OAuth device flow, or a scoped tunnel JWT, and configure DPAPI token cache sharing with devtunnel.exe.
---

# Authentication & Token Cache

DevTunnel UI connects directly from your device to Microsoft Entra ID, GitHub, and the Microsoft Dev Tunnels service. All cached tokens are encrypted at rest with Windows DPAPI (`DataProtectionScope.CurrentUser`).

## Sign-In Methods

Open the **Account** page to sign in using any of the following options:

1. **Microsoft Account / Entra ID (WAM — Recommended)**
   - Uses MSAL with Windows Account Manager (`Microsoft.Identity.Client.Broker`) anchored to the main window for native Windows sign-in and SSO.
   - Falls back to **Microsoft Device Code** sign-in if you prefer authenticating in a separate browser window.
2. **GitHub (Device Code Flow)**
   - Uses the OAuth 2.0 Device Authorization Grant with the public GitHub client ID published by `Microsoft.DevTunnels.Contracts`.
   - Copies the verification code and opens GitHub's device activation page; you can cancel an in-flight device-code flow at any time.
3. **Direct Tunnel Access Token**
   - Paste a scoped Dev Tunnel JWT (`host`, `connect`, or `manage`) directly when connecting to a shared tunnel without a full account sign-in.

<figure class="app-screenshot">
  <a href="../../store/screenshots/05-account.png">
    <img src="../../store/screenshots/05-account.png" alt="DevTunnel UI Account page showing Microsoft Windows Account Manager (WAM), GitHub device-code flow, and scoped JWT sign-in options." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Sign in via Microsoft Windows Account Manager (WAM), GitHub device-code flow, or scoped JWT with optional devtunnel.exe DPAPI token cache sharing.</figcaption>
</figure>

## Sharing the DPAPI Token Cache with `devtunnel.exe`

By default, **Share DPAPI token cache with `devtunnel.exe` CLI** is enabled in **Settings**:

- **Shared mode (default)**: Microsoft Entra ID tokens are stored in `%USERPROFILE%\AppData\Local\DevTunnels` using the same public client ID as `devtunnel.exe` (`c0df98ca-23b4-4bce-bb9f-72039b28d3a5`, no client secret). Signing in once works across DevTunnel UI, `devtunnel.exe`, and external [`dtssh`](https://github.com/zhzy0077/dtssh).
- **Isolated mode**: Turning off cache sharing stores tokens under `%LOCALAPPDATA%\DevTunnelUi\tokens` so UI and CLI sign-in states remain completely separate. The built-in `devtunnelui-ssh.exe` ProxyCommand helper reads DevTunnel UI's setting automatically and works in **both** shared and isolated modes.

GitHub device-flow tokens are always stored DPAPI-encrypted under `%LOCALAPPDATA%\DevTunnelUi\tokens`.

## Signing Out

Clicking **Sign Out** on the **Account** page clears both the Microsoft MSAL token cache and the app-owned GitHub token file for the active environment, and immediately clears cached tunnel/quota views.

## Advanced Environment Variables

- `DEVTUNNELS_CLIENT_APPID` / `DEVTUNNELS_TENANTID`: Override the default Microsoft Entra ID public client ID or tenant ID if required by your organization.
- `DEVTUNNELUI_ALLOW_NONPROD_ENVIRONMENTS=1`: Release builds target the Production Dev Tunnels endpoint by default; set this variable only when testing Staging or Development endpoints.
