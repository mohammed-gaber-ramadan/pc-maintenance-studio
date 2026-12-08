# Release checklist - PC Maintenance Studio 2.0.0

Updated 2026-12-09. Status: **unsigned release candidate, suitable for a GitHub pre-release only.** Build, automated tests, installer validation, package verification, the packaged recovery self-test and UI checks pass. Stable publication still needs a clean-machine pass and trusted signing (see "Open gates").

Roadmap results per milestone: [ROADMAP_COMPLETION_REPORT.md](ROADMAP_COMPLETION_REPORT.md).

## Candidate packages (not committed; attach to a release)

| File | SHA-256 |
|---|---|
| dist/installer/PCMaintenanceStudio-2.0.0-x64.msi | ac12348bbae98e9fafb07511391c7b87c3b45293ebaf7e78cee14e219b78b679 |
| dist/PCMaintenanceStudio-2.0.0-win-x64-portable.zip | 0aa046d8fcc8a88fd8bbad8685cf6938258004d2636babee5f3ccdb3173b6b22 |
| dist/PCMaintenanceStudio-2.0.0-win-x64/PCMaintenanceStudio.exe | d4640d319b8ff2a07d190173d7618cc3882d313ec567e3ff56b37a60815591d9 |

Copies are kept in dist/candidates/2.0.0 with SHA256SUMS.txt, SIGNING-STATUS.txt and VERIFICATION-STATUS.txt. Evidence: docs/evidence/2.0.0.

The published v1.0.1 packages are unchanged and preserved in dist/v1.0.1-published (MSI f501b834…2c78, ZIP 54f08e3e…6cf7).

## Checks run for 2.0.0

- [x] Release build (`scripts/build-release.ps1`, no skip switches): 0 warnings, 0 errors; **178/178 automated tests passed**; MSI Windows Installer (ICE) validation passed.
- [x] `scripts/verify-packages.ps1`: payload identical in published folder, ZIP and MSI; checksums match; MIT license in the ZIP, the installed file and the installer dialog; runtime notices unchanged; per-user scope; file version 2.0.0.0.
- [x] `scripts/verify-upgrade.ps1` from the published 1.0.1 MSI: same upgrade code and scope, new product code, major upgrade, stable component GUIDs (static check; nothing installed).
- [x] Packaged program `--self-test`: Recycle Bin removal and restore, registry backup/remove/restore, junction not followed, interrupted cleanup recovered without repeating (all disposable fixtures).
- [x] Packaged program `--screenshot` start check; packaged `--scheduled-snapshot` with scheduling on (snapshot saved) and off (nothing scanned).
- [x] UI checks on the final code, English and Arabic: storage (real C: scan, preliminary results, responsiveness, cancel), plans (review, journaled run, History restore, interrupted-run recovery), apps (Store list, update matching and an approved update against a stand-in WinGet, missing WinGet), automation (schedule on/off, snapshots, alert, comparison, redacted diagnostics), and the existing cleanup-guidance check.
- [x] Signing status checked: exe and MSI **UNSIGNED** (no certificate supplied).

## Open gates

1. **Clean-machine cycle — not run.** Windows Sandbox is not enabled on the development PC and no clean VM was available. Next action: enable *Windows Sandbox* (Settings › System › Optional features › More Windows features; administrator + restart), then run `powershell -ExecutionPolicy Bypass -File scripts\sandbox\run-in-windows-sandbox.ps1`. It installs 1.0.1, upgrades to 2.0.0, checks settings/history/backups are kept, runs the self-test and scheduled-run checks, uninstalls, and starts the portable edition; results go to checks-logs/clean-machine-2.0.0.
2. **Trusted signing — not available.** Needs a publisher certificate or signing service; set `PCMS_SIGN_THUMBPRINT` or `PCMS_SIGN_PFX`/`PCMS_SIGN_PFX_PASSWORD` and rerun the release script and the checks above.
3. **GitHub Actions workflow — never run.** It is committed but nothing was pushed; its first run happens on the first push.
4. **Not verified:** a real application update through WinGet (only a stand-in script was used), the Task Scheduler actually firing at the scheduled time (the task was created/removed and the command run directly), behaviour with the network disconnected (the scheduled run uses no network code), and the v1.1 usability study (no participants).
5. **License review:** the MIT license text is standard; no independent legal review is claimed.
