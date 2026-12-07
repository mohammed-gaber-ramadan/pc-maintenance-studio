# Publishing to GitHub

The repository is prepared locally: branch `main` with all source, docs and scripts, and an annotated tag `v1.0.1`.
Build output (`bin/`, `obj/`, `dist/`), local package caches and check logs are excluded by `.gitignore`;
the installer and ZIP are attached to the GitHub release instead of being committed.

## 1. Create an empty repository on GitHub

On github.com: **New repository**, name it (for example `pc-maintenance-studio`), choose Public or Private,
and leave *Add a README*, *.gitignore* and *license* **unticked** (the repository already has them).

## 2. Push the code and the tag

From this folder (the one containing `PcMaintenanceStudio.csproj`), replacing `YOUR-ACCOUNT`:

```powershell
git remote add origin https://github.com/YOUR-ACCOUNT/pc-maintenance-studio.git
git push -u origin main
git push origin v1.0.1
```

## 3. Create the release

**On the website:** *Releases* > *Draft a new release* > choose tag `v1.0.1` > title `PC Maintenance Studio 1.0.1` >
paste the contents of `docs/release-body-1.0.1.md` > attach these three files:

- `dist/installer/PCMaintenanceStudio-1.0.1-x64.msi`
- `dist/PCMaintenanceStudio-1.0.1-win-x64-portable.zip`
- `dist/SHA256SUMS.txt`

Tick **Set as a pre-release** until the clean-machine check and signing in `docs/RELEASE_CHECKLIST.md` are done,
then edit the release and untick it.

**Or with the GitHub CLI** (`gh`, signed in with `gh auth login`):

```powershell
gh release create v1.0.1 `
  dist\installer\PCMaintenanceStudio-1.0.1-x64.msi `
  dist\PCMaintenanceStudio-1.0.1-win-x64-portable.zip `
  dist\SHA256SUMS.txt `
  --title "PC Maintenance Studio 1.0.1" --notes-file docs\release-body-1.0.1.md --prerelease
```

## Before uploading

Confirm the files are the ones that were checked (run in PowerShell from this folder):

```powershell
Get-FileHash dist\installer\PCMaintenanceStudio-1.0.1-x64.msi, dist\PCMaintenanceStudio-1.0.1-win-x64-portable.zip |
  Format-Table Hash, Path
Get-Content dist\SHA256SUMS.txt
```

The hashes must match. If you rebuild with `scripts/build-release.ps1` (for example after signing),
the MSI and ZIP hashes change: update `docs/release-body-1.0.1.md` and `docs/RELEASE_CHECKLIST.md` with the new
`dist/SHA256SUMS.txt` values before publishing.

## Later releases

1. Change `<Version>` and `<FileVersion>` in `PcMaintenanceStudio.csproj` (the installer and file names follow it).
2. Add a section to `RELEASE_NOTES.md` and write `docs/release-body-X.Y.Z.md`.
3. Run `powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1` (tests and installer validation must pass).
4. Commit, `git tag -a vX.Y.Z -m "PC Maintenance Studio X.Y.Z"`, push `main` and the tag, then create the release as above.
