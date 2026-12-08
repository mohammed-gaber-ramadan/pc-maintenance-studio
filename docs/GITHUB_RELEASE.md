# Publishing to GitHub

`main` tracks `origin/main` (https://github.com/mohammed-gaber-ramadan/pc-maintenance-studio). The published
`v1.0.1` tag and its downloads must not be changed. See the [roadmap completion report](ROADMAP_COMPLETION_REPORT.md)
for the local verification of the 2.0.0 candidate and [GitHub Releases](https://github.com/mohammed-gaber-ramadan/pc-maintenance-studio/releases)
for publication status.

Build output (`bin/`, `obj/`, `dist/`), local package caches and check logs are excluded by `.gitignore`;
installers and ZIPs are attached to a GitHub release instead of being committed.

## 1. Push the commits

```powershell
git push origin main
```

This also starts the Windows workflow in `.github/workflows/windows-ci.yml` (build, tests, packages, package
verification). Check its result under the repository's *Actions* tab.

## 2. Tag and publish the 2.0.0 pre-release

Confirm the files are the checked ones first:

```powershell
Get-FileHash dist\candidates\2.0.0\PCMaintenanceStudio-2.0.0-x64.msi, dist\candidates\2.0.0\PCMaintenanceStudio-2.0.0-win-x64-portable.zip
Get-Content dist\candidates\2.0.0\SHA256SUMS.txt
```

Then tag the commit the packages were built from and create the release:

```powershell
git tag -a v2.0.0 b899f3a -m "PC Maintenance Studio 2.0.0 (pre-release)"
git push origin v2.0.0
gh release create v2.0.0 `
  dist\candidates\2.0.0\PCMaintenanceStudio-2.0.0-x64.msi `
  dist\candidates\2.0.0\PCMaintenanceStudio-2.0.0-win-x64-portable.zip `
  dist\candidates\2.0.0\SHA256SUMS.txt `
  --title "PC Maintenance Studio 2.0.0" --notes-file docs\release-body-2.0.0.md --verify-tag --prerelease
```

Or on the website: *Releases* › *Draft a new release* › tag `v2.0.0` › paste `docs/release-body-2.0.0.md` ›
attach the three files › tick **Set as a pre-release**.

Keep it a pre-release until the open gates in `docs/RELEASE_CHECKLIST.md` pass (clean-machine cycle and
trusted signing). If you rebuild (for example after signing), the MSI and ZIP hashes change: update
`docs/release-body-2.0.0.md` and `docs/RELEASE_CHECKLIST.md` from the new `SHA256SUMS.txt` before publishing.

Intermediate versions 1.0.2–1.3.0 were built and checked locally (evidence in `docs/evidence/<version>`);
only their ZIPs are still on disk, so publishing them is not recommended. Release notes for 1.0.2 exist in
`docs/release-body-1.0.2.md` if you want that version too (rebuild it from commit 183c7d6 first).

## Later releases

1. Change `<Version>` and `<FileVersion>` in `PcMaintenanceStudio.csproj` (the installer and file names follow it).
2. Add a section to `RELEASE_NOTES.md` and write `docs/release-body-X.Y.Z.md`.
3. Run `scripts\build-release.ps1`, then `scripts\check-candidate.ps1` (files are kept in `dist\candidates\X.Y.Z`).
4. Run `scripts\sandbox\run-in-windows-sandbox.ps1` for the clean-machine cycle.
5. Commit, tag `vX.Y.Z`, push `main` and the tag, then create the release as above.
