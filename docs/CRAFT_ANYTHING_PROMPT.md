# Prompt for Craft Anything – PC Maintenance Studio

Paste the text below into Craft Anything as the request (target: none). It is the original brief,
tightened so every requirement is testable and so the builder knows what to report.

---

Build a new, original Windows desktop application from scratch named **"PC Maintenance Studio"** that
combines safe disk cleanup (the kind of job people use CCleaner for) with a guided uninstaller and
leftover review (the kind of job people use Revo Uninstaller for). Use an original interface, name,
icon and wording – nothing copied from those products.

Work as a senior Windows desktop engineer, product designer and QA lead. Start with a short
implementation plan, then build, run, test and package the app without waiting for approval on routine
technical decisions. Ask me only about choices that change what I get.

**Platform**
- Native Windows 11 x64 app in **WPF on the current .NET LTS** release. Check the installed .NET SDK first and target the newest LTS it can build.
- Four sections: **Dashboard, Disk Cleanup, Installed Apps, History**. Full keyboard navigation, readable status messages announced to screen readers, and the system light/dark theme.
- The UI stays responsive during scans, with progress, Cancel and clear results.
- Runs as a standard user. Ask for administrator permission only for the specific operations that need it.
- Add a `--screenshot <file.png>` option that opens without focus and behind other windows, draws about 120 frames, saves a PNG and exits.

**1. Disk Cleanup**
- Start with well-defined Windows and user temporary locations. Before cleaning, show each category with its location, estimated size, item count and a checkbox.
- Browser data and the Recycle Bin start unselected. Browser support covers cache only – never saved passwords, cookies, history or active sessions.
- Canonicalise and validate every path; refuse traversal, device/UNC paths and alternate data streams; never follow junctions or symbolic links; keep every target strictly inside its category's allowed folders; refuse protected Windows and shared folders; skip locked files, read-only/system files and anything changed since the scan. Revalidate each item immediately before acting.
- Default to moving files to the Recycle Bin. Label permanent deletions (including emptying the Recycle Bin) clearly before confirmation.
- Results show bytes actually freed, bytes moved to the Recycle Bin, and every skipped or failed item with its reason.

**2. Installed Apps and guided uninstall**
- List desktop apps from the machine-wide (64- and 32-bit) and per-user uninstall registrations, including per-user Windows Installer products. Show name, publisher, version, size and install date when available, with search and sorting.
- Run the selected app's registered uninstaller after validating the program path and arguments (normalise Windows Installer commands; refuse script hosts). Report success, restart required, cancelled, still installed and failed – with the exit code – and let me stop waiting.
- After a successful uninstall, offer an optional leftover scan limited to files, folders, shortcuts and registry keys reliably tied to the app (registered install location, exact name, or publisher\exact name). Keep shared, ambiguous, generic, protected or linked items out of the removable list and show why.
- Show each leftover's exact location and why it matched. Nothing is preselected. Require confirmation. Back up registry keys to .reg files before deleting them; send files and folders to the Recycle Bin.
- History shows recovery details: Recycle Bin items and registry backups, with a one-click restore for registry keys.
- Not in this release: general registry cleaning, forced or bulk uninstalls.

**3. Release quality**
- Build and verify in this order: read-only scans → confirmed cleanup → guided uninstall → leftover review and backup → packaging.
- Automated tests for path validation, symlink and junction handling, registry matching, and operation results. Test cleanup on disposable fixtures and uninstall with a disposable sample app registered for the current user only.
- Produce a self-contained Release build and a Windows installer. Verify install, launch, core workflows and removal; use a clean Windows 11 VM if one is available and say if it wasn't.
- Include source, build instructions, a short user guide and release notes. Prepare signing for an external certificate and state the build's real signing status.

**Acceptance criteria**
- I can scan, review, clean selected items, and see the actual result.
- I can find an installed app, run its official uninstaller, review detected leftovers, and see what was removed or backed up.
- Cancellation, locked files, permission errors and partial failures give accurate, actionable results.
- Every visible button works with real data; no placeholder features.
- Report the exact build and installer paths, the tests and manual checks performed, and any remaining release blockers. Only call it ready to publish when the release checks pass.
