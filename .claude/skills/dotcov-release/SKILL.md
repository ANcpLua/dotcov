---
name: dotcov-release
description: >-
  Use when preparing, tagging, publishing, recovering, or verifying a DotCov
  release: bumping `VersionPrefix` and `PackageReleaseNotes` in
  `Directory.Build.props`, updating `.github/actions/badge/action.yml`,
  `README.md`, and `docs/releases/X.Y.Z.md`, running `ReleaseVersionTests`,
  triggering a `vX.Y.Z` tag or `workflow_dispatch` on
  `.github/workflows/nuget-publish.yml`, verifying all 7 packages (`DotCov`,
  `DotCov.Fallout`, `DotCov.Tool`, and `osx-arm64`/`linux-x64`/`linux-arm64`/
  `any`), checking `verify-published` and `verify_publication.py`, or moving a
  failed unpublished tag with `--force-with-lease`. Not for routine builds,
  skill edits, or CI-only changes (use dotcov-ci-workflows).
---

# DotCov release

Checked against `ANcpLua/dotcov` (`c893c14`, 2026-12-23). Read
`.github/workflows/nuget-publish.yml` at the target ref before acting: the selected
ref determines both the workflow and the packed source.

## Pre-flight and tag recovery

1. Confirm requested version (`X.Y.Z`), source commit/ref, and whether this task is
   **preparation-only** or **publication**.
2. Inspect existing git tags (`git tag -l 'v*'`), GitHub Releases, and NuGet package
   versions for all 7 package IDs before tagging. Never move a tag once any package
   for that version or its GitHub Release exists; `--skip-duplicate` on NuGet push
   does not prove a package came from this commit.
3. **Failed, wholly unpublished tag recovery:** reuse the version only after confirming
   publishing never ran, every expected package ID/version is absent from the feed,
   and no GitHub Release exists. Fix the defect with every required check intact, then
   move the unpublished tag with `--force-with-lease` pinned to the verified old tag
   SHA. If publication started or state is uncertain, stop recovery and establish what
   shipped first.

## Versioned files

Update all four files together before tagging:

| File | What to update | Checked by `ReleaseVersionTests`? |
| --- | --- | :---: |
| `Directory.Build.props` | `VersionPrefix` and `PackageReleaseNotes` summary | `VersionPrefix` yes; release-notes summary no |
| `.github/actions/badge/action.yml` | `inputs.version.default` | Yes |
| `README.md` | `ANcpLua/dotcov/.github/actions/badge@vX.Y.Z` and release-notes link to `docs/releases/X.Y.Z.md` | Yes |
| `docs/releases/<version>.md` | Complete release notes (required by the `release` job after NuGet push) | File existence only; content no |

Run focused verification via `dotnet tool restore` then
`dotnet fallout Test --filter 'FullyQualifiedName~DotCov.Tests.ReleaseVersionTests'`
(compiling is included; no separate `dotnet build` step needed). For broader code
changes also run `dotnet fallout Coverage` and `dotnet fallout Warnings`.

## Seven-package release set

Derive the package set from `.github/workflows/nuget-publish.yml` and
`src/DotCov.Tool/DotCov.Tool.csproj` (7 NuGet IDs as of 4.8.1):

| Package ID | Type / runtime | Notes |
| --- | --- | --- |
| `DotCov` | Library (`net10.0`) | Packed by `pack-rest` |
| `DotCov.Fallout` | Fallout component (`net10.0`) | Packed by `pack-rest` |
| `DotCov.Tool.osx-arm64` | Native AOT RID tool | Packed on macOS arm64 (`pack-tool-native`) |
| `DotCov.Tool.linux-x64` | Native AOT RID tool | Packed on Linux x64 (`pack-tool-native`) |
| `DotCov.Tool.linux-arm64` | Native AOT RID tool | Packed on Linux arm64 (`pack-tool-native`) |
| `DotCov.Tool.any` | Portable CoreCLR fallback | Packed by `pack-rest` |
| `DotCov.Tool` | Tool pointer package | **Published last** in `publish-pointer` |

- `DotCov.Tool.csproj` sets `CreateRidSpecificToolPackages=false` when
  `$(RuntimeIdentifier)` is empty so a pointer pack does not fail on .NET 11 SDK with
  `MSB4006`; `-r <rid>` packs keep their suffixed ID and `DotnetToolRidPackage` type.
- `scripts/pack.sh` packs only the tool family, wipes `nupkgs/`, skips Linux AOT
  without reachable Docker, and publishes if `NUGET_KEY` is set — it is **not** a
  complete release verification.

## Triggers and publication order

Use exactly one trigger when publication is requested:

- **Full release (NuGet + GitHub Release):** push tag `v<version>` at the verified
  commit. The `release` job runs after `verify-published`, reads
  `docs/releases/<version>.md`, and leaves an existing GitHub Release unchanged.
- **Package-only publication:** manually dispatch `nuget-publish.yml` on the target
  branch with `version` (no `v` prefix). Dispatching against a tag also satisfies
  `github.ref_type == 'tag'` for `release` — ensure tag and `version` match.

Keep the `nuget` environment and OIDC trusted-publishing flow intact:
`publish-subpackages` pushes all 4 RID/fallback packages plus both libraries, then
runs `.github/scripts/verify_publication.py` (up to 5 fresh-process 4-minute windows
checking public indexes, registration, downloads, and source commits; pending is not
success and wrong metadata fails immediately) before `publish-pointer` pushes
`DotCov.Tool`.

## Post-publish verification and handoff

1. Require `verify-published` to pass: it checks all 7 public packages, installs the
   published native tool from nuget.org, compares the native binary against its
   package, checks `--version`, a captured report, both gate outcomes, and runs
   `.github/tests/startup_coverage.py` through the public native tool.
2. Inspect individual job and step conclusions — a green workflow where publish steps
   were skipped or duplicate-skipped does not prove new publication.
3. Verify public feed availability, install the exact version into an isolated tool
   path, confirm `--version`, exercise a real report or changed CLI path, and record
   tested runtime + exit codes.
4. Report exact commit, version, and workflow URL, separating **NuGet availability**,
   **GitHub Release status**, **installed-tool verification**, and any indexing delays
   or unverified platforms. For preparation-only work, state explicitly that nothing
   was published. If workflow edits are needed, also load `dotcov-ci-workflows`.

Attribution: adapted from Fallout-build (`MIT`), see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and [LICENSE](LICENSE).
