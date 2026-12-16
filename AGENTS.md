# Working on Sounding

These instructions apply to people and agents building or testing Sounding.

## For every build

1. **Check the task and its parent phase.** Use the [Implementation board](https://github.com/orgs/SEARATS/projects/3/views/3) for task status and the [Build sequence](https://github.com/orgs/SEARATS/projects/3/views/2) for phases. Read the linked issues for prerequisites, acceptance criteria, and evidence. The Project's Status field governs task selection. GitHub can also show a separate issue-level status. When choosing the next task, pick one marked **Ready**. If Projects is unavailable, use a current task and prerequisites confirmed by a maintainer. Ask for the current list when choosing work without a confirmed task.
2. **Cross-check the documentation against the task and code.** Start with the [README](README.md), [build guide](docs/building.md), [implementation plan](docs/implementation-plan.md), [design index](docs/design/README.md), [architecture overview](docs/design/architecture-overview.md), and [development specification](docs/design/performance-analyzer-design.md). Use `git ls-files --cached --others --exclude-standard -- '*.md' 'docs/**'` to inventory the rest of the project documentation, including new diagrams, build instructions, and release notes. Follow the links and anchors relevant to the change.
3. **Reconcile the result before handoff.** Update affected documents in the same change. Label planned features and tie support claims to test results. Fix or report unmet acceptance criteria, and flag conflicts that need a design decision. In the PR or build report, name the task and documents checked or corrected. Include the revision, command or scenario, expected and observed results, and a link or path to the evidence. For pre-commit review, identify the base revision plus the working-tree changes, and record the package hash when applicable. Move the task to **In review** when its evidence is ready, or flag the outstanding status update. Close it after evidence review.

For documentation-only changes, verify changed links and task references, and run `git diff --check`.

## Code documentation

Follow the [code documentation standard](docs/code-documentation.md) for new and changed code. Keep a dedicated file header, give integration methods full XML contracts, and summarize other methods, including private helpers and tests. Explain only the decisions and declarations a reader could easily misunderstand. Check the comments against the implementation and review new XML warnings. Use the [scheduled passes](docs/implementation-plan.md#milestone-2-code-documentation) for the remaining files.

## Pull requests

Open one pull request per implementation task. Use a task branch, link the task issue in the PR, and include its acceptance evidence. Start dependent tasks from the merged prerequisite. Use the parent phase issue to track the combined deliverable and its verification.

## Verification evidence

At task pickup, check the [planned tests by task](docs/verification/planned-tests.md) for cases assigned to the task and its phase handoff. Add newly identified future cases there with an owning task and an observable pass condition. In the task PR, link each applicable result or record the reason and next task for an outstanding check. When carrying accepted evidence forward, update its register entry alongside the milestone summary.

Put reproduction commands, expected and observed results, and relevant output in the task PR. Use excerpts that omit account details and machine-specific paths. Keep full logs, captures, screenshots, and test run plans under the ignored `artifacts/` directory.

Keep one summary per milestone under `docs/verification/`. Add results as task evidence is accepted. Record the task and PR links, tested revision, tested configurations, outcome, and artifact SHA-256 when applicable. At milestone handoff, check that the summary covers the exit criteria and names any outstanding checks.

At the start of each task, compare merged implementation PRs with the entries in their milestone summaries. Carry any missing accepted results into this task branch, including results from a previous phase or milestone. Use the tested revision and evidence from each merged PR. Recheck against current main before submitting or updating the PR so concurrent branches record each task once. In the PR description, link the results carried forward, or say the summaries are current. At milestone handoff, submit any final missing entry in a documentation PR if there is no following task PR.

## Build and test

Use the .NET 10 SDK selected by `global.json`. Set `GameDir` using `-p:GameDir=...` or an ignored `Directory.Build.local.props` at the repository root. The [build guide](docs/building.md) gives the build, package, and fixture commands. `PackageWorkshop` stages the package under `dist/Sounding/`. [Task 1.1a](https://github.com/SEARATS/Sounding/issues/4) That target currently stages the three-file baseline. Follow the [planned package and version rules](docs/building.md#planned-packaging-and-versions) as the corresponding tasks land.

- **Offline fixtures.** Keep capture accounting and file formats testable in plain .NET. Exercise state transitions, frame accounting, and export/reopen without launching Sea Power.
- **Keel lifecycle checks.** Keep the [baseline procedure](docs/building.md#check-keel-startup-and-teardown) for M1 reproduction. [#90](https://github.com/SEARATS/Sounding/issues/90) replaces the legacy manual fallback with a Keel 0.9.0 minimum for all in-game use. Verify required APIs, report input, unsupported configurations, and teardown.
- **Retail checks.** Prefer the R.A.T.S. Test Rig. Task 1.1c loads the **same packaged DLL** through Keel on Windows and under Proton on Ubuntu. Record the DLL’s SHA-256, game scripts hash, loader versions, player architecture, OS, Proton version where applicable, and result for each rig. [Smoke-test procedure](docs/building.md#smoke-test-one-package-on-both-rigs) · [Task 1.1c](https://github.com/SEARATS/Sounding/issues/6) · [Rig testing guide](https://github.com/SEARATS/SeaPowerTestRig/blob/main/docs/agent-testing.md)
- **Performance regressions.** For a runtime change, identify when the changed work runs and test the affected path. Use a counted fixture for work that should stop, stay bounded, or run exactly once. Use matched retail traces for claims about game pacing. In the task PR, name the baseline and candidate, the workload and metric, the observed difference, and any unmeasured impact. Fix a repeatable regression or flag it for review. [Performance regression checks](docs/building.md#test-for-performance-regressions)
- **Recorder and release checks.** Follow the [numbered contracts](docs/design/README.md) and [guide acceptance schedule](docs/preview-schedule.md). Carry the actual four-component development version and artifact hash into evidence. Exercise aggregate writes separately from pacing. Record both platforms and the four UI configurations in 3.3.1c and 4.3b.

## Finding game and loader files

In Steam, open Sea Power’s **Manage → Browse local files**. That folder is `<GameDir>`, usually `<SteamLibrary>/steamapps/common/Sea Power`. Proton uses the Windows player and Windows x64 BepInEx in the same game layout.

| Location | What to look for |
|---|---|
| `<GameDir>/Sea Power_Data/Managed/` | Game bindings are in `Seapower-Scripts.dll`. Hash this file to identify the build. The startup shortcut uses the game's `Unity.InputSystem.dll`. |
| `<GameDir>/BepInEx/core/` | `BepInEx.dll` and HarmonyX’s `0Harmony.dll` for loader and patching references. |
| `<GameDir>/BepInEx/plugins/` | The Keel starter in a configured installation. Check `<GameDir>/BepInEx/LogOutput.log` for the current launch. |
| `<SteamLibrary>/steamapps/workshop/content/1286220/<item-id>/` | Installed Workshop items. Keel’s item ID is `3835527459`. Sounding’s planned package has its own item. |

Keep machine-specific paths local. Reference the installed game and loader DLLs in place, and exclude them from Git and the Sounding package.

## Choosing a test rig

- **Existing rig.** When a task first needs a retail run, check the owner’s decision in the conversation or the checkout’s ignored `.sounding-rig.local.md`. If undecided, ask once which existing guests Sounding may use and whether that covers deployment, test runs, and baseline restores. Record the choice there, including a decline, using only guest names and permitted operations. Honor it across builds. Revisit it only if the owner changes their choice or the work needs broader access.
- **Dedicated rig.** If no rig is available or the owner wants separate guests, check the chosen guide’s requirements for Windows Hyper-V, GPU partitioning, memory, disk, and installation media. On a suitable host, offer the guests the phase requires. Specify fresh VM names and directories, resource allocations, and any host changes. Provision only after approval. The owner signs in to Steam with access to Sea Power. [Windows guest](https://github.com/SEARATS/SeaPowerTestRig/blob/main/docs/windows.md) · [Ubuntu/Proton guest](https://github.com/SEARATS/SeaPowerTestRig/blob/main/docs/linux-vm.md)
- **Without a VM.** Honor a decision to skip VMs. Run the available offline checks and list outstanding retail checks by platform. An owner who wants to test on an existing Linux Steam installation can opt into the rig’s [Linux setup](https://github.com/SEARATS/SeaPowerTestRig/blob/main/docs/linux.md).

## Repository conventions

- Always use the Oxford comma.
- If Git stops because an author or committer identity is missing, stop and ask the user which name and email to use. Wait for their explicit answer before retrying. Never infer the identity from history, a remote, a directory, or another repository, and never bypass the prompt with command-line overrides, environment variables, or a Git configuration change.
