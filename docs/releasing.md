---
title: Releasing & Microsoft Store Submission
description: End-to-end release checklist for versioning, validating Store metadata and release notes, building Native AOT MSIX packages, and submitting to Microsoft Partner Center.
---

# Releasing & Microsoft Store Submission

This guide documents the reproducible release and Microsoft Partner Center submission process for **DevTunnel UI**.

## 1. Version Synchronization

DevTunnel UI uses SemVer (`X.Y.Z`) with a 4-part MSIX identity version (`X.Y.Z.0`, where the 4th segment is always `0` for Microsoft Store compliance). Before tagging a release `vX.Y.Z`, ensure all three locations match:

1. `Directory.Build.props` — `<Version>X.Y.Z</Version>`
2. `src/DevTunnelUi.App/Package.appxmanifest` — `<Identity ... Version="X.Y.Z.0" />`
3. `CHANGELOG.md` — Move entries under `## [Unreleased]` into `## [X.Y.Z] - YYYY-MM-DD`.

## 2. Draft & Validate Store Release Notes and Listing Metadata

Microsoft Partner Center accepts **plain text only** (no Markdown) up to **1,500 characters** for the per-release *"What's new in this version"* field.

Generate and validate `store/release-notes/vX.Y.Z.txt` from `CHANGELOG.md`:

```powershell
# Draft plain-text Store release notes from CHANGELOG.md
.\packaging\New-StoreReleaseNotes.ps1 -Version X.Y.Z

# Validate all Store listing metadata, capability justifications, screenshots, and release notes
.\packaging\Test-StoreListing.ps1 -Version X.Y.Z
```

If you updated `assets/logo.svg`, regenerate all MSIX `.png`/`.ico` assets and Partner Center listing artwork deterministically before building:

```powershell
.\packaging\Update-AppIcons.ps1
.\packaging\New-StoreAssets.ps1
```

## 3. Local Build, Package Verification & Clean-VM / WACK Validation

Build both `x64` and `arm64` Release Native AOT packages and assemble the `.msixbundle`:

```powershell
# Run unit tests
dotnet test tests\DevTunnelUi.Tests\DevTunnelUi.Tests.csproj -p:Platform=x64 -c Release

# Build dual-architecture Native AOT MSIX packages, symbols, and bundle
.\packaging\Build-Msix.ps1 -Configuration Release -Platform both -Bundle

# Verify documentation site builds cleanly
dotnet tool restore
dotnet docfx docs/docfx.json --warningsAsErrors
```

Before submitting a release to Partner Center:

1. **Package hygiene:** Confirm `packaging\Verify-Msix.ps1` passed for both `x64` and `arm64` (verifying `THIRD-PARTY-NOTICES.txt`, bundled `DevTunnelUi.Proxy.exe` and `DevTunnelUi.Dsc.exe`, root `*.dsc.resource.json` manifests, and zero leaked local workspace/profile paths in binaries or `.appxsym` PDBs).
2. **Windows App Certification Kit (WACK):** Run WACK against `out\DevTunnelUi.msixbundle` and confirm all certification checks pass.
3. **Clean-VM smoke test:** Validate install, first launch, Microsoft/GitHub sign-in, tunnel hosting, system tray & StartupTask toggle, upgrade over the previous release, and clean uninstall on isolated Windows machines without preinstalled .NET or Windows App Runtime.

## 4. Tagging & Automated Release Artifacts

Once all changes are merged into `main`:

```powershell
git tag -a vX.Y.Z -m "Release vX.Y.Z"
git push origin vX.Y.Z
```

The tag-driven release workflow produces and attaches to the GitHub Release:
- `DevTunnelUi_X.Y.Z.msixupload` (unsigned `x64` + `arm64` `.msixbundle` + per-architecture Native AOT `.appxsym` symbol archives for Partner Center)
- `SHA256SUMS.txt` and build provenance attestation

## 5. Microsoft Partner Center Upload Checklist

1. Open [Microsoft Partner Center](https://partner.microsoft.com/dashboard) and select **DevTunnel UI**.
2. Start a new submission (or update the draft submission):
   - **Packages:** Upload `DevTunnelUi_X.Y.Z.msixupload` (Microsoft Store signs the `.msixbundle` automatically during ingestion).
   - **Properties:** Confirm category (`Developer tools` → `Networking`) and age rating match `store/listing.json`.
   - **Store listings (`en-US`):** Sync description, short description, features, search terms, Partner Center artwork (`store/assets/*.png`), screenshots (`store/screenshots/*.png`), and privacy policy URL (`https://shmuelie.github.io/dev-tunnel-ui/PRIVACY.html`) from `store/listing.json`.
   - **What's new in this version:** Paste `store/release-notes/vX.Y.Z.txt` verbatim.
   - **Submission options → Notes for certification:** Paste the capability justifications and tester notes from `store/capability-justifications.md` (`runFullTrust`, `privateNetworkClientServer`, `internetClient`).
3. Verify the privacy policy URL is publicly accessible without authentication, then click **Submit to the Store**.
