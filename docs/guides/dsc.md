---
title: Microsoft DSC v3 Configuration
description: Declaratively configure DevTunnel UI settings, pinned auto-host tunnels, and managed ~/.ssh/config Host entries using Microsoft DSC v3 and Shmuelie.Dsc.
---

# Microsoft DSC v3 Configuration

DevTunnel UI ships a lightweight, Native AOT **Microsoft DSC v3** resource host (`DevTunnelUi.Dsc.exe`, exposed via the upgrade-safe MSIX App Execution Alias **`devtunnelui-dsc.exe`**) built on [`Shmuelie.Dsc`](https://github.com/shmuelie/Shmuelie.Dsc).

When DevTunnel UI is installed via MSIX, its `*.dsc.resource.json` manifests are packaged at the MSIX root and automatically discovered by `dsc.exe` (via `Microsoft.Windows.Appx/Discover`).

## Available Resources

| Resource Type | Operations | Description |
|---------------|------------|-------------|
| `Shmuelie.DevTunnelUi/Settings` | `get`, `test`, `set`, `whatIf`, `export`, `schema` | Manages scalar `AppSettings` in `%LOCALAPPDATA%\DevTunnelUi\settings.json` without modifying `pinnedTunnels` or `windowBounds` |
| `Shmuelie.DevTunnelUi/PinnedTunnel` | `get`, `test`, `set`, `whatIf`, `delete`, `export`, `schema` | Manages individual keyed pinned / startup auto-host tunnel entries (`tunnelId` + `clusterId`) |
| `Shmuelie.DevTunnelUi/SshHostEntry` | `get`, `test`, `set`, `whatIf`, `delete`, `export`, `schema` | Manages DevTunnel UI-marked `Host` blocks in `%USERPROFILE%\.ssh\config` without disturbing unrelated entries |

All three resources support both the DSC v3 CLI transport and newline-delimited JSON-RPC 2.0 (`devtunnelui-dsc.exe rpc`), and guard file writes with a per-file named `Mutex` and atomic temp-file replacement.

## Discovering & Inspecting Resources

```powershell
# List DevTunnel UI resources discovered by dsc.exe
dsc resource list 'Shmuelie.DevTunnelUi/*'

# Inspect a resource's Draft 2020-12 JSON Schema
dsc resource schema --resource Shmuelie.DevTunnelUi/Settings

# Export your current configuration
dsc resource export --resource Shmuelie.DevTunnelUi/Settings
dsc resource export --resource Shmuelie.DevTunnelUi/PinnedTunnel
dsc resource export --resource Shmuelie.DevTunnelUi/SshHostEntry
```

## Example `.dsc.yaml` Configuration

```yaml
$schema: https://aka.ms/dsc/schemas/v3/bundled/config/document.json
resources:
  - name: DevTunnel UI Preferences
    type: Shmuelie.DevTunnelUi/Settings
    properties:
      theme: dark
      startWithWindows: true
      startMinimizedToTray: true
      minimizeToTrayOnClose: true
      autoReconnect: true
      shareCliTokenCache: true
      machineSshHostMode: userMode
      userModeSshPort: 2222

  - name: Auto-host Workstation SSH Tunnel
    type: Shmuelie.DevTunnelUi/PinnedTunnel
    properties:
      tunnelId: my-pc-ssh
      clusterId: usw2
      displayName: Workstation SSH
      defaultPorts:
        - 2222
      autoHostOnStartup: true

  - name: Managed Remote DevBox SSH Entry
    type: Shmuelie.DevTunnelUi/SshHostEntry
    properties:
      hostAlias: dt-devbox
      hostName: abc123.usw2
      user: alice
      port: 2222
      useOpenSshTokens: true
      connectTimeoutSeconds: 45
```

Apply or preview with `dsc.exe`:

```powershell
# Dry-run preview (WhatIf)
dsc config set --what-if --file devtunnel-ui.dsc.yaml

# Check compliance
dsc config test --file devtunnel-ui.dsc.yaml

# Apply configuration
dsc config set --file devtunnel-ui.dsc.yaml
```
