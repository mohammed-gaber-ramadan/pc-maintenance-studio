# PC Maintenance Studio - Release notes

## 2.0.1 - Store app inventory fix (unsigned pre-release)

- Installed Apps now queries Windows Package Manager for the current user's Store and MSIX registrations. This includes registered apps that were missing from the registry index used in 2.0.0.
- The inventory remains read-only and supports showing framework and resource packages on request.
- The README now links to the development governance guide, which covers code review, testing, and release approval.

## 2.0.0 - Diagnostics and Automation (2026-12-09, unsigned candidate)

- **Opt-in scheduled snapshots** (Settings; off by default): a per-user Windows Task Scheduler task runs `PCMaintenanceStudio.exe --scheduled-snapshot` daily or weekly. Each run is a read-only scan of the chosen drive, saves a snapshot, applies retention (keep 2–100 per location), compares with the previous complete snapshot and records alerts. It makes no network requests. Turning scheduling off removes the task, and a run started anyway exits without scanning.
- **Overlap handling**: storage scans (scheduled or on screen) take a shared lock; a scheduled run that finds another scan running is skipped and logged.
- **Growth alerts**: configurable folder and drive thresholds, shown on the Dashboard with *Show in Storage* and *Dismiss*; the same place is alerted once per suppression window (default 7 days) unless it grows by twice the threshold.
- **Before-and-after reports**: Storage › Growth › *Save report…* writes a self-contained HTML comparison (HTML-encoded, right-to-left in Arabic).
- **Diagnostic export with redacted preview**: Settings › *Create diagnostic report…* shows exactly what will be saved, with user name, computer name, profile path, e-mail addresses and account SIDs replaced; saved only where the person chooses, never sent.
- Scheduled run log (`schedule-log.json`) and alerts (`alerts.json`) stay in the app's data folder.
- Kept as follow-up experiments, not in this release: app-managed quarantine, a local explanation assistant, and NTFS USN journal acceleration (no benchmark or fallback validation yet).

## 1.3.0 - Application Lifecycle (2026-12-09, unsigned candidate)

- **Installed Apps tabs**: *Desktop apps* (unchanged inventory and guided uninstall), *Store apps* and *Updates*.
- **Store apps** (read-only): Microsoft Store/MSIX packages registered for the current user, read with Windows' package APIs (FindPackagesByPackageFamily, GetPackagePathByFullName) and each package's manifest, with display name, publisher, version, install date, source (Microsoft Store/MSIX, part of Windows, developer registration) and kind. Frameworks and resource packages are optional; optional add-on packages are left out, as in Windows' own list. Verified to equal Get-AppxPackage on the development PC.
- **On-demand WinGet update discovery** from the `winget` source, parsed by column position (wide characters handled), with each update matched to exactly one installed desktop app by name and version. Ambiguous matches, unknown versions, shortened ids and packages without a matching desktop app stay read-only with the reason.
- **Individually approved updates**: one package at a time by exact id and source after a confirmation showing publisher, scope, current and target version. Cancel works while downloading (nothing installed); once the installer starts it is left to finish. Documented WinGet return codes are mapped to outcomes (updated, restart required, restart then retry, cancelled, not applicable, in use, no network, source unavailable, blocked by policy, agreements, failed). Success is confirmed against the app's registered version. Missing WinGet and unreachable sources are explained. Each update is recorded in History (*Updated* outcome).
- Leftover review keeps its evidence ("Why it matched") and keeps shared or ambiguous items out of the removable list, as before.
- No real application was updated during testing; updates were exercised with a stand-in WinGet script.

## 1.2.0 - Maintenance Plans and Recovery (2026-12-08, unsigned candidate)

