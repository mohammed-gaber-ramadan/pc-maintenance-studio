# Roadmap completion report – PC Maintenance Studio

Prepared 2026-12-09 for the roadmap in [ROADMAP.md](ROADMAP.md), following [CRAFT_ANYTHING_ROADMAP_PROMPT.md](CRAFT_ANYTHING_ROADMAP_PROMPT.md).

## Summary

| Milestone | Status | Commit | Candidate |
|---|---|---|---|
| v1.0.2 Repeatable Windows distribution | **Partial** – built and verified locally; clean-machine cycle and signing blocked | `183c7d6` | 1.0.2 (ZIP kept; MSI overwritten, see notes) |
| v1.1 Storage Intelligence | **Completed** (acceptance criteria verified); usability study not run | `592354c` | 1.1.0 (ZIP kept) |
| v1.2 Maintenance Plans and Recovery | **Completed** | `5644a0d` | 1.2.0 (ZIP kept) |
| v1.3 Application Lifecycle | **Completed** (verified with a stand-in WinGet; no real app updated) | `83ec857` | 1.3.0 (ZIP kept) |
| v2.0 Diagnostics and Automation | **Partial** – implemented and tested; a real timed Task Scheduler trigger and a network-disconnected run were not observed | `b899f3a` | **2.0.0 (MSI + ZIP)** |

**GitHub: no release was published, nothing was pushed, and no tag was created or changed.** The published `v1.0.1` tag and its downloads are untouched. All work is in local commits on `main` (which tracks `origin/main`): `98415fb` (roadmap documents as provided) through `b899f3a`, plus the documentation commit containing this report.

Final candidate: **2.0.0**, unsigned, suitable for a GitHub *pre-release* only. Stable publication requires the clean-machine cycle and trusted signing (roadmap rule).

## Baseline

- Git root `D:\Craft Anything Projects\PC Maintenance Studio\app`, branch `main` tracking `origin/main` at `62adc8a` (MIT license commit), clean working tree except the two new roadmap documents, which were committed unchanged (`98415fb`).
- Published v1.0.1 (tag on `b1de1a8`): 104/104 tests and ICE validation on 2026-12-07. Its MSI and ZIP were preserved byte-for-byte in `dist/v1.0.1-published` and used as the upgrade baseline (MSI SHA-256 f501b834…2c78).
- GitHub releases could not be inspected from here (the request to list them was declined); the baseline relies on ROADMAP.md and the local tag.
- Tooling: .NET SDK 11.0.100 targeting net10.0-windows (LTS), WiX 5.0.2, WinGet v1.30.310. Windows Sandbox is not enabled on this PC.

## v1.0.2 – Repeatable Windows distribution: Partial

Delivered
- Version 1.0.2; MIT text verified in the portable ZIP, the installed LICENSE.txt and the MSI license dialog; .NET runtime licenses/notices checked unchanged (`scripts/verify-packages.ps1`).
- Windows GitHub Actions workflow `.github/workflows/windows-ci.yml` (build, tests, release script with ICE validation, package verification, informational self-test, artifacts).
- `scripts/verify-upgrade.ps1`: static upgrade check (upgrade code, scope, new product code, major upgrade, stable component GUIDs).
- Clean-machine kit `scripts/sandbox/run-in-windows-sandbox.ps1` + `clean-machine-test.ps1`: hashes, install 1.0.1, seed settings/history/backup, upgrade, data preserved, start, self-test, scheduled-run check, uninstall (program, shortcut and Apps entry gone; data kept), portable start.
- Built-in `--self-test` (disposable fixtures) and a Recycle Bin restore engine.

Checks actually run (evidence `docs/evidence/1.0.2`): release build with 110/110 tests, ICE validation passed, package verification passed, upgrade check from 1.0.1 passed, packaged self-test passed, packaged start check passed.

Not run / blocked
- **Clean Windows 11 VM or Sandbox cycle (install, upgrade from 1.0.1, removal, recovery): not run.** Blocker: Windows Sandbox not enabled (needs administrator and a restart); no clean VM available. Exact next action: enable Windows Sandbox, then run `scripts\sandbox\run-in-windows-sandbox.ps1` (defaults to the project version, now 2.0.0).
- **Trusted signing: unavailable** – no owner-supplied certificate. Candidates are explicitly UNSIGNED (`SIGNING-STATUS.txt`).
- **CI on GitHub: never executed** (no push).

## v1.1 – Storage Intelligence: Completed (usability unverified)

