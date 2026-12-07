# Release checklist - PC Maintenance Studio 1.0.1

Updated 2026-12-07. Status: **unsigned release candidate; build, automated tests and installer validation pass.** A clean-machine install/removal check of this exact installer is still open (see "Remaining gates").

## Packages

Built by `scripts/build-release.ps1` (no skip switches) on 2026-12-07 11:48 UTC, paths relative to the repository root. Build output is not committed to git; attach these files to the GitHub release instead.

| File | SHA-256 |
|---|---|
| dist/installer/PCMaintenanceStudio-1.0.1-x64.msi | f501b834474c70dfe81006cf8fc65517b11702af37df4e641480f9222f642c78 |
| dist/PCMaintenanceStudio-1.0.1-win-x64-portable.zip | 54f08e3e00b10924b3269e9198e93b0d50ba9aa876226c257994b30a92225cf7 |
| dist/PCMaintenanceStudio-1.0.1-win-x64/PCMaintenanceStudio.exe | d91c60df09cbb733cca439e4b95d0e40c94bef8b8d2d3ffbbc7ed44341066794 |

Also produced: dist/SHA256SUMS.txt, dist/SIGNING-STATUS.txt, dist/VERIFICATION-STATUS.txt.

The MSI installs per user (no administrator needed) with a Start menu shortcut. Both editions include the executable, the freeware license, the user guide, starting instructions, and the .NET runtime licenses and third-party notices. Settings, history and recovery backups live in %LOCALAPPDATA%\PC Maintenance Studio and are intentionally kept after uninstall.

## Checks performed for this build (2026-12-07)

Logs under checks-logs/ are kept on the build machine and are not committed to git.

- [x] `dotnet build` (Release): 0 warnings, 0 errors.
- [x] Automated tests: **104 of 104 passed**, 0 failed, 0 skipped, inside the release script (log: checks-logs/release-1.0.1-git.log, results: checks-logs/release.trx). This includes the registry integration tests (sample-app uninstall, leftover discovery, backup/delete/restore) that were blocked in the 2026-11-29 session. The 8.3 short-name test returns early where short names are disabled on the test drive, so it does not prove 8.3 coverage.
- [x] Self-contained single-file publish and MSI build: 0 warnings, 0 errors.
- [x] MSI Windows Installer (ICE) validation: **passed** (normal validation, not suppressed).
- [x] scripts/verify-packages.ps1: all eight shared files are byte-identical across the published folder, the ZIP and the extracted MSI; SHA256SUMS.txt matches; MSI scope perUser; executable version 1.0.1.0; embedded license matches LICENSE.txt (log: checks-logs/integrity-1.0.1-git.log).
- [x] The packaged executable starts, draws the Dashboard with real data and exits with code 0 (`--screenshot`).
- [x] The copy of 1.0.1 already installed on the development PC from the installer is byte-identical to this build's executable (same SHA-256). That PC's History shows real cleanups and a completed guided uninstall made with this version.
- [x] Signing status checked: exe and MSI are **UNSIGNED** (no certificate supplied; none generated; no Windows trust settings changed).

## Remaining gates

1. **Clean-machine install cycle.** On a disposable Windows 11 x64 VM (or Windows Sandbox): compare hashes, install the MSI as a standard user, confirm Start menu entry and version, run a disposable cleanup and a guided uninstall of a disposable sample app, accept and decline a UAC prompt, then remove the app from Settings > Apps and confirm the program files, shortcut and registration are gone while %LOCALAPPDATA%\PC Maintenance Studio stays. Not run here because the development PC already has the app installed and in use.
2. **Signing (optional but recommended).** Public downloads are unsigned, so SmartScreen will warn. Trusted signing needs a certificate or signing service tied to the publisher identity; set PCMS_SIGN_THUMBPRINT or PCMS_SIGN_PFX/PCMS_SIGN_PFX_PASSWORD, rerun scripts/build-release.ps1, and repeat the checks above on the signed files. Reference: https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options
3. **License review.** LICENSE.txt was written at the owner's request; it is not independently legally reviewed.

Runtime licensing reference: https://github.com/dotnet/core/blob/main/license-information.md
