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

## 2. Draft & Validate Store Release Notes, Media, and Listing Metadata

Microsoft Partner Center accepts **plain text only** (no Markdown) up to **1,500 characters** for the per-release *"What's new in this version"* field. The same file (`store/release-notes/vX.Y.Z.txt`) is reused verbatim as both the GitHub Release body and the Partner Center release notes.

Generate and validate `store/release-notes/vX.Y.Z.txt` from `CHANGELOG.md` (synopsis lines only by default, dropping any `<!-- internal -->` items):

```powershell
# Draft plain-text Store release notes from CHANGELOG.md
pwsh .\scripts\New-StoreReleaseNotes.ps1 -Version X.Y.Z

# Validate all Store listing metadata, privacy parity, screenshots, trailers, and manifest alignment
pwsh .\scripts\Test-StoreListing.ps1 -Version X.Y.Z

# Build a delta-only Partner Center submission bundle (or pass -Full for a complete baseline)
pwsh .\scripts\Build-StoreSubmissionBundle.ps1 -Version X.Y.Z
```

To regenerate MSIX icons, Partner Center artwork, live screenshots, or trailers:

```powershell
# Regenerate all MSIX icons (src/DevTunnelUi.App/Assets) and 7 Store artwork PNGs (store/assets)
pwsh .\scripts\New-StoreAssets.ps1 -Scope All

# Recapture authentic live 1920x1080 WinUI 3 screenshots (requires an interactive desktop >= 1920x1080)
pwsh .\scripts\New-StoreScreenshots.ps1

# Re-encode Partner Center-compliant MP4 trailer, thumbnail, and WebVTT captions (requires ffmpeg)
pwsh .\scripts\New-StoreTrailers.ps1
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
- `DevTunnelUi_X.Y.Z.0_store-listing.zip` (delta-only Partner Center listing bundle diffed against the most recent prior stable release's `*_store-listing.zip`, or full baseline when none exists)
- `SHA256SUMS.txt` and SLSA build provenance attestations

## 5. Automated & Manual Partner Center Submission

### Automated Partner Center Submission API

When `STORE_TENANT_ID`, `STORE_CLIENT_ID`, and `STORE_CLIENT_SECRET` repository secrets are configured, `.github/workflows/release.yml` runs `scripts/Ci/Submit-MicrosoftStore.mjs` on the latest stable tag push (or manual `workflow_dispatch` with `submit_to_store=true`):

- Preserves existing Pricing v2 configuration and forces `targetPublishMode=Manual` so every submission pauses in Partner Center for human review before publishing.
- Uploads `DevTunnelUi_X.Y.Z.msixupload` plus only the `PendingUpload` listing/media deltas from `DevTunnelUi_X.Y.Z.0_store-listing.zip`, commits the submission, and polls ingestion status until `PreProcessing` / `Certification`.
- Protects against version regressions and never auto-deletes committed or in-flight submissions (uncommitted/failed drafts require explicit `replace_pending_store_draft=true`).

### Manual Partner Center Upload Checklist

1. Open [Microsoft Partner Center](https://partner.microsoft.com/dashboard) and select **DevTunnel UI** (`9NHFN4LMWL5M`).
2. Start a new submission (or review the automated `Manual` submission):
   - **Packages:** Upload `DevTunnelUi_X.Y.Z.msixupload` (Microsoft Store signs the `.msixbundle` automatically during ingestion).
   - **Listing & Media Deltas:** Follow `partner-center-guide.md` inside `DevTunnelUi_X.Y.Z.0_store-listing.zip` to update only changed copy, artwork (`store/assets/*.png`), screenshots (`store/screenshots/*.png`), trailers (`store/trailers/*`), and **What's new** (`store/release-notes/vX.Y.Z.txt`).
   - **Submission options -> Notes for certification:** Use `notesForCertification` from `store/listing.json` (covering `runFullTrust`, `privateNetworkClientServer`, `internetClient`, and tester steps).
3. Verify `https://shmuelie.github.io/dev-tunnel-ui/PRIVACY.html` is publicly accessible without authentication, then click **Submit to the Store** (or **Publish** after certification).
