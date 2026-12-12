# PC Maintenance Studio

[![Download for Windows](.github/assets/download-windows.svg)](https://github.com/mohammed-gaber-ramadan/pc-maintenance-studio/releases)

Choose the Windows x64 installer or portable ZIP under **Assets** on the newest release.

See the [release notes](RELEASE_NOTES.md), [release checklist](docs/RELEASE_CHECKLIST.md), and [roadmap completion report](docs/ROADMAP_COMPLETION_REPORT.md). Builds are unsigned unless `SIGNING-STATUS.txt` says otherwise.
**Contributing:** every change follows the [development governance workflow](docs/GOVERNANCE_WORKFLOW.md) (branch first, model choice, look and feel, no regressions, English/Arabic guides, testing, result report). The [user guide](docs/USER_GUIDE.md) explains every screen.

A native Windows 11 x64 desktop app (WPF, .NET 10 LTS) that combines **safe disk cleanup** with a
**guided uninstaller and leftover review**. Original interface and brand.

## Screenshots

**Dashboard**

![Dashboard showing disk space, installed apps, and cleanup actions](docs/screenshots/dashboard.png)

**Storage explorer**

![Storage explorer before a scan](docs/screenshots/storage.png)

**Settings**

![Settings for appearance, language, and cleanup](docs/screenshots/settings.png)

- **Dashboard** – system drive space, installed-app count, Recycle Bin size, recent activity.
- **Storage** – read-only drive/folder explorer: treemap, largest files and folders with filters,
  size on disk vs. file size (hard links once, sparse/compressed measured, cloud files never downloaded,
  links never followed), local metadata-only snapshots and a growth comparison that explains the change
  in free space and what is not accounted for.
- **Disk Cleanup** – read-only scan of well-defined Windows/user temporary locations, error reports,
  crash dumps, caches and (opt-in) browser caches and the Recycle Bin. Review, choose Recycle Bin or
  permanent removal, confirm, see exact results.
- **Installed Apps** – machine-wide (64/32-bit) and per-user desktop apps, including per-user Windows
  Installer products. Search, sort, run the app's own registered uninstaller, then optionally review
  leftovers (unselected by default) with registry backups.
- **Installed Apps** also has **Store apps** (read-only list of your Microsoft Store/MSIX apps) and
  **Updates** (on-demand WinGet discovery; one exactly matched update at a time after confirmation).
- **Disk Cleanup plans** – every cleanup is a reviewable plan (exact items, eligibility, method, recovery,
  estimates), run once with per-item revalidation and a durable journal; interrupted runs are reported
  on the next start and never repeated.
- **History** – every change with how to recover it (restore recycled files in place, registry backup restore).
- **Scheduled snapshots and alerts** (opt-in), before-and-after HTML reports and a redacted diagnostic export.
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
dotnet test  tests\PcMaintenanceStudio.Tests            # automated tests
dotnet run   --project PcMaintenanceStudio.csproj        # start the app
```

Command-line options (for checks and automation):

| Option | Effect |
|---|---|
| `--screenshot <file.png>` | Opens without focus and behind other windows, draws ~120 frames, saves a PNG, exits |
| `--page dashboard\|storage\|cleanup\|apps\|history\|settings\|help` | Opens on that section |
| `--scan-storage <drive or folder>` | Opens Storage and starts a read-only scan of that location |
| `--storage-compare` | Opens Storage › Growth and compares the two newest snapshots of the same location |
| `--apps-tab store\|updates` | Opens Installed Apps on that tab (`updates` also checks WinGet, read-only) |
| `--scheduled-snapshot` | No window: the scheduled read-only snapshot (does nothing when scheduling is off) |
| `--data-dir <folder>` | Keeps settings, history, snapshots and backups in another folder (tests, clean-machine checks) |
| `--scan` | Opens Disk Cleanup and starts the read-only scan |
| `--lang en\|ar` | Language for this run only (the saved choice is in Settings) |
| `--theme System\|Light\|Dark` | Theme for this run only |
| `--self-test <result.json>` | No window: recovery self-test on disposable fixtures (Recycle Bin restore, registry backup/restore, junction not followed); exit code 0 when all pass |
| `--elevated-job <job> <result>` | Internal: used by the app itself for the elevated helper |

## Release package

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-release.ps1
```

Produces in `dist\` (`X.Y.Z` is the `<Version>` in `PcMaintenanceStudio.csproj`):

- `PCMaintenanceStudio-X.Y.Z-win-x64\PCMaintenanceStudio.exe` – self-contained single-file app (no .NET install needed)
- `installer\PCMaintenanceStudio-X.Y.Z-x64.msi` – per-user Windows installer (no admin needed), Start menu shortcut, clean removal, upgrades earlier versions in place
- `PCMaintenanceStudio-X.Y.Z-win-x64-portable.zip`
- `SHA256SUMS.txt`, `SIGNING-STATUS.txt` (states plainly whether each file is signed), `VERIFICATION-STATUS.txt`

Checks after packaging:

```powershell
scripts\verify-packages.ps1                                     # payload identical in MSI/ZIP, checksums, MIT license, runtime notices
scripts\verify-upgrade.ps1 -OldMsi <previous.msi> -NewMsi <new.msi>   # upgrade metadata, without installing
scripts\sandbox\run-in-windows-sandbox.ps1                      # install previous → upgrade → self-test → uninstall → portable, in Windows Sandbox
```

GitHub runs build, tests, packaging and package verification on every push (`.github/workflows/windows-ci.yml`) and attaches the unsigned packages to the run.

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
  Storage/                   read-only storage scanner, snapshots, growth comparison, treemap layout, cleanup links
  Plans/                     cleanup plans, plan executor, durable operation journal and recovery
  Automation/                scheduled snapshots (Task Scheduler), alerts, before-and-after report, diagnostics
  Apps/StorePackages.cs      current user's Store/MSIX packages; Apps/WinGet.cs update discovery and runs
  SelfTest.cs                --self-test recovery checks on disposable fixtures
  Elevation.cs               elevated helper jobs (re-validated in the elevated process)
  History.cs                 history store (%LOCALAPPDATA%\PC Maintenance Studio\history.json)
Views/                       Dashboard, Disk Cleanup, Installed Apps, History
Themes/Styles.xaml           brand + layout styles; Fluent theme (System/Light/Dark chosen in Settings)
Core/Localization/           English/Arabic text (Loc.cs engine, Loc.Arabic.cs table); scripts\list-strings.ps1 finds untranslated text
Ui/UiText.cs                 translates XAML text, right-to-left message boxes, smooth grid scrolling
tests/                       xUnit tests with disposable fixtures and a disposable sample app;
                             PcMaintenanceStudio.UiChecks drives the real window (scenarios: storage, plans, apps, automation)
installer/                   WiX 5 MSI project
scripts/                     build-release.ps1, sign.ps1, make-icon.ps1
docs/                        user guide, release checklist, GitHub release steps, Craft Anything prompt
```

App data: `%LOCALAPPDATA%\PC Maintenance Studio\` (history, `Backups\` with registry .reg files, `errors.log`).
Uninstalling the app keeps this folder so registry backups stay available.

Release-script options: `-NoRestore` uses already-restored packages. `-SkipTests` and `-SkipInstallerValidation` create test artifacts only; either leaves an explicit unverified status in `dist\VERIFICATION-STATUS.txt`. The default still runs the complete tests and MSI validation.

## License and sharing

The application source on `main` is available under the [MIT License](LICENSE.txt). Packages from 1.0.2 on include this license and the Microsoft runtime notices in `Licenses/`. The published v1.0.1 packages include the freeware terms they shipped with.

For this restricted development environment only, `scripts/build-local-candidate.ps1` prepares a local package cache/profile and restores offline. The normal release command remains `scripts/build-release.ps1`; neither script can lift registry or Windows Installer restrictions.
