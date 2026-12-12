# PC Maintenance Studio – User Guide

## Install

Run **PCMaintenanceStudio-*version*-x64.msi**. It installs for your account only (no administrator
password needed) and adds *PC Maintenance Studio* to the Start menu. A newer installer upgrades an
older version in place and keeps your settings, history, snapshots and backups. Remove it any time from
Windows Settings › Apps › Installed apps. The portable ZIP runs without installing: extract it, then
start `PCMaintenanceStudio.exe`.

> If the installer isn't signed, Windows SmartScreen may warn you. Check `SIGNING-STATUS.txt` that came with it.

## Moving around

| Keys | Action |
|---|---|
| Ctrl+1 … Ctrl+7 | Dashboard, Storage, Disk Cleanup, Installed Apps, History, Settings, Help |
| F1 | Help |
| Enter / Backspace (Storage map list) | Open the selected folder / go up one folder |
| Tab / Shift+Tab, arrows | Move between controls and rows |
| Space | Tick or untick the focused check box |
| Alt + underlined letter | Press that button (e.g. Alt+S Scan) |

The app follows your Windows light or dark mode and accent colour. Status messages appear at the
bottom of the window and are announced by screen readers.

## See what uses space and what grew (Storage)

Storage is read-only: it never changes or removes anything, never follows junctions or links, and
never downloads cloud (OneDrive) files to measure them.

1. Choose a drive in **Location** (or *Choose a folder…*) and select **Scan**. Folders appear as soon as
   they are measured (*Preliminary*); **Cancel** keeps the results so far, marked *Partial*.
2. The summary shows the **space used on disk** and the **size of the files**. They differ because small
   files take a whole cluster, compressed, sparse and cloud files take less space than their size, and
   hard-linked data is counted once. It also lists folders that could not be read and links that were
   not followed, and how much of the drive's used space could not be measured.
3. **Map**: each block's area is the space a folder uses. Click a block (or press Enter in the list
   beside it) to open it; the up arrow or Backspace goes back.
4. **Largest files**: filter by kind, size, last change and name. **Largest folders**: filter by size and
   path; *Only folders without large subfolders* hides parents that are big only because of one child.
5. When a folder belongs to a Disk Cleanup category, the details say so and **Review in Disk Cleanup…**
   opens that category ticked, so you can scan, review and confirm it there.
6. **Growth**: with *Save a snapshot when the scan completes* ticked, each complete scan keeps the folder
   sizes (no file names, no contents) on this PC. Pick an earlier and a later snapshot of the same drive
   and choose **Compare**: you see how much the drive's used space changed, how much of that the scanned
   folders explain, what is not accounted for and why, and the folders that grew most. A folder that
   grew only because of one subfolder is not listed twice; the subfolder is.

### Scheduled snapshots, alerts and reports (Settings)

- **Scheduled snapshots and alerts** is off until you tick *Take scheduled snapshots*. Then Windows Task
  Scheduler runs a read-only storage scan of the chosen drive for your account every day or every Sunday
  at the time you set (no administrator rights, no internet). Each run saves a snapshot, keeps the newest
  *Keep* snapshots per location, compares with the previous one and adds an alert to the Dashboard when a
  folder or the drive grew by more than the amounts you chose. The same alert isn't repeated within a week
  unless it grows by at least twice the amount. A run is skipped if another storage scan is already running.
- **Take a snapshot now** runs the same thing immediately; **Delete old snapshots now** applies *Keep*.
- Untick *Take scheduled snapshots* to remove the Windows task. If a scheduled start still happens, it sees
  the setting is off and does nothing.
- Dashboard alerts offer **Show in Storage** (opens that before-and-after comparison) and **Dismiss**.
- On Storage › Growth, **Save report…** saves the comparison as a web page.
- **Create diagnostic report…** shows a text report for support (versions, settings, activity counts,
  scheduled runs, snapshots, error log) with your user name, computer name, e-mail addresses, account ID and
  profile folder replaced. Read it, then **Save…** if you want; nothing is sent anywhere.
- If you move the portable edition, turn the schedule off and on again so the task points to the new place.

## Free up space (Disk Cleanup)

1. Choose **Scan**. Nothing is changed by scanning. You can **Cancel** at any time.
2. Review each category: what it is, its exact location, how many items and how much space.
   - Browser caches and *Empty the Recycle Bin* are never ticked for you.
   - Browser categories only include cached web files – never passwords, cookies, history or sign-ins.
   - Temporary files touched in the last 24 hours are kept, because programs may still need them.
3. Choose how files are removed:
   - **Moving to Recycle Bin (recoverable)** – the default. Space is freed when you empty the bin.
   - **Deleting permanently** – frees space immediately; cannot be undone.