- **Reviewable cleanup plans**: *Clean selected…* now opens a plan listing every exact item with its size, how it will be removed (Recycle Bin, permanent, or emptying the Recycle Bin) and how to get it back, plus estimates of space freed now vs. moved to the Recycle Bin. Items that changed since the scan, are read-only, system, protected or behind a link are listed with the reason and never touched. Individual items can be unticked. A permanent plan requires ticking an explicit acknowledgement.
- **Exact execution**: only included, eligible items run; each is revalidated immediately before acting with the existing safety rules (the elevated helper revalidates protected categories itself). A plan can run only once.
- **Durable journal**: every intent is flushed to disk before acting and every outcome after it (`%LOCALAPPDATA%\PC Maintenance Studio\Journal`). If the app, the PC or the helper stops mid-run, the next start reports each item's true state (finished as recorded; in progress → still there, confirmed in the Recycle Bin, or gone but not counted as freed; not started) in History and tells you. Nothing is repeated or resumed.
- **Distinct outcomes**: results and History keep Recycle Bin transfers (recoverable, not yet freed), permanent deletions (freed), skipped and failed items apart, and show the measured change in free disk space.
- **Restore from History**: *Restore selected file* and *Restore all recycled items…* put recycled files back where they were (never overwriting), recorded as a new History entry with a *Restored* outcome. Registry restores now also show *Restored*.
- The built-in self-test adds an interrupted-run check; English and Arabic text, help and user guide updated.
- Leftover removal after an uninstall keeps its existing review flow (unticked by default, registry backups) and is not yet journaled.

## 1.1.0 - Storage Intelligence (2026-12-08, unsigned candidate)

- **New Storage section** (Ctrl+2; the other sections moved one number down): read-only scan of any fixed or removable drive or a chosen folder, with preliminary results as folders finish, Cancel that keeps the partial result, and a responsive window throughout.
- **Map** (squarified treemap) with a keyboard-friendly list beside it, **Largest files** (filter by kind, size, last change, name) and **Largest folders** (filter by size, path, and "only folders without large subfolders").
- **Size semantics**: space used on disk vs. size of the files; clusters, compressed and sparse files measured; hard-linked data counted once (files of 1 MB or more are checked); cloud placeholders (OneDrive and similar) are never opened for download, their online-only size is reported separately; junctions and links are never followed; unreadable folders are counted and listed; the gap between the drive's used space and what could be measured is stated.
- **Snapshots and growth**: a complete scan can save a local, metadata-only snapshot (folder sizes; no file names, no contents). Growth compares two snapshots: change in the drive's used space, the part the scanned folders explain, the part not accounted for with reasons, the most specific folders that grew (a parent that grew only through one subfolder is not listed twice) and those that shrank.
- **Links to Disk Cleanup**: folders recognised as an existing cleanup category say so and open that category for review; Storage adds no removal scope.
- Built-in help and the user guide cover Storage; all new text is in English and Arabic (right-to-left).
- Usability validation with participants (roadmap target: 4 of 5) was **not run**; no participants were available in this session.

## 1.0.2 - Repeatable Windows distribution (2026-12-08, unsigned candidate)

- **MIT License** in every package: the portable ZIP, the file the installer puts on disk and the installer's license page. The .NET runtime licenses and notices ship unchanged. (1.0.1 was published under the earlier freeware terms; those downloads are unchanged.)
- **Upgrade from 1.0.1**: same upgrade identity and per-user scope, new product code and a major upgrade, so installing 1.0.2 replaces 1.0.1 in place. Settings, history and registry backups in `%LOCALAPPDATA%\PC Maintenance Studio` are kept.
- **Automatic Windows build on GitHub** (`.github/workflows/windows-ci.yml`): build, tests, installer with Windows Installer validation, ZIP, checksums and package verification on every push and pull request; the unsigned packages are attached to each run.
- **Package checks**: `scripts/verify-packages.ps1` now confirms the MIT text in the ZIP, the installed file and the installer dialog, and unchanged runtime notices; `scripts/verify-upgrade.ps1` checks the upgrade path between two installers without installing anything.
- **Clean-machine test kit**: `scripts/sandbox/run-in-windows-sandbox.ps1` installs 1.0.1, upgrades to the candidate, checks data is kept, runs the recovery self-test, uninstalls and starts the portable edition in a disposable Windows Sandbox, and writes the results.
- **Recovery self-test** built into the program (`--self-test result.json`): moves a disposable file to the Recycle Bin and restores it, backs up, removes and restores a disposable registry key, and confirms a scan never follows a junction.
- Unsigned: no publisher certificate was supplied. Windows SmartScreen may warn; compare files with `SHA256SUMS.txt`.

