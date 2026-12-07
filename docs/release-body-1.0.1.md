PC Maintenance Studio is a free Windows 11 x64 app that combines **safe disk cleanup** with a **guided uninstaller and leftover review**.

## Downloads

| File | What it is |
|---|---|
| `PCMaintenanceStudio-1.0.1-x64.msi` | Installer for your Windows account (no administrator needed), adds a Start menu entry |
| `PCMaintenanceStudio-1.0.1-win-x64-portable.zip` | Portable edition: extract the ZIP, then run `PCMaintenanceStudio.exe` |
| `SHA256SUMS.txt` | Checksums to confirm your download is intact |

No separate .NET installation is needed.

> **These files are not code-signed.** Windows SmartScreen may show "Windows protected your PC" the first time.
> Choose *More info* > *Run anyway* only if the file's SHA-256 matches `SHA256SUMS.txt`.

SHA-256:

```
f501b834474c70dfe81006cf8fc65517b11702af37df4e641480f9222f642c78  PCMaintenanceStudio-1.0.1-x64.msi
54f08e3e00b10924b3269e9198e93b0d50ba9aa876226c257994b30a92225cf7  PCMaintenanceStudio-1.0.1-win-x64-portable.zip
d91c60df09cbb733cca439e4b95d0e40c94bef8b8d2d3ffbbc7ed44341066794  PCMaintenanceStudio.exe (inside both)
```

## What it does

- **Disk Cleanup**: scan temporary files, error reports, crash dumps and caches; see each category, location and size before anything is removed; Recycle Bin by default; exact results including skipped and failed items. Browser caches and the Recycle Bin are never selected by default, and saved passwords, cookies and history are never touched.
- **Installed Apps**: find any installed desktop app (all users and your account), run its own uninstaller, then optionally review leftovers. Leftovers are never preselected and registry entries are backed up before removal.
- **History**: every change with how to undo it (Recycle Bin, registry backup restore).
- **Settings and Help**: Windows/Light/Dark theme, English and Arabic (right-to-left), built-in guide (F1).

Runs as a standard user and asks for administrator permission only for the specific steps that need it.

## Quality checks for this build

- 104 of 104 automated tests passed (path safety, links and junctions, registry matching, cleanup and uninstall with disposable fixtures).
- Installer passed Windows Installer validation; package contents verified identical across the installer and the ZIP.
- Not yet done: install and removal on a clean Windows 11 machine, and code signing. See `docs/RELEASE_CHECKLIST.md`.

Full notes: `RELEASE_NOTES.md`. License: free for personal and commercial use; see `LICENSE.txt`.
