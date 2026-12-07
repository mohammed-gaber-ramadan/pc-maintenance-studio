# Removal guidance verification — 2026-11-29

The cleanup results now distinguish “finished with items left” and offer “How to remove…”
for each skipped/failed item. Guidance covers locks, read-only files, permission failures,
changed files, files already gone, protected locations and unknown failures. Locked-file
guides query Windows Restart Manager on demand, display reported process IDs/service names,
and offer Task Manager, Services, Resource Monitor and rescan actions. Nothing force-closes
a process, stops a service, changes attributes/permissions or bypasses cleanup validation.
Rescanning requires a fresh review and the existing cleanup confirmation.

Verified this turn:
- Release app and UI harness build: zero warnings/errors; see checks-logs/guidance-build.log.
- CleanupAdviceTests, CleanupTests, LocalizationTests: 27 passed, 0 failed;
  checks-logs/removal-guidance.trx. The full unrelated release suite was not rerun.
- Real WPF fixture walkthrough in English/light and Arabic/dark: filtering, hidden action on
  removed rows, clicking the actual row action, correct modal file path, lock-query error
  display, and preservation of an exclusively held fixture file. Images and query output
  are in checks-logs/guidance-ui/. No user files were cleaned during this walkthrough.
- Screenshots reviewed for readable text, complete action buttons, theme and Arabic layout.
- Craft Anything rebuild_check: build passed and app screenshot passed (1507 × 953).

Limitation: Windows Restart Manager returned code 29 in this restricted session.
The explicit failure message and fallback instructions were verified; successful process/service
identification still requires an unrestricted Windows check. The integration test explicitly
checks either owner identification or a reported native error while preserving the file/lock;
its pass here is not evidence of successful owner identification. Windows tool launch buttons
and manual service stop/restart were not exercised.

Run UI fixture checks using:
dotnet run --project tests/PcMaintenanceStudio.UiChecks -c Release -- checks-logs/guidance-ui en
dotnet run --project tests/PcMaintenanceStudio.UiChecks -c Release -- checks-logs/guidance-ui ar

Builds on this restricted host use --no-restore, --disable-build-servers and
-p:TargetPlatformMoniker=Windows%2cVersion=7.0 -p:TargetPlatformDisplayName=Windows.
Restore uses workspace-local caches, explicit NuGet.Config and installed Windows folder
environment settings; no machine configuration or permission changes were made.

The existing dist installer/portable packages were not regenerated in this feature task.
The earlier release restrictions in RELEASE_CHECKLIST.md remain applicable.
