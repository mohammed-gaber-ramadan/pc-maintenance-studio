# Development governance workflow – PC Maintenance Studio

Every change to this project follows this workflow, whether a person or an AI agent makes it: features, bug fixes, documentation and release work. It exists to keep the app safe, consistent and releasable.

If a step can't be done (for example a tool or machine is unavailable), say so in the result report. Never skip a step silently, and never count a skipped check as a pass.

---

## 1. Before starting: create a branch

1. Make sure the working tree is clean (`git status`). Don't start on top of someone else's uncommitted work; ask first.
2. Start from the latest `main`:
   ```powershell
   git fetch origin
   git switch main
   git merge --ff-only origin/main
   ```
3. Create a branch for the work. **Never develop directly on `main`.**

   | Kind of work | Branch name |
   |---|---|
   | New feature | `feature/<short-name>` (for example `feature/duplicate-finder`) |
   | Bug fix | `fix/<short-name>` |
   | Documentation only | `docs/<short-name>` |
   | Release preparation | `release/vX.Y.Z` |

   ```powershell
   git switch -c feature/<short-name>
   ```
4. Write down the goal, what is in scope, what is out of scope, and how "done" will be checked before writing code.

## 2. Choose the AI model and effort for the task

Pick the smallest model and effort that can do the task well, and move up when the work touches safety, data or installation. Record the choice in the result report.

| Task | Examples | Model | Effort |
|---|---|---|---|
| Simple | Text or translation fix, documentation, a style tweak, one small isolated bug | Claude Haiku (latest, e.g. Haiku 5.5) | low |
| Standard | A new screen or panel, a bug that spans a few files, new tests, report or help updates | Claude Sonnet (latest, e.g. Sonnet 5.5) | medium |
| Complex | Anything that deletes, moves or restores user data; path safety; the cleanup engine, plans or journal; elevation; uninstall and leftovers; registry; the installer, upgrade or signing; Task Scheduler; a change across many files | Claude Opus (latest, e.g. Opus 5.5) | high |
| Critical / architectural | New subsystems, data-format migrations, security reviews, release readiness decisions | Claude Opus (latest) | xhigh or max |

