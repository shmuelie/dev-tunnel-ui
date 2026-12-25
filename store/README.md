# Microsoft Store Listing Assets & Metadata

This directory is the single source of truth for everything submitted for **DevTunnel UI** (Store ID `9NHFN4LMWL5M`, package identity `56889Shmuelie.DevTunnelUI`) in Microsoft Partner Center.

## Contents

| Path | Purpose |
|------|---------|
| `listing.json` | Canonical Partner Center metadata: product identity alignment, app properties, certification notes, `en-US` Store copy, features, keywords, hardware notes, visual asset inventory, and trailer metadata |
| `listing.schema.json` | Closed Draft 2020-12 JSON Schema for `listing.json` |
| `privacy-policy.txt` | Plain-text mirror of the public Privacy Policy (`PRIVACY.md` / `https://shmuelie.github.io/dev-tunnel-ui/PRIVACY.html`) |
| `assets/` | 7 Partner Center Store logos and promotional artwork (`Icon` 300×300, `StoreLogo9x16` 1440×2160, `StoreLogoSquare` 1080×1080, text-free `PromotionalArt16x9` 1920×1080, `SquareIcon358X358` 358×358, text-free `BackgroundImage1000X800` 1000×800, and `PromotionalArtwork414X180` 414×180) |
| `screenshots/` | Authentic live-captured `1920 × 1080` WinUI 3 desktop screenshots |
| `trailers/` | Partner Center-compliant `1920 × 1080` H.264 High Profile / AAC-LC stereo trailers, `1920 × 1080` PNG thumbnails, and WebVTT captions |
| `release-notes/` | Per-release plain-text "What's new" notes (`vX.Y.Z.txt`, ≤ 1,500 characters) shared verbatim with GitHub Releases |

## Scripts

```powershell
# Regenerate MSIX package icons (src/DevTunnelUi.App/Assets) and 7 Store artwork PNGs (store/assets/)
pwsh .\scripts\New-StoreAssets.ps1 -Scope All

# Recapture authentic live 1920x1080 WinUI 3 screenshots (requires interactive desktop >= 1920x1080)
pwsh .\scripts\New-StoreScreenshots.ps1

# Regenerate Partner Center MP4 trailer, thumbnail, and WebVTT captions (requires ffmpeg)
pwsh .\scripts\New-StoreTrailers.ps1

# Draft plain-text "What's new" release notes from CHANGELOG.md
pwsh .\scripts\New-StoreReleaseNotes.ps1

# Validate all Partner Center text limits, dimensions, MP4/VTT specs, privacy parity, and manifest alignment
pwsh .\scripts\Test-StoreListing.ps1

# Run release-notes and validator policy regression self-tests
pwsh .\scripts\New-StoreReleaseNotes.ps1 -SelfTest
pwsh .\scripts\Test-StoreListing.ps1 -SelfTest

# Build a delta-only submission bundle (only items changed since the last run/baseline)
pwsh .\scripts\Build-StoreSubmissionBundle.ps1

# Build a delta bundle against a specific prior release ZIP or listing-state.json
pwsh .\scripts\Build-StoreSubmissionBundle.ps1 -PreviousStatePath .\DevTunnelUi_1.0.0.0_store-listing.zip

# Force a full baseline bundle containing every asset and field
pwsh .\scripts\Build-StoreSubmissionBundle.ps1 -Full

# Run bundler delta/full self-tests and Partner Center API client unit tests
pwsh .\scripts\Build-StoreSubmissionBundle.ps1 -SelfTest
node --test scripts/Ci/Submit-MicrosoftStore.test.mjs
```

## Outputs for Manual & Automated Submission

`scripts/Build-StoreSubmissionBundle.ps1` produces `out/store-listing/DevTunnelUi_<version>.0_store-listing.zip`. By default, each run compares against `-PreviousStatePath` (a prior `*_store-listing.zip` or `listing-state.json`) or `out/store-listing/last-listing-state.json` from the previous local run so **only changed fields and binary assets are packaged**:

- `listing-state.json` — Complete canonical cross-PowerShell SHA-256 snapshot of all listing fields and source assets.
- `changes.json` — Structured diff summary (`mode`, `baselineVersion`, `hasChanges`, added/updated/removed fields & assets, and unchanged counts).
- `partner-center-guide.md` — Copy-paste worksheet showing only the sections and assets changed since the baseline (or everything in `-Full` mode).
- `bundle-manifest.json` — SHA-256 checksums of every file included in the ZIP.
- **Included only when changed (or `-Full`)**: `submission-api.json` (true-delta Submission API patch with `PendingUpload`/`Uploaded`/`PendingDelete` statuses), `properties.json`, `release-notes.txt`, `privacy-policy.txt`, and only added/modified files under `assets/`, `screenshots/`, and `trailers/`.