4. Choose **Clean selected…**. A **cleanup plan** opens with every exact item: its location, size,
   how it will be removed, and how to get it back. The top shows how much space is freed now and how
   much only moves to the Recycle Bin. Items that changed since the scan, are read-only, protected or
   behind a link are listed with the reason and left alone. Untick anything you want to keep; *Show*
   filters the list. A plan that deletes permanently asks you to tick *I understand that items deleted
   permanently cannot be restored* first. Categories marked *Needs administrator permission* make
   Windows ask once; the administrator helper checks every item again.
   The plan runs once. Each item is checked again right before it is removed, and every step is
   recorded. If the app or Windows stops in the middle, the next start reports what really happened
   to each item (finished, still there, in the Recycle Bin, or not started) and repeats nothing.
5. Results show exactly what was freed, what went to the Recycle Bin (recoverable, and not freed until
   the Recycle Bin is emptied), the measured change in free disk space, and every item that was
   skipped or failed with the reason (in use, changed since the scan, read-only, permission, link).
   Tick *Show removed items too* to see everything.
6. For an item left behind, choose **How to remove…** in the **Next step** column.
   The guide explains what to do for that specific reason. For locked files, it asks Windows
   which apps or services are using the file and shows their names and process IDs when available.
   Save your work and close the named app normally. **Open Task Manager** and **Open Services**
   help you find it; stop a service only if you recognize it and know it is safe, and restart it
   after cleanup. Keep Windows, security and unfamiliar services running. Windows may not be
   able to identify every owner; use **Open Resource Monitor** and search the file name under
   **CPU > Associated Handles**, or restart Windows to release persistent locks.
   Read-only, permission, changed and protected items have separate guidance.
   **Scan again…** refreshes the list; review and confirm cleanup again. The app never
   force-closes processes, stops services or bypasses file protections.

## Remove an app (Installed Apps)

1. Search or sort the list, select the app. The panel at the bottom shows exactly which uninstaller
   will run. Apps whose uninstaller can't be verified offer *Open Windows Settings* instead.
2. Choose **Uninstall…** and confirm. The app's own uninstaller opens – follow its steps.
   PC Maintenance Studio waits for it (and any helper it starts) and then reports:
   *Uninstalled*, *Uninstalled – restart required*, *Cancelled*, *App is still installed*, or *Uninstall failed*
   with the exit code. **Stop waiting** stops watching without closing the uninstaller.
3. After a successful uninstall, **Scan for leftovers** (optional). Only items that can be tied to the
   app are offered: its registered install folder, folders and registry keys with exactly its name
   (or its publisher's folder/key containing exactly its name), and shortcuts with its name.
   Anything shared with another installed app, protected by Windows, too generic or reached through a
   link is listed separately under *Found but not offered for removal*.
4. Every leftover starts **unticked**. Tick what you want, choose **Remove selected…** and confirm.
   Files and folders go to the Recycle Bin. Registry keys are saved to a `.reg` backup first and only
   removed if the backup succeeded.

## Store apps and updates (Installed Apps tabs)

- **Store apps** queries Windows for the Microsoft Store and MSIX apps registered for your account (name, publisher,
  version, install date, source: Microsoft Store/MSIX, part of Windows, or registered by a developer).
  It is read-only; tick *Show frameworks and resource packages* to see supporting packages too. Use
  **Open Windows Settings** to uninstall, repair or reset one.
- **Updates**: choose **Check for updates** to ask WinGet (App Installer, from its `winget` source) which
  desktop apps have newer versions. Nothing changes until you choose **Update…** on one row and confirm
  the app, package id, source, publisher, scope, current and new version.
  - Only updates that match **exactly one** installed app by name and version can run. Others are listed
    with the reason (several apps match, version differs, version unknown, id shortened by WinGet, no
    matching desktop app) and stay read-only; untick *Show updates that can't be run from here* to hide them.
  - **Cancel download** stops an update only while it is downloading (nothing installed yet). Once the
    installer starts it finishes and you see its real result: *Updated*, *Updated – restart required*,
    *Update cancelled*, *No update applied*, or *Update not completed* with the reason (in use, no network,
    source unavailable, blocked by policy, …). After WinGet reports success, the app's registered version is
    checked; if Windows still shows the old version, the result says it isn't confirmed.
  - If WinGet isn't installed or its source can't be reached, the tab says so.
  - Every update is recorded in History.

## Get things back (History)

History lists every cleanup, uninstall and leftover removal.

- Items marked *Moved to Recycle Bin* – select one and choose **Restore selected file**, or choose
  **Restore all recycled items…**. They go back to where they were; nothing is overwritten, and items
  no longer in the Recycle Bin are listed as left alone. The restore is recorded as a new History entry.
  **Open Recycle Bin** is still there for anything else.
- *Interrupted cleanup* entries list each item's real state after the app or Windows stopped mid-way.
- Registry keys marked *Backed up, then removed* – select the row and choose **Restore selected registry key…**.
  **Open backup folder** shows the `.reg` files (in `%LOCALAPPDATA%\PC Maintenance Studio\Backups`).
- *Deleted permanently* items cannot be restored.

*Clear history* empties the list only; backups and the Recycle Bin are not touched.

## What this version does not do

- No general registry "cleaning" and no forced or bulk uninstalls.
- Store (MSIX) apps are listed but not uninstalled here – use Windows Settings for those.
- Updates come only from WinGet's `winget` source; Microsoft Store apps update through the Store.