Rules:
- When unsure between two levels, use the higher one.
- A task that turns out larger than expected is moved to the higher level; don't finish complex safety work at a low level.
- The model and effort are set per project in Craft Anything (Settings › AI backends, or the project's builder settings).

## 3. Keep the system's look and feel

New screens and controls must look and behave like the existing ones.

- **Layout:** each section is a `UserControl` in `Views/` reached from the side navigation in `MainWindow.xaml`. Page title (`PageTitle`), one-paragraph subtitle (`PageSubtitle`), then content. Group content in `Card` borders; use `WarningCard` for warnings.
- **Styles and colours:** use the styles in `Themes/Styles.xaml` (`PageTitle`, `PageSubtitle`, `SectionTitle`, `Caption`, `Card`, `PathCell`, `DataCell`, `Glyph`, `BigNumber`) and `DynamicResource` theme brushes so light, dark and "follow Windows" themes keep working. Don't hard-code colours, except the brand gradient and the treemap palette already in use.
- **Controls:** the main action of a page uses `AccentButtonStyle`; other buttons are standard. Icons use the `Glyph` style (Segoe Fluent Icons). Data lists are read-only `DataGrid`s with `GridLook.Apply(...)` for smooth scrolling.
- **Messages:** status goes through `MainWindow.Shell?.SetStatus(...)`, which screen readers announce. Confirmations and messages use `Ui.Dialog.Confirm` / `Ui.Dialog.Info` so Arabic reads right to left. Destructive or permanent actions are labelled clearly and always confirmed.
- **Keyboard and accessibility:** every control is reachable by keyboard; buttons use access keys (`_Scan`); give lists and icon-only buttons an `AutomationProperties.Name`.
- **Arabic layout:** the window flips right to left. File paths, package ids and versions stay left to right (`PathCell`, `PathCaption`, `DataCell`). Digits stay 0–9.
- **Behaviour patterns:** scan first, review, confirm, then act. Show progress and offer **Cancel** for anything slow. Keep the window responsive (work on background threads). Report exact results, including what was skipped or failed and why. Ask for administrator permission only for the step that needs it.
- **Check mode:** new pages must work with `--screenshot` (add readiness to `MainWindow.OnRenderingForShot` if the page loads data) and should get a `--page` value.

## 4. Don't break existing features or business workflows

Changes are additive. A change in existing behaviour needs a stated reason, the owner's agreement and a note in the release notes.

These workflows and rules must keep working exactly as they do now:

| Area | Must stay true |
|---|---|
| Disk Cleanup | Scanning is read-only. Browser caches and emptying the Recycle Bin are never ticked for the person. Recycle Bin is the default method. Every cleanup is a reviewable plan that runs once. Items are revalidated just before removal. Files in use, changed, read-only, protected or behind links are skipped and listed. |
| Safety | Path canonicalisation, allowed roots, protected locations, no following of junctions or symbolic links (`Core/PathSafety.cs`). |
| Journal and recovery | Intents are durable before acting. An interrupted run is reported on the next start and never repeated. Recycled files can be restored from History without overwriting. |
| Installed Apps | The app's own uninstaller runs first. Leftovers start unticked; shared or ambiguous items are never offered. Registry keys are backed up before removal and can be restored. |
| Storage | Read-only: no file is changed. Links are not followed. Cloud files are never downloaded. Snapshots hold folder sizes only, on this PC. |
| Store apps and updates | Store list is read-only. An update runs only for an exact single match, one at a time, after confirmation. |
| Automation | Scheduled snapshots are off until the person turns them on. Turning them off removes the task. Runs never overlap. Diagnostics are redacted and never sent anywhere. |
| Privileges | The app runs as a standard user; elevation is per task and revalidated in the elevated helper. |
| Data and upgrades | `%LOCALAPPDATA%\PC Maintenance Studio` (settings, history, journal, snapshots, alerts, backups) stays readable by new versions; only add fields, never rename or drop them without a migration. The installer keeps its `UpgradeCode`, per-user scope and component GUIDs so upgrades work. |
| Command line | `--screenshot`, `--page`, `--self-test`, `--scheduled-snapshot`, `--data-dir` and the other documented options keep their meaning. |
| License | MIT, shipped in every package with the runtime notices. |

Out of scope unless the owner decides otherwise: general registry cleaning, forced or bulk uninstalls, duplicate deletion, background deletion.

## 5. Update the guides in every included language

The app ships in **English and Arabic**. A feature isn't finished until its text and guides are updated in both.

1. **Interface text:** write English in code or XAML, and add the Arabic to `Core/Localization/Loc.Arabic.Roadmap.cs` (or a new `Loc.Arabic.*.cs` table merged in `Loc.cs`). Messages built with values use `Loc.F("… {0} …")` templates, not string interpolation.
2. Run `scripts\list-strings.ps1` to find text without Arabic.
3. **Built-in help** (`Views/HelpContent.cs`): add or update the topic in English **and** Arabic, including keyboard shortcuts.
4. **User guide** (`docs/USER_GUIDE.md`, shipped as `USER-GUIDE.txt`): describe the feature, how to use it, what it never does and how to recover. If a guide in another language is added later, update it the same way.
5. Also update `README.md` (features, command-line options, project layout) and `RELEASE_NOTES.md` (a section for the version).

## 6. Test the feature and the system, then fix what fails

A feature is **not complete** until all of the following pass on the feature branch. If a test fails, fix the bug, add or adjust a test for it, and run the checks again.

### Feature tests
- Automated tests for the new behaviour and its edge cases in `tests/PcMaintenanceStudio.Tests` (xUnit). Use disposable fixtures (`TempFixture`) or a disposable VM. **Never** use real personal files, the person's installed apps or real system settings as destructive test targets. A test that recycles or changes something must put it back.
- A UI check in `tests/PcMaintenanceStudio.UiChecks/Scenarios.cs` when the feature adds or changes a screen, run in **English and Arabic**.
- Look at screenshots of the new screen in light and dark themes and in Arabic.

### System (regression) tests
| Check | Command |
|---|---|
| Build with no warnings or errors | `dotnet build PcMaintenanceStudio.csproj -c Release` |
| Full automated test suite (every test passes; none skipped without a reason) | `dotnet test tests\PcMaintenanceStudio.Tests` |
| Every screen label has Arabic | included in the suite (`Every_screen_label_has_arabic`) |
| UI checks, both languages | `PcMaintenanceStudio.UiChecks.exe <out> en|ar storage|plans|apps|automation`, plus the default cleanup-guidance check |
| Start check | `PCMaintenanceStudio.exe --screenshot <file.png>` (then look at the picture) |
| Recovery self-test | `PCMaintenanceStudio.exe --self-test <result.json>` |
| Packaging (release branches, or when packaging/installer changes) | `scripts\build-release.ps1`, then `scripts\check-candidate.ps1` |
| Clean machine (release candidates) | `scripts\sandbox\run-in-windows-sandbox.ps1` |

Rules:
- Record what actually ran and its result. A check that couldn't run is reported as **not run**, with the reason, never as passed.
- Evidence committed to the repository (`docs/evidence/…`) must not contain personal data: user names, the person's installed apps, file names from their PC.
- CI (`.github/workflows/windows-ci.yml`) must be green on the pull request.

## 7. Definition of done

A feature is marked **Completed** only when every box is ticked:

- [ ] Work done on its own branch, in small reviewable commits.
- [ ] Model and effort chosen for the task's complexity and recorded.
- [ ] Look and feel match the rest of the app (light, dark and Arabic checked).
- [ ] No existing feature or business workflow changed without agreement; data and upgrade compatibility kept.
- [ ] English and Arabic text, built-in help, user guide, README and release notes updated.
- [ ] Feature tests and the full system tests pass; every bug found was fixed and retested.
- [ ] Result report written and shared.

Otherwise the status is **Partial** (what's missing is listed) or **Blocked** (with the exact next action that would unblock it).

## 8. Share the final result report

At the end of every piece of work, write a report and share it with the owner. Save it as `docs/reports/YYYY-MM-DD-<branch-name>.md` (and use it as the pull request description).

```markdown
# <Feature or fix name> – result report

- Status: Completed | Partial | Blocked
- Branch and commits: feature/<name> (abc1234 … def5678)
- Model and effort: <model>, <effort> – why
- Summary: what changed for the person, in plain words

## Changes
- Screens, behaviour, data, installer, scripts

## Look and feel
- How it follows the existing design; screenshots checked (light, dark, Arabic)

## Languages and guides
- Arabic added; help, user guide, README and release notes updated

## Tests
| Check | Result |
|---|---|
| Build | 0 warnings, 0 errors |
| Automated tests | N/N passed |
| UI checks EN/AR | passed / not run (reason) |
| … | … |

## Bugs found and fixed
- …

## Not verified / limits
- …

## Next steps
- …
```

## 9. Merging and releasing

- Open a pull request from the branch into `main`. Merge only when the definition of done is met, CI is green and the owner approves.
- Pushing, merging, tagging and publishing releases happen **only on the owner's instruction**. Never rewrite a published tag or replace downloads of a published release.
- Releases follow [GITHUB_RELEASE.md](GITHUB_RELEASE.md) and [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md). A version that hasn't passed the clean-machine cycle and trusted signing is published as a pre-release only.
- Delete the branch after it is merged.
