# Pre-Public Repository & Distribution Audit

This document records the pre-publication review for **DevTunnel UI** (Issue #7).

## 1. Non-Production Dev Tunnels Environments

- **Finding**: `DevTunnelEnvironment` defines `Production`, `Staging` (PPE), and `Development`, and `AccountPage` previously exposed all three environments in Release builds.
- **Resolution**:
  - `DevTunnelEnvironmentPolicy.AreNonProductionEnvironmentsEnabled()` returns `false` by default in `Release` builds.
  - Non-production environments (`Staging`, `Development`) are only enabled in `Debug` builds or when the environment variable `DEVTUNNELUI_ALLOW_NONPROD_ENVIRONMENTS=1` (or `true`) is explicitly set.
  - On startup and in `AccountViewModel`, any non-Production setting is normalized to `Production` when non-production environments are disabled, and `AccountPage` hides the environment selector dropdown while displaying the active Production endpoint.

## 2. OAuth Client IDs

| Provider | Client ID Source | Secret Embedded? | Store / Public Assessment |
|----------|------------------|------------------|---------------------------|
| **Microsoft Entra ID** | `DevTunnelAuthService.DefaultEntraClientAppId` (`c0df98ca-23b4-4bce-bb9f-72039b28d3a5`, same public client as `devtunnel.exe`), overridable via `DEVTUNNELS_CLIENT_APPID` | No (public client, WAM / PKCE / Device Code) | Reusing the official `devtunnel.exe` public client ID is intentional so users can share the DPAPI token cache (`%USERPROFILE%\AppData\Local\DevTunnels`) seamlessly with the CLI. **Store review note**: If Microsoft Store certification or Entra ID policy requires a dedicated publisher-owned Entra app registration for a third-party Store app, register a dedicated public client with Dev Tunnels delegated permissions (`46da2f7e-b5ef-422a-88d4-2a7f9de6a0b2`) and update `DefaultEntraClientAppId`—noting that switching client IDs disables MSAL cache sharing with `devtunnel.exe`. |
| **GitHub OAuth (Device Flow)** | `TunnelServiceProperties.GitHubAppClientId` from official `Microsoft.DevTunnels.Contracts` NuGet package | No (OAuth 2.0 Device Authorization Grant) | Sourced directly from the official Microsoft Dev Tunnels SDK; no custom GitHub OAuth credentials or secrets are committed to the repository. |

## 3. Repository & Git History Scan

Scanned all commits and working-tree files on `main` (`9c3bff6` through `5122e95`):

- **Secrets / tokens**: Zero real credentials, API keys, private keys, or live tokens found (only a synthetic placeholder `"gho_exampletoken1234567890"` in `tests/DevTunnelUi.Tests/AuthAndSettingsTests.cs`).
- **Internal references**: Zero internal service endpoints, internal ADO URLs, or unrelated project names in tracked files or commit bodies.
- **Release binaries & symbols**: `Directory.Build.props` enforces `Deterministic=true`, `ContinuousIntegrationBuild=true` in CI, and `PathMap=$(MSBuildThisFileDirectory)=/_/` in Release; `DevTunnelUi.App.csproj` passes `/PDBALTPATH:%_PDB%` to the Native AOT linker; `packaging/Verify-Msix.ps1` runs automatically during `Build-Msix.ps1` and CI to assert `THIRD-PARTY-NOTICES.txt` presence and check release binaries for local filesystem paths.
- **Commit author metadata note**: Existing commits on `main` carry author `Shmueli Englard <senglard@microsoft.com>`. Review whether to keep existing history as-is or rewrite author email before toggling repository visibility to public (rewriting history is an explicit maintainer-only step).