## 1.0.1

Built 2026-12-07 for Windows 11 x64. Self-contained .NET 10.0.15; no separate .NET installation required.

Downloads: `PCMaintenanceStudio-1.0.1-x64.msi` (per-user installer, no administrator needed) and
`PCMaintenanceStudio-1.0.1-win-x64-portable.zip` (extract and run). Both are **unsigned**, so Windows
SmartScreen may warn before the first start. Compare the files with `SHA256SUMS.txt`.

- Replaced the placeholder EULA with a complete freeware license permitting personal/commercial use and free redistribution of unmodified packages. The terms were authored at the owner request; no independent legal review is claimed.
- Included the application license, runtime licenses/notices, getting-started instructions and user guide in both the MSI and portable ZIP.
- Rebuilt the latest cleanup guidance into both editions; previous packages did not contain that feature.
- Centralized the release version in the application project and passed it through to MSI metadata and filenames. Release builds disable compiler-server reuse and explicitly select the Windows API target.
- Kept certificate signing available without creating an untrusted certificate or changing Windows trust/security settings. This build is UNSIGNED.
- Release packaging run of 2026-12-07: all 104 automated tests passed (including the registry integration tests) and the installer passed Windows Installer (ICE) validation. See docs/RELEASE_CHECKLIST.md for exact release status.
- Source published as a git repository with build instructions; see docs/GITHUB_RELEASE.md.

## Feature update (2026-11-29)

- Disk Cleanup: smooth scrolling in the category list (it no longer jumps a whole group at a time); the results panel
  can be resized with a drag bar or hidden, and its list always keeps room to scroll; **Select all / Select none** buttons;
  row highlight no longer looks like a selection for cleaning.
- **Settings**: theme (Windows setting, Light, Dark – applied immediately), language (English, Arabic with a full
  right-to-left layout), default removal method, scan when Disk Cleanup opens, data/backup folders, About.
- **Help**: built-in guide with nine topics in English and Arabic; F1 opens it from anywhere.

## Features in 1.0 (first release)

- **Disk Cleanup**: read-only scan with progress and cancel; categories for your temporary files,
  Windows temporary files, error reports (yours and system), crash dumps, thumbnail cache, DirectX
  shader cache, Edge/Chrome/Brave/Firefox **cache only**, and emptying the Recycle Bin.
  Recycle Bin (default) or permanent removal; clear confirmation; exact results.
- **Safety rules**: paths canonicalised (8.3 names expanded), traversal/device/UNC/stream paths refused,
  strict containment in each category's allowed folders, junctions and symbolic links never followed,
  protected Windows and shared folders refused, files in use / changed since scan / read-only / system skipped,
  every item revalidated immediately before acting.
- **Installed Apps**: machine-wide 64/32-bit, per-user, and per-user Windows Installer apps with name,
  publisher, version, size, install date, scope; search and sort.
- **Guided uninstall**: validated registered uninstaller (Windows Installer commands normalised to
  `msiexec /x {code}`, script hosts refused), elevation only when the uninstaller needs it, tracking of
  helper processes, outcomes for success, restart required, cancelled, still installed, failed.
- **Leftover review**: registered location, uninstaller folder, exact-name folders, keys and shortcuts;
  shared/ambiguous/protected/linked items kept out of the removable list and explained; nothing preselected;
  registry keys backed up to `.reg` before removal.
- **History** with recovery: open Recycle Bin, open backup folder, restore a registry key.
- System light/dark theme and accent colour, keyboard shortcuts, screen-reader status announcements.
- Per-user MSI installer (no admin required) and portable single-file build.

## Known limitations

- Microsoft Store (MSIX) apps aren't listed.
- Uninstallers that hand off to a process outside their own process tree (rare) may finish after the
  app reports its result; use *Run uninstaller again* / *Refresh* in that case.
- If a file is too large for the Recycle Bin, Windows asks before deleting it permanently.
- The elevated helper of a per-user install runs from your user profile folder.
