PC Maintenance Studio 2.0.0 adds storage insight, safer cleanups, app updates and optional automation to the disk cleanup and guided uninstall of 1.0. **Pre-release:** unsigned, and not yet tested on a clean Windows 11 machine.

## Downloads

| File | What it is |
|---|---|
| `PCMaintenanceStudio-2.0.0-x64.msi` | Per-user installer. Designed to upgrade 1.0.x in place and retain settings, history and backups |
| `PCMaintenanceStudio-2.0.0-win-x64-portable.zip` | Portable edition: extract, then run `PCMaintenanceStudio.exe` |
| `SHA256SUMS.txt` | Checksums |

> **Not code-signed.** Windows SmartScreen may warn the first time. Run it only if the SHA-256 matches.

```
ac12348bbae98e9fafb07511391c7b87c3b45293ebaf7e78cee14e219b78b679  PCMaintenanceStudio-2.0.0-x64.msi
0aa046d8fcc8a88fd8bbad8685cf6938258004d2636babee5f3ccdb3173b6b22  PCMaintenanceStudio-2.0.0-win-x64-portable.zip
d4640d319b8ff2a07d190173d7618cc3882d313ec567e3ff56b37a60815591d9  PCMaintenanceStudio.exe (inside both)
```

## What's new since 1.0.1

- **Storage** – see what uses space on any drive or folder (map, largest files and folders), with honest sizes: hard links counted once, compressed and sparse files measured, OneDrive files never downloaded, links never followed. Save snapshots and see which folders grew and how much of the change in free space that explains.
- **Cleanup plans** – review every exact item, how it's removed and how to get it back before confirming. Each item is checked again just before removal; if the app or PC stops mid-way, the next start reports what really happened and repeats nothing. Put recycled files back from History.
- **Installed Apps** – a read-only list of your Store apps, and on-demand WinGet updates: one exactly matched app at a time, after you confirm.
- **Automation (opt-in)** – scheduled read-only snapshots with growth alerts on the Dashboard, before-and-after reports, and a diagnostic report you read (with personal details removed) before saving.
- MIT License; English and Arabic throughout.

## Checks for this build

All 178 automated tests passed. Windows Installer validation, package and license checks, 1.0.1 upgrade metadata checks, and the packaged recovery self-test passed. UI checks passed in English and Arabic. Task Scheduler registration and removal passed, and the packaged snapshot command ran successfully when started manually. WinGet update checks used a stand-in.

Open checks include a clean-machine install, upgrade and removal cycle, a real WinGet app update, a snapshot triggered at its scheduled time, and a snapshot with networking disconnected. The installer and executable are unsigned. See the [release checklist](https://github.com/mohammed-gaber-ramadan/pc-maintenance-studio/blob/main/docs/RELEASE_CHECKLIST.md) and [roadmap completion report](https://github.com/mohammed-gaber-ramadan/pc-maintenance-studio/blob/main/docs/ROADMAP_COMPLETION_REPORT.md).