Delivered: new Storage section (Ctrl+2) with read-only multi-drive/folder scanning, preliminary results as folders finish, cancel that keeps partial results, squarified treemap with a keyboard list (Enter/Backspace), largest files (kind, size, age, name filters) and largest folders (size, path, "without large subfolders"), size on disk vs file size, hard links counted once (files ≥ 1 MB checked), sparse/compressed measured, cloud placeholders never opened for download (online size reported separately), junctions/links never followed, unreadable folders counted and listed, the unmeasured part of used space stated; local metadata-only snapshots (folder sizes, no file names) with retention; growth comparison that ranks the most specific growing folders and splits the volume's used-space change into explained and unaccounted parts with reasons; links from recognised folders to existing Disk Cleanup categories (no removal scope added). English/Arabic, help and user guide.

Checks actually run (evidence `docs/evidence/1.1.0`, `docs/evidence/2.0.0/storage-*.json`)
- Seeded fixture: top five growing folders ranked exactly (`StorageTests.Top_five_growing_folders_are_ranked_correctly_on_a_seeded_fixture`); accounted/unaccounted split; different-volume handling; snapshots contain no file names; retention.
- Junction not followed, hard link counted once, sparse file measured, unreadable folder reported, cloud placeholder classification from attributes, cancellation, progress.
- UI check on the real C: drive (both languages): preliminary rows while scanning, cancel stopped in ~60 ms, partial result marked, no snapshot saved for a partial scan, longest UI-thread pause 263 ms.
- Real full scan of C: in the app: 876,884 files in 53.8 s; growth comparison on a seeded fixture shown in the app (+137.1 MB used, +137.0 MB explained).

Not verified: real OneDrive placeholders (no cloud provider in tests; classification tested by attributes); **usability study (4 of 5 participants): not run – no participants were available.**

## v1.2 – Maintenance Plans and Recovery: Completed

Delivered: *Clean selected…* builds a reviewable plan (exact items, size, method, recovery, reasons for ineligible items, estimates of space freed now vs moved to the Recycle Bin, per-item unticking, explicit acknowledgement for permanent deletion); a plan runs once, only included eligible items, each revalidated immediately before acting (elevated helper revalidates protected categories); durable append-only journal flushed before each action; startup recovery reports interrupted runs in History and tells the person, never repeating or resuming anything; distinct outcomes (Recycle Bin, permanently removed, skipped, failed) and the measured change in free disk space; restore of recycled files from History (never overwriting) and a *Restored* outcome.

