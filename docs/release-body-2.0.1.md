PC Maintenance Studio 2.0.1 fixes missing entries in **Installed Apps → Store apps**. It uses Windows Package Manager to enumerate Store and MSIX registrations for the signed-in user. The inventory is read-only, with an option to include framework and resource packages.

The README also links to the new [development governance guide](https://github.com/mohammed-gaber-ramadan/pc-maintenance-studio/blob/v2.0.1/docs/GOVERNANCE_WORKFLOW.md).

## Downloads

- `PCMaintenanceStudio-2.0.1-x64.msi` for a per-user installation on Windows 11 x64.
- `PCMaintenanceStudio-2.0.1-win-x64-portable.zip` to extract and run `PCMaintenanceStudio.exe`.
- `SHA256SUMS.txt` to verify the downloads.

## Pre-release status

Windows CI checks the Store app inventory against `Get-AppxPackage` in both display modes and validates the release packages. The installer and executable are unsigned. A clean-machine install, upgrade, and removal cycle remains pending.
