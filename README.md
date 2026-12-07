# PC Maintenance Studio

**Version 1.0.1: unsigned release candidate.** Download the installer or portable ZIP from the GitHub *Releases* page
(or build them yourself, below). See [the release checklist](docs/RELEASE_CHECKLIST.md) for what was verified and what is still open,
and [the release notes](RELEASE_NOTES.md) for changes. The [user guide](docs/USER_GUIDE.md) explains every screen.

A native Windows 11 x64 desktop app (WPF, .NET 10 LTS) that combines **safe disk cleanup** with a
**guided uninstaller and leftover review**. Original interface and brand.

- **Dashboard** – system drive space, installed-app count, Recycle Bin size, recent activity.
- **Disk Cleanup** – read-only scan of well-defined Windows/user temporary locations, error reports,
  crash dumps, caches and (opt-in) browser caches and the Recycle Bin. Review, choose Recycle Bin or
  permanent removal, confirm, see exact results.
- **Installed Apps** – machine-wide (64/32-bit) and per-user desktop apps, including per-user Windows
  Installer products. Search, sort, run the app's own registered uninstaller, then optionally review
  leftovers (unselected by default) with registry backups.
- **History** – every change with how to recover it (Recycle Bin, registry backup restore).
- **Settings** – theme (Windows setting / Light / Dark), language (English / Arabic with right-to-left layout),
  default cleanup method, scan-on-open, data and backup folders, About.
- **Help** – built-in guide in English and Arabic (F1 from anywhere).

Runs as a standard user; administrator permission is requested only for the specific operations that
need it (a separate elevated copy of the app revalidates and performs just that work).

## Requirements

| What | Version used for this build |
|---|---|
| Windows | 11 x64 (also runs on Windows 10 x64) |
| .NET SDK | 11.0.100 (targets **net10.0-windows**, the current LTS) |
| WiX Toolset | 5.0.2 SDK (restored automatically from NuGet) |
| Signing (optional) | signtool.exe from the Windows SDK + your code-signing certificate |

## Build, test, run

```powershell
dotnet build PcMaintenanceStudio.csproj                 # debug build
dotnet test  tests\PcMaintenanceStudio.Tests            # automated tests (104, all passing for 1.0.1)
dotnet run   --project PcMaintenanceStudio.csproj        # start the app
```

Command-line options (for checks and automation):

| Option | Effect |
|---|---|
| `--screenshot <file.png>` | Opens without focus and behind other windows, draws ~120 frames, saves a PNG, exits |
| `--page dashboard\|cleanup\|apps\|history\|settings\|help` | Opens on that section |
| `--scan` | Opens Disk Cleanup and starts the read-only scan |
| `--lang en\|ar` | Language for this run only (the saved choice is in Settings) |
| `--theme System\|Light\|Dark` | Theme for this run only |
| `--elevated-job <job> <result>` | Internal: used by the app itself for the elevated helper |

## Release package

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1
```

Produces in `dist\`:

- `PCMaintenanceStudio-1.0.1-win-x64\PCMaintenanceStudio.exe` – self-contained single-file app (no .NET install needed)
- `installer\PCMaintenanceStudio-1.0.1-x64.msi` – per-user Windows installer (no admin needed), Start menu shortcut, clean removal
- `PCMaintenanceStudio-1.0.1-win-x64-portable.zip`
- `SHA256SUMS.txt`, `SIGNING-STATUS.txt` (states plainly whether each file is signed)

### Signing

Set one of these before running the release script, and both the exe and the MSI are signed with
SHA-256 and an RFC 3161 timestamp, then verified:

- `PCMS_SIGN_THUMBPRINT` – certificate in your certificate store, or
- `PCMS_SIGN_PFX` and `PCMS_SIGN_PFX_PASSWORD` – a .pfx file
- optional `PCMS_SIGN_TIMESTAMP_URL`, `PCMS_SIGNTOOL`

Without them the build is **unsigned** and `SIGNING-STATUS.txt` says so. No self-signed certificate is generated and no Windows security settings are changed. Trusted signing requires a publisher identity and a trusted certificate or signing service: [Microsoft signing options](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options).

## Project layout

```
PcMaintenanceStudio.csproj   App (WPF). Entry: App.xaml(.cs) → MainWindow
Core/                        UI-free engine (also compiled into the tests)
  PathSafety.cs              canonicalisation, allowed roots, link detection, protected locations
  Cleanup/                   catalog, read-only scanner, executor (revalidate → recycle/delete), Recycle Bin
  Apps/                      installed-app sources, uninstall command validation, runner, leftovers, registry backup
  Elevation.cs               elevated helper jobs (re-validated in the elevated process)
  History.cs                 history store (%LOCALAPPDATA%\PC Maintenance Studio\history.json)
Views/                       Dashboard, Disk Cleanup, Installed Apps, History
Themes/Styles.xaml           brand + layout styles; Fluent theme (System/Light/Dark chosen in Settings)
Core/Localization/           English/Arabic text (Loc.cs engine, Loc.Arabic.cs table); scripts\list-strings.ps1 finds untranslated text
Ui/UiText.cs                 translates XAML text, right-to-left message boxes, smooth grid scrolling
tests/                       xUnit tests with disposable fixtures and a disposable sample app
installer/                   WiX 5 MSI project
scripts/                     build-release.ps1, sign.ps1, make-icon.ps1
docs/                        user guide, release checklist, GitHub release steps, Craft Anything prompt
```

App data: `%LOCALAPPDATA%\PC Maintenance Studio\` (history, `Backups\` with registry .reg files, `errors.log`).
Uninstalling the app keeps this folder so registry backups stay available.

Release-script options: `-NoRestore` uses already-restored packages. `-SkipTests` and `-SkipInstallerValidation` create test artifacts only; either leaves an explicit unverified status in `dist\VERIFICATION-STATUS.txt`. The default still runs the complete tests and MSI validation.

## License and sharing

Free personal and commercial use and free sharing of complete, unmodified packages are permitted under [LICENSE.txt](LICENSE.txt). Both editions include this license, getting-started instructions, the user guide and the Microsoft runtime notices in `Licenses/`. These application terms were written at the owner request; they are not represented as independently reviewed legal advice. Portable usage requires extraction first and saves recovery data in the current user LocalAppData folder.

For this restricted development environment only, `scripts/build-local-candidate.ps1` prepares a local package cache/profile and restores offline. The normal release command remains `scripts/build-release.ps1`; neither script can lift registry or Windows Installer restrictions.
