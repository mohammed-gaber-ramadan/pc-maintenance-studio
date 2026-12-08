PC Maintenance Studio 1.0.2 is a distribution update: the packages now carry the **MIT License**, and 1.0.1 installations upgrade in place with settings, history and registry backups kept.

## Downloads

| File | What it is |
|---|---|
| `PCMaintenanceStudio-1.0.2-x64.msi` | Installer for your Windows account (no administrator needed); upgrades 1.0.1 |
| `PCMaintenanceStudio-1.0.2-win-x64-portable.zip` | Portable edition: extract, then run `PCMaintenanceStudio.exe` |
| `SHA256SUMS.txt` | Checksums |

> **Not code-signed.** Windows SmartScreen may warn the first time. Run it only if the SHA-256 matches `SHA256SUMS.txt`.

```
114ec9eaacc666af43dcf4093bc6bc632b7c76a74749fa79bab2f609c8d033cf  PCMaintenanceStudio-1.0.2-x64.msi
a59adbd5c3bda56789e0afbbc8dc5cad4a47b0f4f3a9097a59d2e4fd0dd1d33f  PCMaintenanceStudio-1.0.2-win-x64-portable.zip
d1f927212b979d3d7140f131f48e9ff18fcc7e0b3193e16f54c30e5d333904af  PCMaintenanceStudio.exe (inside both)
```

## Checks for this build

- 110 of 110 automated tests passed; installer passed Windows Installer validation.
- Package contents verified identical across installer and ZIP; MIT text confirmed in the ZIP, the installed file and the installer dialog; runtime notices unchanged.
- Upgrade metadata from 1.0.1 verified (same upgrade code and scope, new product code, major upgrade).
- The packaged program passed its recovery self-test on disposable files and registry keys.
- **Not yet done:** install, upgrade and removal on a clean Windows 11 machine, and code signing. Publish as a pre-release until those pass.
