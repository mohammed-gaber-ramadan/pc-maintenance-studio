# Development governance workflow

- Branch `docs/governance-workflow`.
- Original change `7338b6c`. The commit credits Claude Opus 5.5. Its reasoning effort was unrecorded. Codex handled publication and verification.

## Changes

- Added a development guide covering branch and review practices, model selection, UI consistency, protected app behavior, English and Arabic guidance, verification, and release approval.
- Linked the guide from the README.

## Verification

- Verified the README link and both linked release documents.
- Checked the diff for whitespace errors with CRLF line endings recognized.
- The pull request runs the existing Windows build, test, and packaging workflow. The source release requires that workflow to pass.
- The change is confined to repository documentation. Manual UI, signed package, and clean-machine checks were outside the scope of this source release.