Checks actually run (evidence `docs/evidence/1.2.0`, `docs/evidence/2.0.0/plans-*.json`)
- `PlanTests`: eligibility and estimates; only confirmed eligible items executed; plan runs once; item changed after review skipped; simulated crash after a durable intent (files not processed remain, nothing counted as freed that wasn't confirmed, nothing to recover on the next start); recovery after a real stop checks true state (recorded, confirmed in Recycle Bin, gone-but-unconfirmed not counted); cancellation; declined administrator permission.
- Recycle Bin restore tests (byte-for-byte, never overwrite, not-in-bin); registry backup/remove/restore in the self-test.
- UI check (both languages): review window, unticking, permanent acknowledgement, journaled run, restore from History, interrupted run reported on window open.

Remaining: leftover removal after uninstall keeps its existing reviewed flow and is not yet journaled.

## v1.3 – Application Lifecycle: Completed (stand-in WinGet)

Delivered: Installed Apps tabs (Desktop apps unchanged, Store apps, Updates); read-only current-user Store/MSIX inventory via FindPackagesByPackageFamily/GetPackagePathByFullName and package manifests (name, publisher, version, install date, source, kind); on-demand WinGet discovery from the `winget` source with column-aware parsing; exact single-app matching (ambiguous, version mismatch, unknown version, shortened id, unmatched → read-only with reason); individually confirmed updates by exact id and source; cancel only while downloading; documented WinGet return codes mapped (restart required, restart then retry, cancelled, not applicable, in use, no network, source unavailable, policy, agreements, failed); success confirmed against the registered version; missing WinGet and unreachable sources explained; History entries. Leftover evidence and protection of shared/ambiguous items are unchanged from 1.0 and still covered by `LeftoverTests`.

Checks actually run (evidence `docs/evidence/1.3.0`, `docs/evidence/2.0.0/apps-*-sanitized.json`)
- Store inventory equals Windows' `Get-AppxPackage` for the current user (apps, excluding frameworks/resources/bundles) on the development PC.
- `WingetTests`: real output layout, versions with spaces, wide characters, second (pinned) table, matching rules, exit-code mapping, missing WinGet, unreachable source, exact-id arguments, restart required, cancel during download, cancel after installer start, confirmation against registered version.
- UI check (both languages) with a stand-in WinGet script: one runnable exact match, read-only reasons, approved update recorded, missing WinGet explained. WinGet return codes were confirmed with the local `winget error` command.

Not verified: **an update of a real installed application** (deliberately not done on the development PC); Store/MSIX update or uninstall (out of scope: read-only).

## v2.0 – Diagnostics and Automation: Partial

Delivered: opt-in scheduled read-only snapshots (Settings; off by default) through a per-user Task Scheduler task running `--scheduled-snapshot` daily or weekly; disabling removes the task and a run started anyway exits without scanning; shared scan lock so a scheduled run never overlaps another scan; retention; run log; configurable folder/drive growth alerts with suppression, shown on the Dashboard (Show in Storage, Dismiss); before-and-after HTML report from Storage › Growth; diagnostic report with a redacted preview (user name, computer name, profile path, e-mail, SID), saved only by the person.

Checks actually run (evidence `docs/evidence/2.0.0`)
- `AutomationTests`: off by default; disabled schedule never scans; overlap skipped while the lock is held; runs save snapshots, alert, suppress a repeat, re-alert on a doubled jump, keep retention; on/off creates/removes the task (stand-in); **the real Windows Task Scheduler** task created for the user and removed when turned off (uniquely named, verified gone); report HTML-encoding and unaccounted line; redaction; diagnostic report redacted.
- UI check (both languages): schedule on/off, two snapshots from Settings, alert on the Dashboard opening its comparison, off → task removed and scheduled start does nothing, diagnostic preview redacted.
- Packaged 2.0.0 `--scheduled-snapshot`: on → snapshot saved; off → nothing scanned (`packaged-scheduled-run.json`).

Not verified: the task **firing at its scheduled time** (creation/removal and the command were verified separately); **offline behaviour with the network disconnected** (the scheduled run contains no network code; not exercised offline). Follow-up experiments kept out of scope as the roadmap allows: app-managed quarantine, local explanation assistant, NTFS USN acceleration.

## Packages

Final candidate 2.0.0 (also copied to `dist/candidates/2.0.0`):

| File | SHA-256 |
|---|---|
| dist/installer/PCMaintenanceStudio-2.0.0-x64.msi | ac12348bbae98e9fafb07511391c7b87c3b45293ebaf7e78cee14e219b78b679 |
| dist/PCMaintenanceStudio-2.0.0-win-x64-portable.zip | 0aa046d8fcc8a88fd8bbad8685cf6938258004d2636babee5f3ccdb3173b6b22 |
| dist/PCMaintenanceStudio-2.0.0-win-x64/PCMaintenanceStudio.exe | d4640d319b8ff2a07d190173d7618cc3882d313ec567e3ff56b37a60815591d9 |

Intermediate candidates (hashes in `docs/evidence/<version>/SHA256SUMS.txt`): 1.0.2, 1.1.0, 1.2.0, 1.3.0. Their ZIPs and published folders remain in `dist/` and match those hashes; **their MSIs no longer exist** because each installer build cleared `dist/installer`. The release script now copies every candidate to `dist/candidates/<version>`.

- License: MIT in source and all packages from 1.0.2 (verified in ZIP, installed file and MSI dialog); v1.0.1 downloads keep their original freeware terms.
- Signing: **UNSIGNED** (exe and MSI); no certificate supplied, none generated, no trust settings changed.
- Clean-machine tests: **not run** (see v1.0.2).
- Release publication: **none**.

## Final verification run (2.0.0, 2026-12-09)

Release script: 178/178 tests, 0 warnings, 0 errors, ICE passed. `check-candidate.ps1`: package verification, upgrade check from 1.0.1, packaged self-test (4/4 steps) and start check passed. UI checks on final code: storage, plans, apps, automation (EN and AR) and cleanup-guidance (EN) all passed.

## Remaining work and next actions

1. Enable Windows Sandbox (or provide a clean Windows 11 x64 VM) and run `scripts\sandbox\run-in-windows-sandbox.ps1`; keep `checks-logs/clean-machine-2.0.0/results.json`.
2. Obtain a code-signing certificate or signing service, set the signing variables, rebuild and repeat the checks.
3. Push `main`, confirm the GitHub Actions run, then publish 2.0.0 as a pre-release following `docs/GITHUB_RELEASE.md`.
4. Run the v1.1 usability study (target 4 of 5 participants) and record observations.
5. On a disposable VM: approve one real WinGet update, let a scheduled snapshot fire at its time, and run a scheduled snapshot with the network disconnected.
6. Consider journaling leftover removal; evaluate quarantine, an explanation assistant and USN acceleration as experiments.
7. One 64-byte file from an older version of a cleanup test (`pcms-test-recycle.tmp`) remains in the development PC's Recycle Bin; removing it needed approval for a deletion outside the project, so it was left. The test now restores its file.
