# PC Maintenance Studio product roadmap

## Product direction

Build a local-first Windows 11 x64 maintenance tool that shows what changed, how much space can be reclaimed, and what can be recovered. Storage Timeline is the flagship feature. It answers which folders grew between two snapshots and how much of the volume's free-space change the app can explain.

## Baseline

The published v1.0.1 prerelease contains unsigned MSI and portable packages under the original freeware terms. The release checklist records 104 passing tests and Windows Installer validation. A clean-machine install and removal cycle remained open at publication. The source on main uses MIT. See [release checklist](RELEASE_CHECKLIST.md) and [license](../LICENSE.txt). Confirm the current branch, tags, releases and package evidence before starting work.

## Milestones

| Version | Outcome | Scope | Acceptance |
|---|---|---|---|
| v1.0.2 | Repeatable Windows distribution | MIT-licensed MSI and portable ZIP, versioned packaging, Windows CI for build and tests, package and checksum verification, optional signing with trusted credentials supplied by the owner | Verify the exact candidate artifacts on clean Windows 11 x64. Test per-user install and removal, portable launch, upgrade from v1.0.1, settings/history/backup preservation, and recovery using disposable fixtures. |
| v1.1 | Storage Intelligence | Multi-drive explorer, treemap, largest folders and files, filters, local metadata-only snapshots, folder growth ranking, and links to existing cleanup categories | Correctly rank the top five growing folders on a seeded fixture. Show scan coverage and size semantics. Explain accounted and unaccounted free-space changes. Show preliminary results, keep the UI responsive, and support cancellation. |
| v1.2 | Maintenance Plans and Recovery | Reviewable plans for supported cleanup actions, exact selection and eligibility, recovery information, estimates, revalidation, and a durable operation journal | Execute only the confirmed eligible items. Recover an interrupted session without replaying deletes or misreporting success. Verify recoverable items can be restored and distinguish Recycle Bin transfers from actual space freed. |
| v1.3 | Application Lifecycle | Unified desktop and current-user Store app inventory, publisher/version/scope where available, on-demand WinGet update discovery, individually approved updates, and evidence for leftovers | Keep ambiguous app and package matches read-only. Handle unavailable WinGet, cancellations, failed updates, reboot-required outcomes and absent versions. Keep shared or ambiguous leftovers outside the removable list. |
| v2.0 | Diagnostics and Automation | Opt-in scheduled read-only scans, configurable storage growth alerts, before-and-after reports, and a previewable, redacted diagnostic export | Verify disabled-by-default behavior, scan overlap handling, alert suppression, offline behavior, and report privacy. Ensure disabling the schedule stops future runs. |

## Product controls

- Keep Windows 11 x64, WPF, standard-user operation, English and Arabic right-to-left support, keyboard navigation and screen-reader feedback.
- Start with standard-user storage scans and a local index. Consider NTFS USN acceleration only after benchmarking and validating fallback behavior.
- Preserve protected-path controls, revalidation, explicit confirmation, and least privilege for all maintenance actions.
- Keep forced uninstall, general registry cleaning, duplicate deletion and background deletion out of scope.
- Evaluate app-managed quarantine after the core recovery workflow is proven. Treat a local assistant as optional. Its role is to explain existing evidence, and it cannot execute maintenance actions.
- For v1.1 usability validation, aim for at least four of five observed participants to identify the largest source of growth and find the appropriate next action without coaching. Record whether participants were available and report actual observations. Treat unintended removals or failures of an offered recovery action as release blockers.

Implementation brief and completion report instructions are in [CRAFT_ANYTHING_ROADMAP_PROMPT.md](CRAFT_ANYTHING_ROADMAP_PROMPT.md).
