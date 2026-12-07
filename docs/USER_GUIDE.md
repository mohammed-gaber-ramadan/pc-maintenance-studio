# PC Maintenance Studio – User Guide

## Install

Run **PCMaintenanceStudio-1.0.1-x64.msi**. It installs for your account only (no administrator
password needed) and adds *PC Maintenance Studio* to the Start menu. Remove it any time from
Windows Settings › Apps › Installed apps.

> If the installer isn't signed, Windows SmartScreen may warn you. Check `SIGNING-STATUS.txt` that came with it.

## Moving around

| Keys | Action |
|---|---|
| Ctrl+1 … Ctrl+4 | Dashboard, Disk Cleanup, Installed Apps, History |
| Tab / Shift+Tab, arrows | Move between controls and rows |
| Space | Tick or untick the focused check box |
| Alt + underlined letter | Press that button (e.g. Alt+S Scan) |

The app follows your Windows light or dark mode and accent colour. Status messages appear at the
bottom of the window and are announced by screen readers.

## Free up space (Disk Cleanup)

1. Choose **Scan**. Nothing is changed by scanning. You can **Cancel** at any time.
2. Review each category: what it is, its exact location, how many items and how much space.
   - Browser caches and *Empty the Recycle Bin* are never ticked for you.
   - Browser categories only include cached web files – never passwords, cookies, history or sign-ins.
   - Temporary files touched in the last 24 hours are kept, because programs may still need them.
3. Choose how files are removed:
   - **Moving to Recycle Bin (recoverable)** – the default. Space is freed when you empty the bin.
   - **Deleting permanently** – frees space immediately; cannot be undone.
4. Choose **Clean selected…** and read the confirmation. Permanent operations are labelled.
   Categories marked *Needs administrator permission* make Windows ask once.
5. Results show exactly what was freed, what went to the Recycle Bin, and every item that was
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

## Get things back (History)

History lists every cleanup, uninstall and leftover removal.

- Items marked *Moved to Recycle Bin* – choose **Open Recycle Bin** and restore them there.
- Registry keys marked *Backed up, then removed* – select the row and choose **Restore selected registry key…**.
  **Open backup folder** shows the `.reg` files (in `%LOCALAPPDATA%\PC Maintenance Studio\Backups`).
- *Deleted permanently* items cannot be restored.

*Clear history* empties the list only; backups and the Recycle Bin are not touched.

## What this version does not do

- No general registry "cleaning" and no forced or bulk uninstalls.
- No Microsoft Store (MSIX) apps – use Windows Settings for those.
