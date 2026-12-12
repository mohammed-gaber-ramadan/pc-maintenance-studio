# Store app inventory fix

- Branch `fix/store-app-inventory`, integrated into PR #2. Codex implemented and verified the fix.
- The inventory starts with the current user's Windows Package Manager registrations. The previous registry index omitted three packages on the GitHub Windows runner. Registry display names and manifests still supplement the inventory.
- The Store apps tab remains read-only. The English and Arabic help explains that the list comes from Windows and points to Windows Settings for uninstall and repair.

## Checks

- The original runner failure reproduced on both attempts and on the previous `main` build.
- Seven focused tests passed locally, including exact set comparisons with `Get-AppxPackage` for both the default and expanded inventories.
- The [pull request](https://github.com/mohammed-gaber-ramadan/pc-maintenance-studio/pull/2) records the Windows build, test, and packaging checks required before publication.
- A clean Windows install, upgrade, and removal cycle and trusted signing remain release gates for a stable build.
