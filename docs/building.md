# Build and verify Sounding

Use the .NET 10 SDK selected by [`global.json`](../global.json). The plugin targets .NET Standard 2.1 for the Sea Power player, and the client, CLI, and offline fixtures target .NET 10. Open `Sounding.slnx` in Rider to work on all six projects.

## Find the installed references

Open **Manage → Browse local files** for Sea Power in Steam. Use that directory as `GameDir`. A build reads these files from the installation with BepInEx set up.

| Under `GameDir` | Files |
|---|---|
| `Sea Power_Data/Managed/` | `Seapower-Scripts.dll`, `Microsoft.Bcl.AsyncInterfaces.dll`, `System.Text.Json.dll`, `Noesis.NoesisGUI.dll`, `UnityEngine.dll`, `UnityEngine.CoreModule.dll`, and `Unity.InputSystem.dll` |
| `BepInEx/core/` | `BepInEx.dll` and `0Harmony.dll` |

Download `Controls.dll` from the [sp-controls v0.4.0 release](https://github.com/SEARATS/sp-controls/releases/tag/v0.4.0). Keep it in a local build directory outside tracked source. The build requires SHA-256 `3d24a34a08ab0688f711721a533708c248095b29f065def8d4800e93283bf15f` and verifies it again after staging the package.

Pass `GameDir` and `ControlsDll` on the command line, or create the ignored `Directory.Build.local.props` at the repository root to set both for Rider and the CLI. Use absolute paths.

```xml
<Project>
  <PropertyGroup>
    <GameDir>D:/SteamLibrary/steamapps/common/Sea Power</GameDir>
    <ControlsDll>D:/BuildReferences/sp-controls-v0.4.0/Controls.dll</ControlsDll>
  </PropertyGroup>
</Project>
```

## Build, stage, and test

Run from the repository root. Replace the example paths with your installation and release DLL. With the local props file in place, omit both property arguments.

```powershell
$gameDir = 'C:/Program Files (x86)/Steam/steamapps/common/Sea Power'
$controlsDll = 'D:/BuildReferences/sp-controls-v0.4.0/Controls.dll'
dotnet build Sounding.slnx -c Release "-p:GameDir=$gameDir" "-p:ControlsDll=$controlsDll"
dotnet build src/Sounding/Sounding.csproj -c Release -t:PackageWorkshop "-p:GameDir=$gameDir" "-p:ControlsDll=$controlsDll"
dotnet run --project tests/Sounding.Tests -c Release --no-build -- dist/Sounding
```

**Current development package.** `PackageWorkshop` builds the shared plugin and publishes the CLI for `win-x64` and `linux-x64` from one project. The first restore needs the .NET 10 runtime packs for both platforms, the single-file and trimming tools, and the host’s ReadyToRun compiler. The target copies only the [six package files](#planned-packaging-and-versions) into `dist/Sounding/`. It stops if it finds another file in the staging directory. Move any unexpected files out before retrying. Sea Power, Unity, BepInEx, and HarmonyX provide the compile references in place. The Steam **Add/Remove Required Items** setting for Keel is a release step. [Task 4.4b](https://github.com/SEARATS/sp-sounding/issues/68) · [Keel’s Workshop packaging guide](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/for-mod-authors.md)

**Bundled UI dependency.** The package includes the approved `Controls.dll` beside `Sounding.dll`. Keel must start Controls before Sounding. If a separate mod already supplies Controls, check that Keel selected one v0.4.0 release image. A missing, failed, ambiguous, or unexpected image leaves Sounding inactive. Check Keel’s report and the startup log. The two CLIs build and run independently of the game and the bundled DLL. [Dependency decision](design/later-milestones.md#using-sp-controls-in-sounding)

Each CLI bundles its runtime, trims unused code, precompiles managed assemblies with ReadyToRun, and compresses the bundle. Keep [client requests](../src/Sounding.Client/ClientJson.cs) and [CLI reports](../src/Sounding.Cli/ReportJson.cs) in the generated JSON contracts. Register new result types carried in `object` fields. For schema 1.x, the original data contract reader preserves its closed set of types. The [contract check](../tests/Sounding.Client.Tests/LegacyContractFixture.cs) walks the graph, and the [executable check](../tests/Sounding.Cli.Tests/PublishedReaderFixture.cs) opens historical recordings. Run these checks against the actual package on both platforms after changing publication settings.

**Code documentation.** Each project generates an XML documentation file beside its assembly, including `Sounding.Client.xml` for the library. The current Workshop package excludes these files. Review new XML warnings and check documentation depth against the [code documentation standard](code-documentation.md#build-and-review).

To verify an existing staged folder on a machine with only the SDK, build and run the test project directly. It reads the package and DLL metadata without loading Unity, BepInEx, or the game.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- '<path-to-staged-Sounding-folder>'
```

On Windows, expect the fixture checks to pass and the runner to print the SHA-256 of `Sounding.dll`. The [offline runner](../tests/Sounding.Tests/Program.cs) checks startup, External Control, recording and recovery, phase review, annotations, UI behavior, and the Workshop payload. Record the source revision and DLL hash in the build report. [Task 1.1a](https://github.com/SEARATS/sp-sounding/issues/4)

When comparing packages, use the same checkout line endings for both builds. The plugin embeds XAML as bytes. A change from LF to CRLF in a view can change the DLL hash even if the rendered text is identical.

## Build and test the standalone CLI

Build [Sounding.Cli](../src/Sounding.Cli/Sounding.Cli.csproj) independently with the .NET 10 SDK. The CLI references Sounding.Client and needs no game assemblies. It registers `start`, `mark`, `freeze`, `stop`, `finish`, `cancel`, `discard`, `export`, `run`, `help`, `status`, `capabilities`, `wait`, `recover`, `doctor`, `version`, `sessions`, `captures`, `inspect`, and `validate`. The [fixture runner](../tests/Sounding.Cli.Tests/Program.cs) owns the controlled actions used to exercise [the shared rules](design/client-tasks.md#145--task-222c--cli-foundations-output-conventions-and-help).

```sh
dotnet run --project src/Sounding.Cli -c Release -- help
dotnet run --project src/Sounding.Cli -c Release -- help help --json
dotnet run --project src/Sounding.Cli -c Release -- --version
dotnet run --project src/Sounding.Cli -c Release -- version --verbose --json
dotnet run --project src/Sounding.Cli -c Release -- doctor
dotnet run --project tests/Sounding.Cli.Tests -c Release
```

Compare the overview from no arguments, `help`, `--help`, and `-h`. For one definition, compare `help help`, `help --help`, and `help -h`. The [discovery example](guides/integrators.md#discover-installed-commands) reads the JSON form. Help works offline even when External Control is disabled.

The [diagnostic fixture](../tests/Sounding.Cli.Tests/DiagnosticFixture.cs) creates isolated assembly metadata, two Steam libraries, invalid settings, conflicting counters, and stale or malformed session files. Check that only the selected library contributes Workshop components. Compare the inventory before and after default commands. Include a blocked slot, a compatible update, a restart, and a protocol mismatch.

On each rig, run Version before deployment and Doctor after deployment with Sea Power closed. Expect client information first, then the installed version. Enable External Control for a controlled test, start the player separately, and [compare the reports](guides/integrators.md#check-the-installed-and-running-versions). Run both commands with and without `--live`. Check that default reads preserve files and that two successful live checks consume exactly two sequences without starting a capture. On Ubuntu, verify the player path against the registered custom library and the prefix drive mapping.

To exercise offline inspection, use a fresh scratch directory. The sample writer creates an uncompressed recording, a nested phase, and a separate annotation file. Run these commands from the repository root.

```text
dotnet run --project tests/Sounding.Tests -c Release -- --sample-inspection artifacts/inspection
dotnet run --project src/Sounding.Cli -c Release -- sessions --root artifacts/inspection/Sounding/Captures
dotnet run --project src/Sounding.Cli -c Release -- captures --root artifacts/inspection/Sounding/Captures --has-phases true
dotnet run --project src/Sounding.Cli -c Release -- inspect --root artifacts/inspection/Sounding/Captures --phase P1 --json
dotnet run --project src/Sounding.Cli -c Release -- inspect --root artifacts/inspection/Sounding/Captures --phase P1 --exclusive --annotated --verbose
dotnet run --project src/Sounding.Cli -c Release -- validate --root artifacts/inspection/Sounding/Captures --strict --json
```

Expect one session and one final. The parent covers three frames, including a child with one. Exclusive reports two frames. Annotated changes the parent label from `Recorded parent` to `Révision 航海` and adds three bookmarks. Strict validation succeeds despite raw history rollover. Repeat against both platforms’ retail recordings with the native clients. Compare the final and checkpoint separately, and compare input hashes before and after. See [offline results and exit codes](guides/integrators.md#inspect-a-saved-recording).

The [inspection fixture](../tests/Sounding.Cli.Tests/LiveFixture.cs) uses an isolated filesystem peer. It checks all seven Wait conditions, transitions, deadlines, session and capture replacement, and pending request selection. The interruption fixture delivers native events while the real Wait command is waiting for startup. Compare [the example reports](guides/integrators.md#verify-a-running-session) with the evidence returned by the host.

For [retail inspection](../tests/Sounding.Client.Tests/RetailInspectionFixture.cs), use a disposable installation with a fresh Idle session, External Control enabled at 100 ms, and the separate recovery test gate. The gate records the player path, counts export workers, and delays the first worker by 13 seconds. Run the following command from a native .NET 10 shell in the controlled test rig.

```sh
dotnet Sounding.Client.Tests.dll --verify-inspection <steam-root> <running-game-root> <absolute-cli-path>
```

The driver starts one continuous recording and an investigation phase, waits for a 30-second checkpoint, closes the phase, freezes, and exports. It withholds the Export reply inside the test directory. Expect a single worker, exit 6 during Writing, a recovered original success, and Idle after Finish. Verify the ZIP with `Sounding.Tests --validate <zip> --strict`. Exclude the gate, driver, test outputs, and runtime from the Workshop package. Restore the installation and player settings after the game closes.

To check the standalone executable, publish for the host platform. The first publish needs the matching runtime packs. For Windows, substitute `win-x64` and `sounding-cli.exe`. On Linux, use native .NET and check execute permission after copying the file.

```sh
dotnet publish src/Sounding.Cli -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o artifacts/cli-linux
dotnet run --project tests/Sounding.Cli.Tests -c Release -- artifacts/cli-linux/sounding-cli
```

Copy just the executable into an empty directory and repeat the second command with its new path. The .NET runtime extracts native libraries on first use. Provide a writable extraction location. XML documentation and the fixture runner stay outside the standalone directory.

Expect passing checks for validation, confirmation, exit statuses, diagnostics, evidence, native interruptions, inspection, waits, recovery, and help. The tests capture both streams from child processes. A Windows child uses an isolated console for Ctrl+C. Check for a reported skip if Windows cannot isolate the console. Linux children send themselves SIGINT and SIGQUIT. Both handled signals return 9, with native codes 2 and 3, respectively. The observing process checks forced termination separately.

The fixtures also simulate partial writes, failed flushes, and a prompt that cannot be displayed. On Linux they use `/bin/sh` and `/dev/full` to exercise the actual executable. Run `sounding-cli help --json > /dev/full` and check `$?` immediately. Expect 16 and a short diagnostic on stderr. Repeat without `--json`. A typo with failed diagnostics (`sounding-cli hepl 2> /dev/full`) retains exit 2 and leaves stdout empty. Keep these tests outside the game. [#113](https://github.com/SEARATS/sp-sounding/issues/113) owns the complete Workshop package.

## Check the primary recording commands

Run the [CLI suite](../tests/Sounding.Cli.Tests/ActionsFixture.cs) with both native executables. Pair it with [lost acknowledgements](../tests/Sounding.Client.Tests/RecoveryFixture.cs), [recorder commands](../tests/Sounding.Tests/CommandFixture.cs), and the [manual text checks](../tests/Sounding.Tests/RecordingDescriptionsFixture.cs). Expect identical request bytes on retries, pinned phase IDs on all three End forms, and no counter reads while describing provider bindings. Both manual and automated text fields reject an absolute path inside backticks or parentheses and accept `Air/Sea`.

On each rig, enable External Control and run the [bracketed workflow](guides/integrators.md#bracket-a-workload-yourself) twice without restarting the player. Leave the panel closed, include paused and unfocused input, and use separate invocations. Compare a named controller with the default one. Check independent marker and phase numbering, a new capture GUID, and the same session. Repeat Stop before Finish. Expect the same destination and unchanged hashes. Check the published capture with strict validation before releasing it. Verify Idle, cleared ownership, and preserved files afterward. Keep failure injection confined to disposable test installations. [Detailed cases](verification/recording-checks.md)

## Check Freeze, Cancel, Discard, and Export

Run the [command fixture](../tests/Sounding.Cli.Tests/CutoffFixture.cs), [recovery fixture](../tests/Sounding.Client.Tests/RecoveryFixture.cs), and [recorder replay checks](../tests/Sounding.Tests/ReplayFixture.cs) with the suites above. Check the [state matrix](design/client-tasks.md#recorder-state-matrix). Count client writes and submitted requests on refusal. Expect zero for missing confirmation, default No, explicit No, interruption at the prompt, and a changed target. Exercise real confirmation through the command host with controlled input. Repeat standalone help and non-interactive refusals with both native executables.

On each retail rig, leave the panel closed. Use [separate Freeze and Export](guides/integrators.md#freeze-and-export-separately). Check both modes, the same capture through Tail, an intervening command, and one publication across repeated requests. Compare hashes and modification times. Verify the exact saved recording before release. Repeat with Cancel after a completed checkpoint and Discard before and after publication. Check Idle, preserved files, and a fresh capture number on re-arm. Use disposable fixtures for deadline boundaries, storage faults, stale confirmations, and annotation changes.

## Check timed recording

For [#112](https://github.com/SEARATS/sp-sounding/issues/112), run the recorder, client, and CLI fixtures above. The [recorder fixture](../tests/Sounding.Tests/CheckpointFixture.cs) starts sampling after a simulated setup delay. At 60 seconds with a 30-second interval, expect one checkpoint and an owned Frozen capture. Delay the next update from 59.5 to 62 seconds. Verify two seconds of overshoot, no checkpoint at cutoff, and a three-second gap including half a second lost at the simulated clock rewind. Repeat with a sealed writer and no client requests. The [CLI integration fixture](../tests/Sounding.Cli.Tests/RunFixture.cs) drives the real offline recorder, checks both formats and all five validation outcomes, and drops acknowledgements before recovery.

With the same plugin on both rigs, leave the panel closed, start a paused scenario, move focus away, and use the native client. Run `sounding-cli run --duration 35 --checkpoint-interval 30 --verbose --json`. Capture stdout and stderr separately. Compare the GUIDs, clock frequency, requested seconds, and cutoff ticks against the manifest. Verify each SHA-256 independently and verify Idle with live Status. Repeat with Ctrl+C after Armed. Expect exit 9 with a shorter saved recording. Terminate a separate client after Armed and verify the owned Frozen recording without a final. Use explicit Export, Validate, and Finish on that target. See the [Run guide](guides/integrators.md#one-timed-recording) and [acceptance cases](design/client-tasks.md#151--task-222i--timed-recording-and-automated-completion).

## Build and test the independent client

The .NET 10 SDK can build [Sounding.Client](../src/Sounding.Client/Sounding.Client.csproj) and run its [fixtures](../tests/Sounding.Client.Tests/Program.cs) without Sea Power, Unity, BepInEx, or Keel. Use native .NET on Linux, including when the player runs through Proton.

```powershell
dotnet build src/Sounding.Client/Sounding.Client.csproj -c Release
dotnet run --project tests/Sounding.Client.Tests -c Release
```

Expect nine passing groups covering the historical data contract, installation discovery, snapshots, response validation, deadlines, competing publishers, controller storage, recovery evidence, and process locks. The lock fixture starts separate copies of the runner and terminates its own submitting child after publication. The fixtures use temporary files and simulated deadlines. They report any link or permission check the current account cannot perform. For a standalone check, copy the runner’s Release output to a host with the .NET 10 runtime and run `dotnet Sounding.Client.Tests.dll`.

The [integration example](guides/integrators.md#read-a-session-from-net) uses the public observation API. [Persistent controllers](guides/integrators.md#recover-a-persistent-request) also support read-only recovery. The [#105 checks](verification/milestone-2.md#persistent-controllers-and-request-recovery) use internal mutation methods. Use the [public recording API](guides/integrators.md#record-from-net) for all seven recording commands and explicit Export.

For the [controlled recovery fixture](../tests/Sounding.Client.Tests/RetailRecoveryFixture.cs), use a disposable installation with a fresh session, External Control enabled, and the separate writer gate described in the task PR. Run `dotnet Sounding.Client.Tests.dll --verify-recovery <steam-root> <running-game-root>` in native .NET. Expect three final writers for three captures. Restart the player with the same data, and run the same command with `--verify-restart`. Expect a retained Finish, one unresolved request from the previous session, and a new session still at sequence 1. Keep test assemblies and the gate outside the Workshop package.

## Check the External Control handshake

The development build publishes a [session snapshot](guides/integrators.md#initial-session-snapshot) after Keel startup. Command handling starts in [#26](https://github.com/SEARATS/sp-sounding/issues/26). To check [#25](https://github.com/SEARATS/sp-sounding/issues/25) offline, run the following from the repository root.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --control
```

The fixture uses disposable roots and a second process. Expect one owner per installation, no automatic takeover, a complete snapshot across replacement, safe stale recovery, five-second retries after transient publication failures, and no control attempts over 10,000 disabled frames. The package suite also checks the version and the in-game entry point.

For retail checks, use [the opt-in setting or process flags](guides/user-guide.md#publish-recorder-state). Locate the active BepInEx root from the installed game. On Linux, find Steam app `1286220` in the registered library and verify the running player’s installation and Proton prefix. Keep exact-case paths and resolve `Sounding/Control/session.json` relative to that root. Repeat with a custom Steam library.

1. Enable publication before startup. Verify a fresh Idle snapshot with no reserved number. Open the panel, arm, and compare its short reference with the snapshot. Cancel to return to Idle. Check that only the current capture fields clear.
2. While the first instance holds `session.lock`, verify a second instance reports contention and retains Manual Control. Check that it leaves the owner’s file unchanged and stays manual-only after the first exits. Restart to acquire the lock. A closed lock file may remain.
3. Disable publication at launch. Use a clean test installation to verify that no control directory appears, including after manual recording. Check both override directions. Keep existing Steam launch arguments intact.
4. In a disposable copy, protect the numbering state with a future schema. Expect the temporary reference and a warning in the panel. Check that the protected bytes remain intact. Exit and verify that the owned snapshot is gone.

## Check shared command execution

Use the file commands from [#26](https://github.com/SEARATS/sp-sounding/issues/26), [#27](https://github.com/SEARATS/sp-sounding/issues/27), and [#95](https://github.com/SEARATS/sp-sounding/issues/95) only in controlled verification. Use the [packaged CLI](guides/user-guide.md#run-the-packaged-tools) for ordinary scripted workflows.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --commands
```

The [fixture](../tests/Sounding.Tests/CommandFixture.cs) sends files through the actual request slot. Expect 0, 100, and 50 empty polls over 1,001 simulated ticks for disabled control, 100 ms, and 200 ms. It holds Stop in Writing, checks two live observers, rejects premature Finish, blocks the export destination, retries explicitly, and checks for missing or replaced output. A manual takeover must preserve the original cutoff and writer lease.

On each retail rig, use three starts with the same package. Compare a manual capture at the same settled menu with control off, then with `PollIntervalMs` set to 100 and 200 in `[ExternalControl]`. Record frame intervals separately from request, receipt, and application times. Follow the [controlled protocol](guides/integrators.md#controlled-command-verification) with the panel closed. Exercise the unfocused, paused player while its game loop runs. Try conflicting shortcuts, cancel the takeover prompt, confirm takeover, and verify the previous controller can inspect the capture but cannot mark it.

## Check recording recovery

Build `0.2.9.1` adds a read-only [recovery reader](../src/Sounding/RecordingRecovery.cs) and [supplementary outcome records](design/storage.md#104--terminal-outcome-file-placement). Run these **test harness** commands on a copy of a recording. See [saved recording inspection](guides/integrators.md#inspect-a-saved-recording) for client and CLI access.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --recovery
dotnet run --project tests/Sounding.Tests -c Release -- --recover $checkpointsDirectory
dotnet run --project tests/Sounding.Tests -c Release -- --recover $numberedCheckpoint
dotnet run --project tests/Sounding.Tests -c Release -- --recover $numberedFinalZipOrDirectory
```

Use the actual `S0001-C0001.checkpoints` folder to select its latest numeric sequence. For an isolated copy, point to the numbered folder itself, keeping its name, such as `0003`. The reader validates the manifest, coverage, markers, phase rows, and three digests. It ignores staging names and preserves gaps. A damaged latest checkpoint needs explicit selection of a surviving earlier one. A damaged final remains visible as a separate problem. Use [the final reader](#reopen-a-capture-offline) for raw frames and older schema 1 recordings.

- The [interruption tests](../tests/Sounding.Tests/RecoveryFixture.cs) exit disposable writers before the first checkpoint, during staging, before and after rename, and after several publications. Expect the prior sequence before rename, the new one after rename, and no measurements before the first publication. A missing final or an abandoned stage alone leaves the outcome and tail unknown.
- Separate the selected measurement cutoff from the known recording end. Freezing at 1,200 seconds with a last checkpoint at 1,080 seconds leaves 120 seconds outside that snapshot. A subsequent final supersedes earlier completion evidence. A later Discard preserves published data and records the release.
- Check the [outcome fixture](../tests/Sounding.Tests/RecordingOutcomeFixture.cs) and [isolated reader fixture](../tests/Sounding.Tests/CheckpointReaderFixture.cs) for conflicting GUIDs, unsupported schemas, altered bytes, semantic errors with renewed digests, and failed atomic replacement. A supplementary failure must keep the primary result, prior evidence, and warning details.
- On each disposable game installation, interrupt only the test process just before a second checkpoint rename. Restart and reopen the first checkpoint. Repeat before the first rename and verify that the restarted game finds no completed checkpoint. Preserve the original directories, hashes, and identifiers. Inspect an isolated copy on the host as well.
- In a fresh recording, Freeze after a checkpoint. Occupy the intended final name with a disposable file, attempt Export, remove the obstacle, and replay the exact request. Expect the original failure. Retry explicitly with a new request and verify one final. Discard and reopen it. In another recording, block the outcome stage before Cancel. Expect successful release with `outcome_write_failed`. Arm again with checkpoints enabled. From `0.2.9.2`, the panel shows the new counts alongside the earlier warning and its capture reference. A normal shutdown while still recording can preserve a confirmed interruption when a checkpoint exists.

[Recording and storage checks](verification/recording-checks.md) · [Recovery contract](design/recording-tasks.md#129--task-22c--recover-interrupted-recordings-and-preserve-publication-evidence)

## Check periodic checkpoints

Build `0.2.8.1` adds optional cumulative checkpoints in both modes. Run the [scheduler](../tests/Sounding.Tests/CheckpointFixture.cs), [filesystem](../tests/Sounding.Tests/CheckpointFilesFixture.cs), and [snapshot](../tests/Sounding.Tests/CheckpointSnapshotFixture.cs) fixtures together.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --checkpoints
```

With a 60-second interval and a stall through second 375, expect a gap at `0005`, a 15-second delay for `0006` when free, and the next deadline at 420 seconds. A busy writer skips the latest deadline too. Check that 9,000 frames survive a delayed failure, three skipped deadlines, and recovery at `0006` in the separate 30-second test. Check Windows access denial, a blocked directory, seven injected file failures, and the combined write limits. The measured sampling loop should allocate zero bytes after warmup. Compare seal and worker costs separately.

On a disposable installation on each rig, use the [file protocol](guides/integrators.md#controlled-command-verification). Match two main-menu runs with one bookmark each. Omit both settings on the first. Set `checkpoint_interval` to 30 and `checkpoint_limit` to 2 on the second. Compare frame intervals through the first seal. Check sustained and rolling writes including Stop separately from pacing.

1. Check that the first published folder has exactly four files. Verify the three SHA-256 entries against the closed files. Inspect the cumulative cutoff, scenario, marker rows, capability summary, and `phases.csv`. Expect only the header when there were no phases.
2. Occupy the second destination with a disposable test file before its deadline. Verify that the file and first checkpoint stay intact. Remove only the test file. Expect `0003` on schedule, one failure, two completions, and continued sampling at the limit. Stop, Finish, and reopen the final ZIP or directory with `--open`.
3. Cancel a third recording after its first successful seal. Repeat with [manual settings](guides/user-guide.md#periodic-checkpoints), Stop now, and Discard. Confirm the locks, counts, retained checkpoints, and absence of extra finals.

The shared writer charges logical bytes for numbering, control, checkpoints, and final data before each write. The [shared limiter](../src/Sounding/WriteBudget.cs) bounds bursts and sustained output. Check loader diagnostics and reads separately during [full I/O qualification](design/cli.md#31--exported-capability-reports-and-v1-io-acceptance). Physical disk traffic can differ.

Run `--checkpoints` to check a cutoff during a paced write. While sampling, control and checkpoints share the recording allowance. After the recorder seals history, the outstanding checkpoint finishes under the aggregate limit and keeps its checkpoint byte count. The final export waits for that worker. Compare the simulated limiter wait with the [measured Stop times](verification/milestone-2.md#checkpoint-drain-and-lost-replies) for both formats. The default 120-second wait includes serialization, storage, and reply delivery.

Run `--replay` on Windows to exercise failure to create a Stop reply after publication. Confirm that recovery returns the saved result and an identical retry leaves the publication count unchanged.

## Check investigation phase boundaries

Build `0.2.12.1` adds live phases to [Mark](guides/integrators.md#controlled-command-verification). Use the [offline harness](#reopen-a-capture-offline) and run `dotnet $tests --phases`. Expect two passes on Windows. The file exchange fixture requires Windows. The lifecycle fixture also runs on Linux.

- [Control](../tests/Sounding.Tests/PhaseControlFixture.cs) exercises repeated labels, pinned targets, lost replies, stale revisions, both limits, and takeover while End is pending. Expect one revision advance per accepted boundary. The ninth nested Begin fails. The 257th Begin fails even after End. Capacity wins when both limits apply. Bookmarks and End still work.
- [Lifecycle](../tests/Sounding.Tests/PhaseLifecycleFixture.cs) checks a phase spanning five scenario changes, segment changes, and gaps. It verifies completed children, early Stop, and manual and automatic Freeze. Open phases truncate at the cutoff without extra markers. After warmup, 100,000 samples with eight open phases must cause zero managed allocations and zero new control snapshots.
- On each rig, use the same package and [controlled requests](guides/integrators.md#controlled-command-verification). Leave the panel closed. Replay Begin and End after consuming their replies. Check that an old ID cannot close a replacement with the same label. Keep a root open while switching away from the game, loading an Intro scenario, pausing, returning to the menu, and loading a second scenario. Open and close children in the background and while paused. Verify the root remains first in `active_phases`. Begin another child in Tail. Check that Frozen shows an empty stack and rejects End. Export, Finish, start another recording, verify numbering restarts at `P0001`, and Cancel.

[Task #98](https://github.com/SEARATS/sp-sounding/issues/98) covers live boundaries.

## Check phase statistics

Build `0.2.13.1` measures the whole capture and each investigation phase in memory. Run `dotnet $tests --phase-statistics` with the [offline harness](#reopen-a-capture-offline). Expect two passes on Windows or Linux.

- The nested timeline gives a 120-second parent 50 exclusive seconds. One child averages 40 FPS across two intervals of equal frame count and different duration. Another fixture records 6,000 frames over 100 observed seconds, reports 60 FPS, and identifies 20 seconds without coverage.
- At 3,000 ticks per second, intervals of 25, 50, 100, and 150 ticks exceed the 30, 60, and 120 FPS budgets once, twice, and three times respectively. Only the 150-tick interval is a hitch. A complete frame belongs to the phase when its end tick falls after Begin and at or before End.
- Compare the earlier snapshot with the later one. Each includes descendants once. A completed phase retains exact nearest-rank percentiles if all applicable observations were available at completion. Otherwise, check the retained sample count and the unavailable full-phase result. With no retained samples and no preserved exact result, all ranks are unavailable.
- Check nine memory metrics, including a zero reading and unavailable observations. Compare endpoints within one segment. An exclusive interval cannot claim a net change spanning a child.
- At 256 records, compare depths zero, one, and eight. Every valid frame updates the capture. Only the innermost phase receives an additional update. Expect zero managed allocations across 500,000 warmed updates at each depth. The fixture reports setup allocations, time per update, snapshot time, and snapshot allocations separately.

Run `dotnet run --project tests/Sounding.Tests -c Release -- --percentiles` for the [long-phase study](design/later-milestones.md#long-phase-percentile-decision). Expect separate full and retained ranks, signed errors for two histogram widths, allocation counts, and paired timings. Timing varies by machine. The estimator exists only in the fixture.

For [#99](https://github.com/SEARATS/sp-sounding/issues/99) retail verification, compare the previous and candidate packages at the same main menu on both rigs. Keep the panel closed. In each mode, open eight levels, close seven, freeze, and let Tail truncate the root. Record any earlier hitch trigger separately. Compare the frozen totals with independent calculations from the retained frames, markers, and memory samples when the full recording fits. Manual controls and review follow in [#101](https://github.com/SEARATS/sp-sounding/issues/101) and [#102](https://github.com/SEARATS/sp-sounding/issues/102).

## Verify saved phases

Build `0.2.14.1` adds [phase records](design/phase-table.md) to checkpoints and both final formats. Run `dotnet $tests --phase-files` with the [offline harness](#reopen-a-capture-offline). Expect three passes covering serialization, recovery, and a 256-phase recording. Compare file hashes across a ZIP and directory written from one frozen recording. The reader opens the ZIP directly.

1. Enable checkpoints at 30 seconds with room for at least three. Use External Control at 100 ms in continuous mode. Complete 248 phases with repeated labels, open eight nested phases, and add 12 ordinary bookmarks. Wait for the next checkpoint. Verify that recording continues, then freeze, wait for Tail to end, and export.
2. Use `dotnet $tests --recover <checkpoint>` on a copy of the newest numbered folder in isolation. Expect 248 completed phases, eight active phases, and an unknown recording outcome. Verify the eight levels and the separate inclusive and exclusive measurements. Compare the checkpoint cutoff with the later end.
3. Run `dotnet $tests --validate <final> --strict` and `dotnet $tests --recover <final>`. Expect 248 completed and eight truncated phases. Confirm the earlier checkpoint has the same digest after inspection. Run on both rigs with the same DLL. Record snapshot preparation time, worker publication, aggregate write counters, and export time separately.

An interruption record must identify the recording and the latest checkpoint before recovery can report Interrupted. The stored row stays Active. A known recording end after a failed final does not establish any missing phase endpoints. Damaged hierarchy or boundary evidence is incomplete. Keep the source for diagnosis and select a surviving checkpoint explicitly.

## Check continuous recording

Run the [continuous fixture](../tests/Sounding.Tests/ContinuousFixture.cs), [command replay](../tests/Sounding.Tests/ReplayFixture.cs), and [reopen checks](../tests/Sounding.Tests/ReopenFixture.cs).

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --continuous
dotnet run --project tests/Sounding.Tests -c Release -- --replay
dotnet run --project tests/Sounding.Tests -c Release -- --reopen
```

Expect 4,113 completed intervals, 4,112 hitches, 17 overwritten frames, 3,600 overwritten automatic events, three overwritten bookmarks, and no managed allocations in the warmed ingestion loop. The scenario fixture follows the [five-transition sequence](design/storage.md#116--scenario-transitions-during-recording) through 13 minutes and 22 seconds in each mode. Reopening a separate saturated recording must recover 513 cumulative hitches after the last raw hitch has rolled out.

On both rigs, use the [file protocol](guides/integrators.md#controlled-command-verification). Start at the main menu with no mode parameter. Capture live Status around groups of three frame delays above 50 ms with the panel closed, open, and the game unfocused. Confirm that the interval and hitch counts grow, the display refreshes, and the recording stays Armed. Keep the same capture through two Intro scenarios and the menu between them. Check detected titles against the briefings. Mark, Freeze, Export, Finish, and reopen the recording. Repeat with manual **Continuous** and **Stop now**. Restore **Freeze on hitch** and check the automatic tail.

### What the detector can observe

[RetailScenario](../src/Sounding/RetailScenario.cs) reads loaded Unity scenes and the existing `SceneCreator` on the [qualified scripts build](../src/Sounding/MissionClock.cs). It checks once at arm and then at most once per 250 ms of unscaled game time while sampling. A stalled game loop or a short-lived scene can hide a transition. Setting `[Recording]` → `DetectScenario = false` disables both checks. Missing signals never block the capture. A later title can refine a known scenario without counting another transition.

With Sea Power 0.9.3-261116 on Windows and Ubuntu with Proton, both Intro briefings matched the detected titles. Each recording went from Main menu through Loading, the first mission, Main menu, Loading, and the second mission. The menu includes scenario selection. A loaded Mission scene with a creator still initializing reports Loading. When `IsLoadingDone` becomes true, the localized `CurrentMissionName` can appear before the loading screen clears. Titles are not unique scenario identifiers. The editor scene, campaign scenes, and linear campaign flag supply additional context when available. The Intro scenarios exercise standalone missions. Editor and campaign identification still need [separate retail checks](https://github.com/SEARATS/sp-sounding/issues/101). An unrecognized scripts build, a missing creator, or incomplete initialization can leave the context unknown. The last confirmed context survives a temporary failure. Check [detection and fallback](design/storage.md#115--automatic-scenario-detection-and-fallback) before extending these signals.

## Check replay and recovery

Run both fixtures on Windows for the complete file checks. On other native .NET hosts, the shared command fixture omits its Windows slot lifecycle. The two fixtures below check that the slot remains protected when Windows file operations are unavailable. Test the Windows player under Proton separately.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --replay
dotnet run --project tests/Sounding.Tests -c Release -- --housekeeping
```

- [Replay](../tests/Sounding.Tests/ReplayFixture.cs) holds the writer, loses acknowledgements, and retries the exact request. Expect one arm, one bookmark, one successful publication, and one release. Status 43 and Capabilities 44 finish ahead of Stop 42. The lookup at 45 retrieves the original failure. A Finish refused during Writing remains refused afterward.
- Run `--control` to check Cancel at 1,999, 2,000, and 2,001 ms without a heartbeat. Only the first may abandon the tail. Run `--panel` for refusal, stale clicks, and cleanup retries. The replay fixture also exercises Freeze, Cancel, Discard, and explicit Export. Repeat on each rig. Reject Export while active, preserve the first Freeze cutoff, and verify no automatic publication. Delay Export 42 and complete both observers during Writing. Verify a rejected release never runs later. Compare all saved files before and after confirmed Discard.
- [Housekeeping](../tests/Sounding.Tests/HousekeepingFixture.cs) checks slot replacement, quarantine, file conflicts, retention limits, and progress across bounded passes. Expect one warning across repeated polls of the same blockage, a cleanup pass at 15 minutes, and no idle snapshot rewrites.
- On both rigs, use a disposable installation and the same package. Check the panel with a partial request. Preserve the file and confirm a complete supported request missing its GUID moves intact to Quarantine. Test the active writer and destination collision safeguards separately. Exercise [recovery](guides/integrators.md#recover-a-mutation) after a publication failure and a new Stop. Hold the writer over five seconds to check observers and conflicting requests. Reopen the single final recording and compare its bookmark and GUIDs with the replies.

## Check session and capture identities

Run the [#91](https://github.com/SEARATS/sp-sounding/issues/91) fixture without the game from the repository root.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --identity
```

Expect one reservation across four arms, preserved GUIDs through export retry, and `S0151` for conflicting evidence topped by session 150. A competing process must fail while the first holds the lock. An interrupted publication leaving 42 in the primary and 41 in the backup must yield 43 on restart. The fixture creates disposable installations under `artifacts/capture-tests/`. It also checks manual fallback, automated refusal, imported manifests, and counter limits. The full suite exercises the plugin shortcut and re-enable against a simulated loader.

The first arm uses the active BepInEx root. Under `Sounding/`, each allocator takes an exclusive handle on `state.lock` and reconciles `state.json`, `state.json.bak`, and recognized entries in `Captures/`. Both state files record the highest reservation. A closed lock file can remain in place. An interrupted attempt can leave a gap. Recovery retains damaged originals under unique `.damaged` names and protects newer state schemas. Back up the Sounding data folder before removing the loader. Keep [older baseline exports](#publish-a-baseline-capture) separately.

[Identity lifecycle](design/recording.md#04--identity-allocation-persistence-and-recovery) · [Reconciliation](design/storage.md#108--contradictory-allocation-evidence) · [Failure cases](design/storage.md#109--unsafe-session-number-allocation)

## Planned packaging and versions

Edit `Version` in [Directory.Build.props](../Directory.Build.props) for each development candidate. [Directory.Build.targets](../Directory.Build.targets) generates the compile-time constant for BepInEx and capture manifests from that same value. Build the offline fixtures from the candidate revision. They compare the package and exported version with their own assembly version, including the fourth component. Keep Milestone 1 evidence tied to `0.1.0`.

Use `0.<milestone>.<task>.<build>`. The task sequence starts at 1 in each milestone. Assign the next unused number when adding a task, and start its build at 1. Routine compilation consumes no number. Record the task, issue, revision, version, and DLL SHA-256 with the verification results. Retest the exact same bytes on the other rig with the same number. For example, [#90](https://github.com/SEARATS/sp-sounding/issues/90) begins at `0.2.1.1`, a corrected candidate uses `0.2.1.2`, and [#91](https://github.com/SEARATS/sp-sounding/issues/91) starts at `0.2.2.1`. Compare components numerically, so build 10 follows build 9. Use the [version rules](design/recording-tasks.md#118--product-versions-and-stable-releases) for the coordinated transition to `1.0.0` and tag `v1.0.0`.

For [#113](https://github.com/SEARATS/sp-sounding/issues/113), stage [the complete mod](design/client-tasks.md#152--combined-sounding-distribution) once in `dist/Sounding/`. The fixture compares exact relative paths and inspects the Windows PE and Linux ELF headers without running the tools. The separate [client build](guides/integrators.md#read-a-session-from-net) supplies the reusable DLL and XML documentation.

| Relative path | Check |
|---|---|
| `Sounding.dll`, `Controls.dll`, `_info.ini`, and `LICENSE.txt` | Verify plugin identity, metadata, versions, the released Controls digest, the notice, and discovery with both tools present. |
| `CLI/Windows/sounding-cli.exe` | Run on Windows x64 in place and as the only file copied to a clean directory. |
| `CLI/Linux/sounding-cli` | Check executable permissions and run natively on Linux x64 in both locations, including against the Proton installation. |

Run the CLI fixtures against each staged executable on its own platform. For Windows use `dotnet run --project tests/Sounding.Cli.Tests -c Release -- dist/Sounding/CLI/Windows/sounding-cli.exe`. For Linux use `dotnet run --project tests/Sounding.Cli.Tests -c Release -- dist/Sounding/CLI/Linux/sounding-cli`. Repeat with the executable copied alone. Verify replacement and [Linux execute permission](guides/user-guide.md#run-the-packaged-tools). Compare a plugin-only start with the complete folder at the same menu. Record Keel scan time, plugin count, startup, and Manual Control before using either tool.

Run each tool’s `version`, help, offline inspection, and live checks. Self-contained tools must work without an adjacent runtime or game DLLs. Point live commands at the actual game installation. Record sizes, hashes, and versions. Refresh a standalone copy from the next complete package. Verify downloads from Workshop and GitHub Releases in 4.4. Keep Keel as the sole required Workshop mod and publish no separate CLI download. [Player instructions](guides/user-guide.md) · [Preview schedule](preview-schedule.md)

## Replay the capture timeline

From the repository root, run this with the .NET SDK alone. It also runs as part of the full package check above.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --timeline
```

The fake clock starts at tick 42,000,000 and advances at 3,000,000 ticks per second. The fixture replays an arm, an observation at a segment boundary, a cancellation, and a second arm. Expect `[0, 1250000, 1303000, 1303000, 4000000]` in whole microseconds from the original session origin. The equal values identify the observation and the next segment’s start at the same tick. The fixture also checks the UTC anchor, fresh identities, long-session conversion, and zero additional clock reads across 10,000 idle updates. File publication and reopening belong to phase 1.4. [Task 1.2a](https://github.com/SEARATS/sp-sounding/issues/8)

## Replay bounded history

Run the retention fixture with the SDK alone. The full package check includes the same replay.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --history
```

The long run supplies 290,520 frames and 7,264 one-second memory observations spanning 122 minute buckets. Expect 4,096 frames, 7,200 samples, and 120 buckets retained in chronological order, with zero managed bytes allocated on the recording thread during ingestion. Separate hitch runs exercise the inclusive 50 ms threshold, the ten-second lookback, and the two-second deadline. One fills the raw ring before the trigger and expects five rolling overwrites, short prehistory, and 40 dropped tail frames. Another retains a complete lookback after earlier overwrites. The segment fixture checks missing and measured-zero memory, discontinuities, and re-arm. [Task 1.2b](https://github.com/SEARATS/sp-sounding/issues/9) · [Retention fixture](../tests/Sounding.Tests/CaptureHistoryFixture.cs)

## Replay capture controls

From the repository root, run the offline controller fixture with the .NET SDK. The full package check also exercises tail cleanup through the plugin’s `LateUpdate`.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --capture-lifecycle
```

The manual freeze run requests a tail at tick 100 on a 1 kHz clock. Expect 105 completed frames and three memory reads through tick 2,100, then zero additional samples over 10,000 frozen updates. The fixture also drives freeze-on-hitch, a silent heartbeat, immediate stop in Armed and Tail, cancel, and rollback after partial setup. It counts one live registration after re-arm and checks a delayed callback from the old arm. While a simulated writer holds the frozen data, Finish and Discard must be rejected. Returning the reference permits retry or Discard. Finish also requires successful publication. [Task 1.2c](https://github.com/SEARATS/sp-sounding/issues/10) · [Controller fixture](../tests/Sounding.Tests/CaptureLifecycleFixture.cs)

To reproduce the failed-detachment regression, use the same controller fixture. It keeps the provider callback registered across repeated cleanup errors and forces collection. Stop and an elapsed tail must retain all three histories for retry. Cancel, failed setup, and unload must release abandoned histories and leave the stale callback inert, including when unload happens inside Stop cleanup.

## Check the frame heartbeat and controls

Run `dotnet run --project tests/Sounding.Tests -c Release -- --heartbeat`. The offline fixture brackets Update with known work, replaces the loop, and expects a single gap with no frame across the switch. Expect 10,000 complete intervals after warmup with no managed allocations, repeated loop searches, or duplicate samples. [Task 1.3a](https://github.com/SEARATS/sp-sounding/issues/12) · [Fixture](../tests/Sounding.Tests/FrameBoundaryFixture.cs)

With the game focused and Keel’s report closed, hold Ctrl+Shift and press one key at a time. Release it before the next command.

| Key | Action |
|---|---|
| F8 (configurable) | Arm when idle. Press again while sampling and check that the same recording continues. |
| F9 (configurable) | Show or hide the [Sounding panel](#check-the-in-game-views). |
| M | Mark the current instant during recording or the tail. |
| S | Stop immediately and retain the capture, including any markers. |
| D | Open the panel’s Discard prompt for a manual frozen capture, including after a successful export. An active recording or writer prevents Discard. |

A frame of at least 50 ms starts a two-second tail. Open the panel to review or export the frozen recording. Finish or discard it before arming again.

For the cleanup regression, place peer callbacks on both sides of the heartbeat and add callbacks and a group beneath it. Exercise Stop, Cancel, and unload on separate captures. After each exit the heartbeat must be gone. Its children must run in the same order between the original neighbors, and the peer group must keep its own children.

On a retail rig, bracket Sounding’s Update with work in a peer mod. Check one `player_loop_start` sequence. Replace the loop without Sounding’s node while keeping the peer. Require one marked gap, then one `update_fallback` interval per frame with possible misalignment flagged. Stop, wait, discard, and re-arm in the same process on each source. Confirm the frozen count stays fixed and the peer keeps executing. Repeat with a held key, a Keel report, and an unfocused game.

## Check the mission clock

Run `dotnet run --project tests/Sounding.Tests -c Release -- --mission`. The fake clock first pauses, then records 1×, then advances 80 mission milliseconds in 20 real milliseconds at requested 5×. Expect achieved 4×. A reset starts a new segment. A failed read leaves a missing rate and working bookmarks. A prefix of the recognized hash must leave the adapter disabled. [Task 1.3b](https://github.com/SEARATS/sp-sounding/issues/13) · [Fixture](../tests/Sounding.Tests/MissionFixture.cs)

The fixture also fails a read after 100 mission seconds. Recovery at 1 second must mark one `ClockReset`, start segment 2, and omit the interval across the reset. Recovery at 100.04 seconds must keep segment 1. Both cases retain the `ReadFailed` frame and resume at 1× after the next complete interval. The fixture exports each recording, releases it with Finish, and checks the markers, intervals, rate, and selection after reopen. A scene change clears the previous mission’s time even if the first read in the new scene fails.

The [mission adapter](../src/Sounding/MissionClock.cs) requires the full SHA-256 of `Seapower-Scripts.dll` and matching getter signatures. The tested Sea Power 0.9.3-261116 build has hash `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`. With a different hash, expect `UnknownBuild`, working frame timing, and manual markers.

On each rig, capture a paused mission, resume at 1×, accelerate to 2×, return to the menu, and start a second mission. Compare the speed control with the recorded request. Expect no achieved rate while paused. During uninterrupted play, divide elapsed mission seconds by real seconds since the first observation at the current setting. That observation can precede the first complete frame. Restart the calculation after a pause, changed request, missing reading, or gap. A scene change or clock reset starts a new segment. If a hitch freezes capture, record the cutoff and use a new capture for the next observation.

For the [unload regression](verification/planned-tests.md#open-cases-and-evidence), use a separate test mod to make the bound clock getter throw as the mission exits. Expect `ReadFailed` with no rate, continuing frame timing, and a retained manual marker. Verify that the next mission uses a fresh baseline.

## Check counter availability

Run `dotnet run --project tests/Sounding.Tests -c Release -- --counters`. The fixture expects 10,203 intervals, 103 memory samples, and a separate bounded GPU series. A draw-call read, a graphics memory read, and a process read each fail after a valid reading. The failed readers stop, healthy readings continue, a zero batch count remains zero, and a zero GPU duration reports a sentinel. [Task 1.3c](https://github.com/SEARATS/sp-sounding/issues/14) · [Counter fixture](../tests/Sounding.Tests/CounterFixture.cs)

The same command runs the production recorder reader against simulated Unity handles. Deliver two distinct counts, then 10,000 updates with gaps, equal values, and floating-point nanosecond timings. Verify that a second read before the next sample is empty, the next frame supplies fresh data, and the measured loop allocates zero managed bytes. A recorder that stops after its first read fails this test. [Recorder fixture](../tests/Sounding.Tests/RecorderFixture.cs)

Run `--counters` and the full package suite in separate processes. The standalone run exposed an allocation count that the full suite missed on .NET 10.0.13. The fixture keeps enum setup outside the method that measures 10,000 warmed pulses. Both entry points must report zero managed bytes. To check the assertion in a separate test copy, add `GC.KeepAlive(new object())` to one measured iteration. Expect the fixture to fail and report the allocation.

On both guests, record Unity version, graphics API, available names and units, observed values, and reasons for missing data. Check that the second and later frames and one-second samples still contain fresh data. Compare Windows private bytes and working set with independent readings of the running player. On Proton, leave the process fields unavailable until an independent measurement confirms the same process and metric. Confirm the GPU series carries receipt times without claiming a frame match. Keep sampling after a provider failure and verify recorder cleanup at Stop.

The combined phase 1.3 test used Sea Power 0.9.3-261116, Unity 6000.0.85f2, and Direct3D 11. Windows 11 and Ubuntu 26.04.1 with GE-Proton11-16 exposed floating-point CPU and GPU counters in nanoseconds. Both returned main-thread and render-thread timings even with `FrameTimingManager.IsFeatureEnabled()` false. Treat the first readings cautiously. Unity can report repeated values while a recorder starts.

| Measurement | Windows 11 | Ubuntu with Proton |
|---|---|---|
| GPU duration | Positive readings and some startup sentinels | Only sentinels, so no usable duration |
| Private bytes and working set | Cross-checked against the game process | `UnverifiedPlatform` |
| Graphics memory | `NotAdvertised` | `NotAdvertised` |
| Audio memory | Advertised, returned zero bytes | Advertised, returned zero bytes |

At the main menu, the fallback heartbeat sometimes ran before Unity supplied fresh draw-call, batch, and triangle samples. In a follow-up test, all three fields reported `NoSample` together on 8 of 1,708 fallback intervals on Ubuntu and 1 of 1,708 on Windows. Neither guest showed a gap in its 2,252 primary intervals. CPU timing continued on both.

To check a gap, use a separate test mod to count samples in independent, larger recorders without clearing them. Compare their counts with Sounding’s recorder counts just before each read. In all four gaps observed with this diagnostic, the rendering counts stayed flat through `LateUpdate`. Each independent recorder then received two samples before the next read. Sounding retains only the latest sample per rendering counter. Keep the gap visible. A later value cannot reliably be assigned to the earlier interval.

These observations apply to the tested configurations. Repeat the checks when the player, graphics API, or compatibility layer changes. [Task 1.3c](https://github.com/SEARATS/sp-sounding/issues/14)

## Reduce a recording

Run `dotnet run --project tests/Sounding.Tests -c Release -- --statistics`. With a 3,000 Hz clock, expect 102 valid intervals, a median of 51 ticks, p95 of 97, p99 of 150, a maximum of 151, 52 intervals above the 60 FPS budget, and two hitches. The same assertions run before and after Stop. Three memory checkpoints include a zero and a missing reading. The fixture also wraps the frame ring and checks that an empty window has no FPS or percentiles. [Task 1.4a](https://github.com/SEARATS/sp-sounding/issues/16) · [Fixture](../tests/Sounding.Tests/StatisticsFixture.cs)

The [reducer](../src/Sounding/CaptureReducer.cs) uses positive-duration retained intervals only. A window selects frames ending after its lower bound and through its upper bound. It can select one segment or combine retained intervals without adding gaps. Nearest ranks use original ticks. Above budget is strictly greater than the selected frame budget. A hitch includes exactly 50 ms. Memory ranges use available managed heap readings, while the first and last checkpoints retain all their fields and missing reasons.

## Publish a baseline capture

Run `dotnet run --project tests/Sounding.Tests -c Release -- --writer`. This offline test drives the [background writer](../src/Sounding/CaptureWriter.cs) through the recording controller. For the explicit directory option, expect nine streams closed before one rename. The fixture checks a French decimal culture, Unicode, quotes, four spreadsheet formula prefixes, and rejection of paths, account names, and control characters in labels. [Task 1.4b](https://github.com/SEARATS/sp-sounding/issues/17) · [Writer fixture](../tests/Sounding.Tests/WriterFixture.cs)

The fixture rejects and throws during queue submission, cancels before the worker starts, and cancels a wait while the worker still owns the data. It injects errors after a short write, at flush, and at close. During one failure it also locks the staging file on Windows or injects the cleanup error on Unix. Both errors must survive. Every failed attempt leaves the same frozen recording available to retry.

**Current capture format.** From build `0.2.8.1`, the game uses numbered sessions under `BepInEx/Sounding/Captures/S0001_yyyyMMdd-HHmmss/`. The final can be `S0001-C0001.zip` or `S0001-C0001/`. The timestamp is local to the session start. Safe suffixes can describe the session and final recording. The full GUIDs stay in the manifest. A sibling `S0001-C0001.checkpoints/` holds optional schema 2.0 summaries in numbered folders. Use [final validation](#validate-a-final-recording) for schema 2.0 recordings and [recording recovery](#check-recording-recovery) to read checkpoint summaries.

**Earlier baseline format.** The Milestone 1 writer accepted a BepInEx root and created `PerformanceAnalyzer/Captures/<session-id>/<start-utc>_<capture-id>/`. The prefix is the recording start in ISO 8601 basic UTC format, for example `20261213T142558.123456Z`. It uses the session UTC anchor plus `start_us` and stays the same across segment changes, delayed exports, and retries. The ID distinguishes simultaneous starts. The reader also accepts older ID-only folders.

Build `0.2.7.1` adds an optional `recording` object to the development manifest. Check `recording.mode` for the effective recording mode. The existing top-level `mode` still identifies the baseline preset. Whole-recording totals, initial and latest contexts, transition counts, and the loss count for automatic events accompany the retained rows. Each hitch or transition in `event_details` refers to a zero-based marker row. Hitches retain timing, source, coverage, and available context even after their frames roll out. The two independent 512-entry buffers can produce up to 1,024 marker rows. Use the matching reader for these exports. Earlier readers can reject new event kinds or larger tables. From `0.2.8.1`, the final manifest also records checkpoint settings, completion counts, skips, failures, and the last error.

Schema 1.1 uses a JSON manifest and the same UTF-8 CSV tables as 1.0. The optional `gpu_timing_issue` field flags [unreliable GPU timing](#check-gpu-clock-precision). Older captures remain readable. A missing flag does not establish timing accuracy. The manifest records the plugin version, writer assembly, time base, segment sources, display settings and registered BepInEx IDs when known, counter definitions, retained row counts, overwrites, tail drops, and the optional selected frame. Use a short nonpersonal scenario label. The exporter omits unrecognized text and never reads logs or save contents. Review labels and plugin IDs before sharing.

| File | Baseline fields |
|---|---|
| `frames.csv` | Segment, frame ID, timestamps in ticks and session microseconds, hitch, mission status and values, CPU timings in nanoseconds, and rendering counts |
| `memory.csv` | Timestamped memory gauges in bytes and collection count |
| `gpu.csv` | Receipt time and GPU duration in nanoseconds, without frame attribution |
| `trends.csv` | Per-segment minute ranges, frame and hitch totals, tick totals, worst duration, and managed memory range |
| `markers.csv` | Bookmarks, hitches, mission changes, confirmed scenario transitions, and discontinuities |
| `summary.csv` | Spreadsheet-safe scenario, retained frame count, total duration, nearest ranks, maximum, above-budget count, and hitch count |

A missing counter carries its reason beside the empty value. A mission status explains unavailable mission time or speed. Achieved speed also requires an uninterrupted baseline. No qualified unit count, Linux RSS, detailed probes, or calibrated method data are available at this stage. Use the [panel](#check-the-in-game-views) to export a frozen recording.

## Validate a final recording

Build `0.2.10.1` introduced schema 2.0 final directories. The same validation applies to [ZIP recordings](#check-compressed-recordings). Keep all nine files in the original named folder. The [offline harness](../tests/Sounding.Tests/Program.cs) can validate a final with the game closed. For a sample, use the commands in [Reopen a capture offline](#reopen-a-capture-offline) first.

```powershell
dotnet $tests --final
dotnet $tests --validate $example
dotnet $tests --validate $example --strict
```

Expect three fixture passes and two `Valid` results. In a new recording, compare the following files.

- `manifest.json` shares identity, clock, configuration, and cumulative measurements with checkpoints. Expect `kind` of `final`, a null `checkpoint_sequence`, and a completed recording. The `summary` and nearest ranks describe retained frames. Compare `total_frames` with `frames`, overwrites, prehistory trimming, and tail drops before interpreting the result.
- `frames.csv`, `gpu.csv`, `memory.csv`, `trends.csv`, and `markers.csv` retain individual observations and event details. `phases.csv` preserves [investigation phases](design/phase-table.md) through the final cutoff. The manifest replaces the historical `summary.csv`.
- `capabilities.json` describes providers at recording time. Check first and last status, changes and omissions, failure reasons, and sample counts. Review labels and plugin IDs before sharing.
- `checksums.sha256` covers the exact bytes of the other eight files. Compare each digest with `Get-FileHash -Algorithm SHA256`. The writer calculates these during serialization. The separate outcome file is outside this inventory.

Use disposable copies for damage checks. A missing checksum list, incomplete inventory, changed measurement, or changed manifest must give `Invalid`. A missing or damaged capability report alone gives `Valid with warnings`, with exit code 0 normally and 1 under `--strict`. A future major gives `Incompatible`. An access failure gives `Unable to validate`. Check original file hashes after reading. Schema 1.0 and 1.1 recordings retain their original validation rules.

On each rig, record continuously beyond 4,096 frames with a Unicode bookmark and two 30-second checkpoints. Freeze, repeat the [failed export and explicit retry](#check-recording-recovery), and verify both the retained details and the end time beyond the last checkpoint. Repeat with a short recording and checkpoints off. Measure writes across all paths, inspect diagnostics, and check teardown. Use [the standalone CLI](#build-and-test-the-standalone-cli) to compare `status` and `status --live`. Follow the [recording workflows](guides/integrators.md#bracket-a-workload-yourself) with the same controller.

[Task 2.2d](https://github.com/SEARATS/sp-sounding/issues/96) · [Format and coverage](../tests/Sounding.Tests/FinalFormatFixture.cs) · [Integrity](../tests/Sounding.Tests/FinalIntegrityFixture.cs) · [Capabilities](../tests/Sounding.Tests/FinalCapabilitiesFixture.cs)

## Check compressed recordings

Build `0.2.11.1` publishes one standard ZIP by default. A file such as `S0042-C0003_Baseline.zip` contains one folder named `S0042-C0003_Baseline`. Set `CaptureFormat = Uncompressed` under `[Storage]` in `BepInEx/config/dev.sewerlabs.sounding.cfg` before launch for the same folder without a ZIP. Checkpoints stay in separate numbered directories.

Build the [offline harness](#reopen-a-capture-offline) first. The following commands use PowerShell and the same `$tests` path.

```powershell
dotnet $tests --zip
$zip = dotnet $tests --sample-zip artifacts/zip-example
dotnet $tests --open $zip
dotnet $tests --validate $zip --strict
$parent = Split-Path $zip
Expand-Archive -LiteralPath $zip -DestinationPath $parent
dotnet $tests --list $parent
dotnet $tests --validate (Join-Path $parent ([IO.Path]::GetFileNameWithoutExtension($zip)))
```

Expect three fixture passes, the same two frames as the plain sample, and two `Valid` results. Before extraction, opening the ZIP leaves the directory unchanged. After extraction, listing shows the ZIP once with two copies. The reader also accepts one repeated outer folder created by extraction tools.

Listing compares manifest identities and checksum inventories. It leaves measurement tables unopened. Use validation to check the original files. Distinct GUIDs sharing a short reference are ambiguous. Divergent inventories for the same identity indicate a conflict. Select a specific source with `--open` or `--validate`. On a disposable copy, truncate the ZIP and run `--recover` on it. Expect a damage report and the path to a verified directory if one survives. Select that directory explicitly.

On both rigs, block the ZIP destination after two checkpoints and Freeze. Try Export, verify the blocking file, and remove it. Change the stored preference to `Uncompressed` and reload it through the test helper. Replay the failed request and then send a fresh one. Expect the original failure on replay and one ZIP on retry. Stop a second recording and verify a plain directory. Check the saved preference, reopen both publications, compare the extracted checksums, and check the [write budget](design/cli.md#31--exported-capability-reports-and-v1-io-acceptance).

[Task 2.2e](https://github.com/SEARATS/sp-sounding/issues/97) · [Writer](../tests/Sounding.Tests/ZipWriterFixture.cs) · [Reader](../tests/Sounding.Tests/ZipReaderFixture.cs) · [Mixed libraries](../tests/Sounding.Tests/RecordingLibraryFixture.cs)

## Reopen a capture offline

Use .NET 10 from the repository root. The [reader](../src/Sounding/CaptureReader.cs) uses the same plain records as the plugin. The test program can create a synthetic example or inspect an existing completed capture without installing Sea Power.

```powershell
dotnet build tests/Sounding.Tests/Sounding.Tests.csproj -c Release
$tests = 'tests/Sounding.Tests/bin/Release/net10.0/Sounding.Tests.dll'
dotnet $tests --reopen
$example = dotnet $tests --sample artifacts/example
dotnet $tests --open $example
```

Expect two frames, one hitch, four markers, two memory samples, and two independent GPU observations. The selected frame is number 2 in segment 2 with `update_fallback`. Its half-open interval is [1010343, 1060343) microseconds. The median is 103,333 ticks, and p95 and p99 are both 500,001 ticks at 10 MHz. Open the ZIP or the directory containing `manifest.json`. Keep the entire recording name when copying between machines. The standalone sample uses a timestamped name starting at `19700101T000000.000010Z`. That prefix must agree with the recorded start and capture ID. The reader also accepts legacy ID-only folders.

The [reopen fixture](../tests/Sounding.Tests/ReopenFixture.cs) checks the UTC prefix, ID-only folders, empty and wrapped captures, a later minor schema with additive fields, a future major, truncated data, missing reasons, name conflicts, and retries. On Windows it temporarily denies subdirectory creation in a new fixture directory and holds an exclusive file handle to exercise a sharing violation. Separate disposable writers exit immediately before and after rename. Only the second capture should be discoverable and readable. A conflicting export must leave the original files intact. [Task 1.4c](https://github.com/SEARATS/sp-sounding/issues/18)

### Test actual space exhaustion

On Linux with .NET 10 and unprivileged mount namespaces available, build the test project and run the following from the checkout. The private mount disappears on exit. The fixture submits one recording without filler files, checks for an OS disk-full error, and retries the same recording on the larger filesystem.

```sh
mkdir -p artifacts
unshare --user --map-root-user --mount --propagation private -- sh -ec '
  tiny=$(mktemp -d "$PWD/artifacts/tiny.XXXXXXXX")
  mount -t tmpfs -o size=64k,nodev,nosuid,noexec tmpfs "$tiny"
  dotnet tests/Sounding.Tests/bin/Release/net10.0/Sounding.Tests.dll --capacity "$tiny" "$PWD/artifacts/retry"
'
```

Expect error 28, no published directory from the failed attempt, and 4,096 retained frames with frame 100 selected after retry. The Windows fixture injects disk-full errors at specific stream operations. The separate bounded filesystem test exercises the actual capacity limit. These checks cover offline file handling. [Retail baseline procedure](#qualify-the-retail-baseline)

## Qualify the retail baseline

For [1.5c](https://github.com/SEARATS/sp-sounding/issues/22), use the same staged package and [record each rig’s configuration](#smoke-test-one-package-on-both-rigs). Keep the functional run separate from the [paired pacing runs](#test-for-performance-regressions).

1. Warm Intro 01 Red Sea Breakout. Start a recording, mark pause, 1×, and 2×, and compare the speed control with [mission readings](#check-the-mission-clock). Preserve any automatic cutoff and record the next observation in a new capture if needed.
2. Stop, select **Slowest**, and record the ID, segment, frame number, interval, markers, and displayed statistics. Export, return to the menu, and [reopen the folder](#reopen-a-capture-offline) on the same rig. Check the UTC recording start, selection, and values against the frozen capture.
3. Repeat with one optional provider failing after valid observations. Check that the affected cells retain a missing reason, valid frames continue, and a new segment clears the old graph history. Compare one-second FPS and five-second medians and peaks with the [original observations](#check-the-in-game-views). Check the [GPU clock warning](#check-gpu-clock-precision) on affected configurations. Keep the initial bottleneck placeholder. [4.2d](https://github.com/SEARATS/sp-sounding/issues/87) owns classification and expiry tests.
4. For pacing, record the external logger’s observation point and cadence. Verify a known timing pattern outside the measured intervals and compare frame counts and elapsed time over marked windows. Compare individual frames only with a proven clock mapping and frame correspondence. Keep the same cap and indicator policy across comparable runs. Changing the overlay’s budget line does not change the game’s cap.

A hitch of at least 50 ms starts a two-second tail. Verify that both ends of each global recording interval are **Armed** or **Tail** on the same capture. Report any interrupted interval separately. Exclude time spent frozen, exporting, or re-arming. Short, repeated windows within a process contribute to one run. They cannot establish the sustained overhead budgets in [4.3a](https://github.com/SEARATS/sp-sounding/issues/63).

## Check GPU clock precision

The Ubuntu rig used GE-Proton11-16 with WineD3D and Mesa 26.0.8’s D3D12 driver. During the investigation, an independent Unity recorder returned 19,061 zeros and three readings of 137,438,953,472 ns. A separate OpenGL process saw the same timestamp step. The Windows control gave 512 distinct timestamps in 256 query pairs. These observations describe those two configurations only.

At arm time, Sounding checks for Wine, the Direct3D 11 player, and a Unity adapter name beginning with `D3D12 (`. On that path the overlay reports **GPU unavailable (clock precision)**. The manifest records `gpu_timing_issue` as `unverified_wine_d3d12_clock`. You can continue recording, review frames, and export without acknowledging the warning. There is no override to plot those readings. Treat the entire GPU series in that capture as diagnostic only. The adapter name stays local. In `gpu.csv`, positive durations retain their original nanoseconds, and zeros keep the existing `Sentinel` reason. On other paths, **GPU (unaligned)** means the graph uses the time Sounding received the reading. The GPU may have completed that work earlier, so a spike cannot be assigned to a specific frame.

Run `dotnet run --project tests/Sounding.Tests -c Release -- --gpu-clock`. The [fixture](../tests/Sounding.Tests/GpuClockFixture.cs) replays the clock step, checks that a 32.5989 ms peak remains visible, and verifies the warning and original observation after export and reopen. It also checks a different Wine adapter, outliers on separate lanes, and a real 250 ms frame. On retail, check the display, the manifest, and the raw series together. Keep frame, main-thread, and render-thread data available when GPU timing is unreliable.

In Intro 01 on the Ubuntu rig, the exported series contained one 137,438,953,472 ns reading and 186 sentinels. The reader showed the warning, and the overlay kept the frame peak at 33.1 ms, the main thread at 16.9 ms, and the render thread at 28.1 ms. The same package on Windows 11 showed a 12.7 ms peak among GPU readings received in the final five seconds. These are display checks on two recordings. They do not measure overhead.

## Check manual investigation controls

For [#101](https://github.com/SEARATS/sp-sounding/issues/101), run the following with the same package and test binaries. Check the [field and shortcut reference](guides/user-guide.md#name-a-recording-and-mark-phases) and [acceptance cases](design/investigation-tasks.md#139--task-221d--tabbed-navigation-and-investigation-controls).

```powershell
dotnet $tests --investigation
dotnet $tests --panel
dotnet $tests --views
dotnet $tests --mission
```

Expect separate name lifetimes, previews matching both output formats, shortening without metadata loss, skipped and failed writes, pinned End targets, and confirmed takeover. The panel fixture checks configured letters, conflicts, and independent disabling. The view fixture checks the four shared refreshes per second. The mission fixture keeps the raw reading when two briefings report the same paused time.

1. On each rig, verify real text entry and check that holding a shortcut, editing text, or switching focus cannot insert a second boundary. Disable detection, type an override, and inspect it in a saved recording. Enable detection again while idle. Use a 30-second checkpoint and verify the first attempt locks the previewed path.
2. While recording continuously, visit the editor, return without saving, and start a campaign mission. Compare the displayed title with its briefing. Prepare a nested phase and separate notes. Hide the panel, reopen it, and use the [transfer procedure](#check-window-close-transfer-and-recovery) to open the phase in Pop-Out and close it back in the game. Check the label, category, active stack, and both notes. Repeat transfers in freeze-on-hitch mode.
3. Arm a continuous recording, begin a phase with the panel closed, and load Intro 01. Pause after the clock advances. Return to the menu and load Intro 02 without stopping. Compare the second briefing with the first paused clock. When identical, expect **Waiting for clock** until fresh evidence or play. Check the new segment, unchanged phase, and resumed clock. Close the phase, stop, export, and compare the recording with the preview and transitions. Run strict validation and reopen the checkpoint.

## Check phase review

Use the [#102 cases](verification/recording-checks.md#investigation-phases-and-review) and [player steps](guides/user-guide.md#review-a-phase). Run the following with the Release test executable. Set `$final` to a published ZIP or directory and `$checkpoint` to a numbered checkpoint. Use the phase and bookmark IDs in that recording.

```powershell
dotnet $tests --phase-review
dotnet $tests --phase-statistics
dotnet $tests --phase-files
dotnet $tests --review $final P0001 exclusive 120 slowest
dotnet $tests --review $final P0001 M0003 jump next
dotnet $tests --review $checkpoint P0001
```

The offline test executable accepts an ordered list of actions after the path. Use `~P0001` to toggle a branch, a phase ID to select it, `inclusive`, `exclusive`, or `whole` for scope, and `30`, `60`, or `120` for the budget. Select a bookmark by ID before `jump`. Frame actions are `previous`, `next`, `slowest`, and `latest`. An unavailable action returns 2. These navigation arguments belong to the fixture. The [independent client](#build-and-test-the-independent-client) currently supports live observations and request recovery.

Compare the 120-second accounting fixture before export and after reopening. Check that Exclusive steps from frame 300 to 601 and back, that an empty scope clears frame details, and that unavailable bookmarks keep their explanations. After losing the entire raw window, preserve only exact full-scope ranks. Check model allocations and text formatting separately with 256 phases, depth eight, 512 bookmarks, and a full frame ring. Count shared updates over 100 simulated seconds with the overlay hidden and visible.

On both guests, use the same package in both recording modes. Begin a parent and child, watch the enabled overlay return to the parent, and end it. Check locked overlay hit testing. Review a selected branch in-game and in Pop-Out, hide and reopen it, and check the phase, scope, and frame through transfer. Compare the exported selection with offline review. Repeat the presenter checks with external ownership in the offline fixture.

## Check recording annotations

Use the Release test executable. Set `$final` to a final ZIP or directory with phase `P0001` and a retained retrospective bookmark `A0001` in that phase. See [player steps](guides/user-guide.md#annotate-a-recording), [schema 1.0](guides/integrators.md#recording-annotations), and [#103 cases](verification/recording-checks.md#investigation-phases-and-review).

```powershell
dotnet $tests --annotations
dotnet $tests --replay
dotnet $tests --validate $final --strict
dotnet $tests --review $final original P0001
dotnet $tests --review $final annotated P0001 A0001 jump
```

Compare the label, category, notes, and frame in each view. Check the ZIP hash before and after saving an edit. Extract a disposable copy beside it, vary the descriptive suffix, and verify that both use the same sibling file. Damage only that file on a disposable copy. Expect a warning and readable original measurements. Repeat with a conflicting GUID. Never inject faults into the only copy.

On both rigs, transfer a draft through Pop-Out and back. Export once, revise a field, and save again. Check all three Finish actions. For a fresh test recording, simulate an interrupted save with an existing `<capture_ref>.notes.tmp` in isolated storage. Expect a published recording, an unsaved draft, and a refused Save and Finish. Preserve the test file elsewhere, retry, and confirm only the later unsaved changes are discarded. Verify the [shared write budget](design/cli.md#31--exported-capability-reports-and-v1-io-acceptance) separately from frame pacing.

## Check the in-game views

Press **Ctrl+Shift+F9** to toggle the [panel](../src/Sounding/Views/Panel.xaml). In the Sounding configuration, set `[Controls] PanelFunctionKey` to a number from 1 to 12. If the arm key uses the same number, the panel uses F9, or F10 when arm uses F9. Sounding checks game focus and Keel’s report before handling a command.

1. Start at the main menu. Choose **Show overlay** to see Game FPS, the selected frame budget, and five-second median and peak times in milliseconds. Each graph uses the valid samples from the current segment in that window. Compare the nearest-rank median with the original samples, including those that share a pixel. FPS still uses one second. Cycle the budget between 60, 120, and 30 FPS. It changes the reference line only. Each timing graph scales to its own five-second peak with a minimum range of 33.33 ms. GPU observations use receipt time. The overlay shows **Bottleneck   Not implemented** until the diagnostic feature is available.
2. In a mission, choose **Arm**. Look for the recording indicator. Hide the panel and reopen it. Check that frame numbers advance on the same recording. **Mark** inserts a marker. **Freeze** starts a two-second tail, and **Stop now** goes directly to review. **Cancel recording** asks for confirmation before releasing the live recording.
3. Select **Slowest**, **Previous**, **Next**, or **Latest**. Check the aligned columns for frame number, segment, timing, workload, mission, most recent memory sample, and marker. The top section follows the latest intervals even when you select an earlier frame. Check the detected context or enter a short scenario description and choose **Export**. The [published folder](#reopen-a-capture-offline) must reopen with the frame selected at export.
4. For the [lifetime check](verification/planned-tests.md#open-cases-and-evidence), hold the writer in a separate test harness. Hide and reopen review during Writing. Verify the selection and the disabled release controls. Let the writer return. Check the selection again, choose **Finish**, and arm a new capture. Keep the previous window and handlers reachable while checking weak references to all five histories.
5. Look for the overlay and recording indicator along the right edge below the time controls. Use **Move displays** to drag their headers, then **Lock displays** for play. **Reset Sounding layout** should restore Sounding-owned positions, including hidden ones. Use the UI mod’s own layout controls for views it manages. The previous preview’s exact default coordinates move to the new positions. Other saved coordinates remain in effect. Click a header without moving, then drag it and close both the panel and overlay. Reopen them to check that the last drop position survived. Hide the overlay, reset, and show it again. With the native UI at 1920 × 1080, both compact displays should end 18 UI units from the right edge. Placement, input, and compatibility with other UI mods are tracked in [task #21](https://github.com/SEARATS/sp-sounding/issues/21).

**Finish** releases a successfully published frozen recording. An unsuccessful export leaves the recording available for retry. **Discard** always asks before release. From a closed panel, press **Ctrl+Shift+D**, decline, and verify the same capture. Compare the panel button’s prompt and confirm. Reopen any saved export and compare its bytes. During recording, try **Cancel recording**, decline, and confirm a fresh prompt. Neither Freeze nor Cancel has a default shortcut.

Run `dotnet run --project tests/Sounding.Tests -c Release -- --panel` for the [offline control checks](../tests/Sounding.Tests/PanelFixture.cs). They verify button names, shortcut edges, input ownership, visibility markers, frame navigation, export, and rejection of stale commands. Use a retail guest to check actual Noesis rendering and input.

On Windows 11 and Ubuntu 26.04.1 with GE-Proton11-16, the recording indicator stayed visible and frame counts increased with the panel hidden. With a test observer delaying the writer, reopening review preserved the selected frame during and after export. On both rigs, all five old histories became collectible with the window and handlers retained, and the panel reopened idle after loading the mission again.

### Check window close, transfer, and recovery

[Task 1.5b](https://github.com/SEARATS/sp-sounding/issues/21) covers the panel, overlay, and recording indicator. Repeat these checks for every independent view in [phase 4.3](implementation-plan.md#43--qualify-overhead-accuracy-and-every-v1-view). See the [test register](verification/planned-tests.md#open-cases-and-evidence) for coverage and follow-up checks.

Before a retail run, record the DLL and game scripts hashes, game and loader versions, UI mod versions and settings, desktop session, renderer, GPU and driver, VM sharing, and Proton build. Record the primary display, both work areas in desktop coordinates, scaling, and the game’s resolution and UI scale. Compare an ordinary game window with and without Sounding on that configuration.

**Protect the player’s settings.** Steam Cloud includes the game’s `StreamingAssets/user/AlternativeGameInterface/AlternativeGameInterface.cfg`. Restoring local files after quit can leave test settings in the cloud. Before changing them, establish an isolated test profile or agree how to suspend sync, preserve both copies, and restore the original sync state. Stop on a Steam conflict and check the file names and hashes before selecting any version.

| Configuration | What to exercise |
|---|---|
| Native | Move, cancel a drag, lock, close, reopen, reset, and restart. Test the right-edge defaults and small viewports. |
| Alternative Game Interface | Add `SoundingPanel`, `SoundingOverlay`, and `SoundingIndicator` to Remembered Windows. Check snapping, desktop switches, and recall. Check the gear and X independently. |
| R.A.T.S. Pop-Out Windows | Verify an actual transfer command in the title menu of an eligible game window and each Sounding view. An appearance menu alone fails this check. |
| Both | Give each view one placement owner. Check that the gear, transfer menu, drag handle, and X have separate hit areas. Repeat with 110% UI scale and a saved native layout. |

1. Start with a single display. In a mission, arm, show the overlay, and choose **Move displays**. Click each title-bar X with the pointer. Confirm only the target closes, the capture ID stays fixed, and frames keep arriving. Reopen via **Ctrl+Shift+F9**, **Show overlay**, or **Show indicator**. Dismiss the indicator, hide and reopen the panel, and verify the indicator stays hidden as recording continues. Choose **Show indicator**, dismiss it again, and start a new recording. Its indicator must appear automatically. **Lock displays** must return the compact views to click-through operation. Verify an underlying game control responds once. Repeat while Keel owns input and while the game is unfocused.
2. Freeze, select a frame other than the latest, close and reopen, and resize from 1920 × 1080 to 1600 × 900 and back. Repeat during export. Check the selected frame, recording ID, and single command response. Check a canceled drag, a completed drag, hidden-view reset, restart, and the next mission against the settings for each owner.
3. Use two extended displays. A temporary virtual display qualifies for this scenario when the OS and Pop-Out enumerate distinct rectangles and the second output can be inspected. On GNOME Wayland, compare `gdctl show` and `xrandr --listactivemonitors` before, during, and after a local Mutter virtual-monitor session. On Windows, enumerate active screens from the signed-in session. In both cases confirm Pop-Out’s monitor log and record the actual destination. Repeat on physical displays for hardware-specific claims.
4. Move an ordinary game window out and back. Repeat for each Sounding view using the mod’s title controls. Inspect the second output for a live graph, current values, pointer input, and the return command. Close from both hosts. There must be exactly one host entry while open and zero after closing. Reopen and check that a sibling stayed put.
5. With review on the second screen, disconnect that screen. Verify recovery on the game display with the same capture and selection. Exercise the next command, check pointer release, and reattach. Repeat during recording and after a failed transfer. Verify a subsequent restart with just one monitor.
6. Leave the mission with the panel and overlay open and a non-default frame selected. Sounding hides the two views when the mission host goes away. Check that the confirmation dialog stays clear, return to the main menu, and load the second mission. Reopen the panel and verify the same recording and selected frame. Repeat with a floating window, including game shutdown. Check for stale windows, duplicate handlers, broken input, missing menus, native crashes, and new errors in the player, Keel, and BepInEx logs. Record game starts and any blocked cases. Verify original file hashes, cloud state, and display topology after the run.

**Reproduce the Ubuntu test.** In the guest’s Wayland session, start a local Mutter ScreenCast session with `RecordVirtual` and attach a PipeWire consumer. The tested client accepted variable frame rate with a 60 Hz maximum. Keep the stream open through game launch. Confirm a second 1280 × 720 work area at (1920, 0) beside the 1920 × 1080 primary. Inspect the second stream directly. End the client to remove just that display. Compare monitor lists again and confirm the original desktop returns. Reattach before repeating during recording.

**What to check after a transfer.** Follow each item by identity in both host lists. The game and floating controls have separate lifetimes. A single transfer keeps the host item, and closing or recovering it retires that item. Use the exact in-game names in AGI. Pop-Out packs the floating visuals into a texture. Its internal coordinates must never overwrite an AGI desktop. Test this by dragging a managed view, transferring it, and comparing the saved layout after recovery. Leave the `FloatingProfiler` visuals out of remembered-window patterns.

**Focus after disconnect.** On Ubuntu, the game can leave its own *Unity Secondary Display* map in front of *Sea Power* on the primary monitor. Check the active window and use **Alt+Tab** to return to **Sea Power**. Verify the selected frame before sending another command. Sounding does not force the game to the foreground.

Keep logs, screen captures of both outputs, and the exact run plan under `artifacts/`. Label pointer clicks and injected button events separately. A virtual display run establishes functional behavior only. Use the [performance protocol](#test-for-performance-regressions) for pacing claims.

### Tested window configurations

The [1.5b checks](https://github.com/SEARATS/sp-sounding/issues/21) used Sea Power 0.9.3-261116, Keel 0.9.0, and Intro 01 Red Sea Breakout on Windows 11 Pro 26300 and Ubuntu 26.04.1 with GE-Proton11-16. Each guest ran at 100% UI scale with the native interface, Alternative Game Interface 2.10.0 alone, and Pop-Out Windows 2.1.0 alone. Both mods ran together at 110%. The game resolution changed from 1920 × 1080 to 1600 × 900 and back. Both guests also ran a control with the two UI mods and no profiler.

| Check | Observed result |
|---|---|
| Native | Each X hid one view. The locked overlay passed a click to Formation Manager. Reset restored the right edge even when the overlay was hidden. |
| Alternative Game Interface | The settings gear and X acted independently. The remembered overlay snapped to the edge and kept its position through the desktop round trip and hidden reset. |
| Pop-Out Windows | The panel and overlay moved out and back with the same host identities and selected frame. The combined run also moved and returned the recording indicator. |
| Both | AGI remembered the overlay, and Pop-Out managed the panel and indicator. The overlay kept its dragged in-game coordinates. A second mission reopened frame 767 on Windows and 42 on Ubuntu. Both exported selections reopened offline. |
| Two displays | On Ubuntu, disconnecting a virtual second monitor returned review at frame 43. A second disconnect returned all three views during the recording tail. Windows used a single desktop monitor. Physical monitor loss and Windows multi-monitor behavior remain unverified. |

## Check the capture view model

Run `dotnet run --project tests/Sounding.Tests -c Release -- --views`. The [offline fixture](../tests/Sounding.Tests/CaptureViewsFixture.cs) drives the [shared view model](../src/Sounding/CaptureViews.cs) with a fake clock. It checks the content shared by the overlay, recording indicator, and review panel for [task 1.5a](https://github.com/SEARATS/sp-sounding/issues/20).

- Expect four shared updates in the first second. A 60 ms hitch between updates must survive in the same graph column as a later fast frame. The first 250 ms contain 20 valid intervals, giving 80 FPS.
- Hide both views during the tail. Sampling and the recording indicator must continue. Switching to fallback clears the old trace. A new 20 ms interval gives 50 FPS. After Stop, advancing the wall clock leaves the retained display fixed at the cutoff.
- With a 1,001 Hz clock, refreshes must be at least 251 ticks apart. The warmed loop expects 39 updates from 10,000 polls and zero managed bytes. Hidden idle views make no clock reads.
- Select frame 2 and close and reopen the review model while a queued export holds the recording. The exported selection must match. Finish and re-arm with the model still reachable. The previous frame, memory, trend, marker, and GPU buffers must all become collectible.

For a controlled allocation comparison, also run `dotnet run --project tests/Sounding.Tests -c Release -e DOTNET_TieredCompilation=0 -- --views` on both revisions. Record both results. During [#116](https://github.com/SEARATS/sp-sounding/issues/116), some standalone runs on Windows .NET 10.0.13 counted 6,192 bytes on both 0.3.10.1 and 0.3.11.1 with the default runtime settings. All 12 paired runs with tiering disabled counted zero bytes and 39 updates per build. A separate fixture copy that kept one new 1,024-byte array alive inside the loop correctly failed at 1,048 bytes. This comparison covers the offline view model. Rendering cost and game pacing require retail measurements.

## Check the method catalog

Run the [3.1a catalog](../tests/Sounding.Tests/CatalogFixture.cs), [3.1b ownership](../tests/Sounding.Tests/OwnershipFixture.cs), [3.1c revision](../tests/Sounding.Tests/RevisionFixture.cs), and counted startup checks without a game installation.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --catalog
```

Expect one dual entry with three sources of alias evidence, an Anchor Chain entry without a component, four callbacks, two generated steps, and one patch body with two possible targets. The fixture gives two modules token `06000001` and expects both bodies. It also checks an open generic, missing patch metadata, a capped assembly stream, and zero additional scans during 10,000 idle and 1,000 armed frames.

For ownership, check that two aliases corroborate one local patch helper. Two conflicting claims must leave the shared helper unresolved. A foreign module with only a matching Harmony ID stays unknown. The fixture models prepared images with two emitted assemblies and a synthetic public `SourceOf` response. Both images advertise the same GUID, version, source leaf, and callback token. Only the registered image supports an assembly inference. Reverse discovery order, drop the optional APIs, and interrupt metadata discovery. None may manufacture a unique owner.

For revisions, keep one call open across the second patch claim. Expect two calls totaling 11 ticks under the first owner and one target. Later calls must show shared ownership, both targets, and 3 and 5 ticks in separate revisions. Check coverage 1, 2, 2, and 3 as the selection expands, reverses, and clears. Compare live, frozen, directory, and ZIP results. Refresh checksums after changing the first span to a later or missing revision. Both changes must fail reopening.

On a test rig, enable the same package with a known BepInEx component and an Anchor Chain fixture that applies one prefix to two distinct methods. At the main menu, compare the running entries in Keel's report with the `Sounding startup discovery complete` log. Inspect the plugin's internal `Methods` snapshot with a test observer. Compare each loaded method's module MVID and definition token with the stored key. Verify both targets on the same body, and check the generated steps separately from the methods that start them. Save the logs locally. For 3.1c, register one helper under a single plugin before discovery. After startup, add a second plugin claim on another target in the same image. Invoke `RescanMethods` once from the main-thread observer. Compare both snapshots and synthetic observations. The first retains one owner and target. The second must list both targets and preserve uncertainty. No timing probe is required.

Check the observer's instance against the Anchor Chain library declaration even if both GUID queries return false. Verify the patch-only entry's exact type and both targets. Compare starter MVIDs across guests even when versions match. Inspect `Ownership.Basis`, `Owner`, and `Candidates` on each body. Keep the report's loader timings separate from the catalog's unavailable startup duration. [Public evidence and limits](design/performance-analyzer-design.md#keel-interoperability)

## Check probe coexistence

Run the [3.2a fixture](../tests/Sounding.Tests/ProbeFixture.cs) without game assemblies.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --probes
```

The [offline dispatcher](../tests/Sounding.Tests/ProbeDispatch.cs) calls the production prefix and finalizer. It models a partial registry write, a failed detach, and a repeated finalizer. Expect one completion per wrapper, the same exception object, and no extra calls after cutoff. A failed detach must stay in Closing until retry. Check cancellation, aborted setup, natural tail expiry, Stop during Tail, unload, and re-arm. Count managed bytes for 10,000 warmed callback pairs separately from setup.

For the player check, install a separate test mod with a non-inlined method, a known exception instance, and two peer Harmony owners. Give the peers different priorities. Trace their prefixes, original, postfixes, and finalizer. Change a result and skip an original on separate inputs. Compare the trace, result, original count, and exception reference before, during, and after a capture. Use a main-thread observer to call the session's internal `StartProbed` with a `MethodInfo[]` and a null calibration override. Include a duplicate and a method that cannot be instrumented. Inspect `Installed` and `Failed`. Verify one prefix and finalizer per successful body under `dev.sewerlabs.sounding.probes` and none after detach. Require both peers to survive. Re-arm in the same process and invoke the target once.

Calibration uses 256 warmup calls and five batches of 2,048 calls to the same empty body on each side of installation. Divide median empty span ticks by 2,048 for the observed floor. Divide the difference between median instrumented and bare wall ticks by 2,048 for incremental cost. Convert with the stopwatch frequency. Keep raw durations. Count completions at or below the floor separately. An optional final manifest records calibration. The fixture does not enable detail presets or establish frame pacing.

## Check per-thread timing

Run the [3.2b fixture](../tests/Sounding.Tests/TimingFixture.cs) with the same offline command.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- --probes
```

The fixture drives the production callbacks and heartbeat with a 1,000 Hz clock. An outer call runs from tick 100 through the start of tick 108. An unmeasured intermediary invokes a measured child from 102 to 105. Expect 8 ms inclusive and 5 ms observed self for the parent. A rescan changes the child's ownership evidence while the parent keeps its original binding.

| Half-open frame | Parent inclusive / self | Child inclusive / self | Entries | Whole calls |
|---|---:|---:|---:|---:|
| [100, 104) | 4 / 2 ms | 2 / 2 ms | 2 | 0 |
| [104, 108) | 4 / 3 ms | 1 / 1 ms | 0 | 0 |

Check all 45 subwindows, including empty ones. Repeated or overlapping slices count once. Removing a parent must leave an ancestry gap. Removing a child must make the parent's self duration unavailable. Expect recursive self times of 1, 4, and 3 ms plus a 2 ms sibling. Two exceptional exits preserve the original exception. A subsequent zero-tick call starts a new root. Require 8 ms on each of three simultaneous threads, with one main-thread entry and two entries per worker.

Check the warmed callback allocation separately from arming and reducing the retained entries. These are in-memory results from simulated dispatch. [3.4e](https://github.com/SEARATS/sp-sounding/issues/185) owns final invocation exports and compatibility.

## Check detail limits and late exits

The same `--probes` command runs the [3.2c fixture](../tests/Sounding.Tests/DetailFixture.cs). Fill all 262,144 slots from one lane. Recycle a parent while its child remains, then collide with a still-open call. Expect four overwrites, one rejected reservation, one suppressed descendant, and a valid next root. All retained inclusive durations should survive. The pinned parent's self time must be unavailable. Measure callback allocations and the full-pool reduction cost separately.

Nest 66 calls and admit 32 workers after claiming the main lane. Expect 64 recorded levels, 32 occupied lanes, a depth drop, a suppressed descendant, and a thread drop. Check the next root and the missing self duration. During concurrent wrap, count every attempted call as retained, overwritten, or dropped, and reject torn reads.

Keep two nested calls open through Stop. Save the frozen recording, release the inner call, and compare the records and freshly serialized final tables byte for byte. Finish, re-arm, and throw from the outer call while the reused lane holds a new root. Expect the original exception, two truncated old calls, and two complete new ones with 5 and 3 ms self. Pause a finalizer in the clock across re-arm. Separately hold a publication across Stop and require Closing until it returns.

On each retail rig, use the same package and internal plan with non-inlined fixture methods. At the main menu, check Harmony detours, pool wrap, depth, thread exhaustion, both late exits, and cleanup. Keep peer registrations intact and verify the original thrown object at the worker. Record the platform, build, hashes, call and loss counts, and surviving samples for [#52](design/later-milestones.md#166--task-34c--io-qualification-at-maximum-instrumentation). This check does not measure maximum-instrumentation writes or frame pacing.

## Check broad discovery

Run the offline [3.3a fixture](../tests/Sounding.Tests/BroadDiscoveryFixture.cs) from a Release build.

```powershell
dotnet run --project tests/Sounding.Tests -c Release --no-build -- --broad-discovery
```

Expect identical one-per-mod rounds across 100 shuffled catalogs and budgets of 0, 2, 6, and 256. At the cap, the fixture presents 257 eligible bodies. It attempts 256 installations, records one budget exclusion and one install failure, retains two observed bodies including a truncated entry, and reports 253 installed bodies with zero observed calls. Verify that mods with zero eligible bodies remain present, a later catalog revision leaves the arm-time report intact, an empty pass skips calibration, and cancellation and re-arm release all hooks.

The development option is `[Recording] BroadDiscovery = true` in `BepInEx/config/dev.sewerlabs.sounding.cfg`. Restart, then use manual Arm from the panel or shortcut. After Stop or a completed Freeze, look for `Sounding broad discovery` in `BepInEx/LogOutput.log`. Rows include mods with no probes and label an incomplete catalog's eligible counts as lower bounds. The setting defaults to false. External Control continues to use its existing recording options. Coverage is in memory and the log for 3.3a. Retail costs, per-window ranking, and export coverage have separate acceptance tasks.

## Check a focused next-run preset

Run the [offline fixture](../tests/Sounding.Tests/BroadDiscoveryFixture.cs) from a Release build.

```powershell
dotnet run --project tests/Sounding.Tests -c Release --no-build -- --focused-preset
```

With the game closed, use `[Recording]` in `BepInEx/config/dev.sewerlabs.sounding.cfg`.

1. Set `FocusedAction = List` and `FocusedModGuid` to the mod's GUID. Launch and read the `Focused candidate` rows in `BepInEx/LogOutput.log`.
2. Exit. Set `FocusedAction = Save`, set `FocusedModule` to the effective MVID from the log, and set `FocusedTokens` to the selected eight-digit hexadecimal tokens separated by commas. Choose up to 256 distinct methods from that module. Launch and check for `Focused next-run preset saved`. The validated file is `BepInEx/config/dev.sewerlabs.sounding.focused.json`.
3. Exit. Set `FocusedAction = Use` and `BroadDiscovery = false`, then start a fresh process. Compare the `Focused matched`, `Focused stale`, and `Focused preview` messages. On a changed binary, `Focused current candidate` can show a method with the same description and a different effective key. To select it, save a new preset using its current MVID and token. Unmatched keys install no probes. A capture with zero matches still records baseline measurements and an empty focused subset.
4. Arm manually, Stop, and Export. Inspect `manifest.json` in the ZIP or directory, and in any completed checkpoints. The `focused_selection` object distinguishes `requested_tokens`, `installed_tokens`, and `failed_tokens` under the saved `module_mvid`. Requested keys absent from both attempt arrays were stale at Arm. An installed method may have zero calls. Each manifest keeps the original attempted set and catalog revision through a rescan. Reopen focused captures with Sounding 0.3.9.1 or newer.

Set `FocusedAction = Off` to return to ordinary manual recording. External Start continues to select baseline measurements. [Selection rules](design/performance-analyzer-design.md#finding-a-suspect-within-the-256-probe-budget) · [Manifest contract](design/storage.md#96--shared-checkpoint-and-final-export-manifest)

## Check whole-mod batches

```powershell
dotnet run --project tests/Sounding.Tests -c Release --no-build -- --whole-mod-batches
```

The fixture compares both halves of a 300-method catalog across 100 shuffles, including two effective modules, one failed install per batch, and independent checkpoint and final frame counts.

1. Use the same binary, mod GUID, and discovery environment for every batch. With the player closed, set `FocusedAction = SaveBatch`, `FocusedModGuid` to the mod's GUID, and `FocusedBatch = 1`. Leave `BroadDiscovery = false` and keep External Control off for this check. Launch and check the batch number, eligible count, and ordered keys in the focused preview. Sounding writes the selected batch to the same preset file used by explicit focused selection.
2. Exit, set `FocusedAction = Use`, and restart. Check that the saved keys still match. Arm manually, run the workload, Stop, and Export. Preserve the preset and final for comparison.
3. Repeat for `FocusedBatch = 2` if the mod has more than 256 eligible methods. For the 300-method witness, compare the two ordered key lists against the eligible catalog, including all 256 and 44 keys and no overlap. Repeating SaveBatch on the same catalog must yield the same keys in the same order. A catalog marked limited gives a lower bound on eligibility.
4. Strictly validate each final with the packaged CLI. Compare the requested effective keys against the installed and failed subsets in each manifest, and check that each capture reports its own frame total. Count observed and zero-call probes separately when collecting batch evidence for [#52](https://github.com/SEARATS/sp-sounding/issues/52).

If any keys go stale, recreate the complete series from the same updated catalog before comparing runs. Reopen whole-mod batch recordings with Sounding 0.3.10.1 or newer. [Manifest contract](design/storage.md#96--shared-checkpoint-and-final-export-manifest)

## Check Keel startup and teardown

**Local installation.** With Sea Power closed, copy `dist/Sounding/` into `<GameDir>/Sea Power_Data/StreamingAssets/`, so `Sounding.dll`, `Controls.dll`, and `_info.ini` sit together under `StreamingAssets/Sounding/`. Enable Keel and Sounding in Mod Manager, then restart through Steam. Read the current `BepInEx/LogOutput.log` after each start. Check `BepInEx/Keel-log.txt` for the final cleanup message if BepInEx stops logging during shutdown.

1. **Keel with `GetUiState`.** Look for `Sounding controls initialized`, followed by `Sounding startup discovery complete` after Keel finishes starting its plugins. Open the Keel report with **Ctrl+Shift+K**, then press **Ctrl+Shift+F8**. Sounding should log that it ignored the shortcut. Close the report, then press **Ctrl+Shift+F8** to arm. Press it again to check that sampling continues. Open the panel, choose **Cancel recording**, and confirm.
2. **Cleanup.** Arm again and exit the game. Expect one `Sounding startup controls released` entry. For a live unload check, switch Sounding off in Mod Manager while armed and choose **Accept → Reload**. Expect one release entry and a Keel turn-off entry with zero patches removed. Press the shortcut again and verify that Sounding emits no new arm entry.
3. **Omission.** Start a fresh game with the Sounding folder removed. Verify that the current Keel report has no running Sounding entry and the log has no Sounding activity. Keel can still list Sounding as removed in its change history. Put back any test rig files you replaced.

**Historical M1 fallback only.** To reproduce the original `0.1.0` check, use a compatible older loader without `GetUiState` in a test rig and back up the installed loader first. Wait for the main menu, close any open report, and press **Ctrl+Shift+F8**. Discovery should run on this first successful manual arm. Pressing the shortcut on a submenu before arming should be rejected.

Change `[Controls] ArmFunctionKey` in `BepInEx/config/dev.sewerlabs.sounding.cfg` to choose a function key from `1` to `12`. The shortcut uses Ctrl+Shift with that key. Arming starts the [frame heartbeat](#check-the-frame-heartbeat-and-controls). The [panel shortcut](#check-the-in-game-views) uses a separate key. [Task 1.1b](https://github.com/SEARATS/sp-sounding/issues/5) · [Same-binary qualification in task 1.1c](https://github.com/SEARATS/sp-sounding/issues/6)

**Current startup ([#90](https://github.com/SEARATS/sp-sounding/issues/90)).** Install and enable Keel 0.9.0 or newer. If Sounding reports `Sounding inactive`, check Keel’s version, `GetUiState()`, and the public `StartupComplete` and `ReportOpen` flags. Correct the installation and restart. A missing loader can also prevent Sounding from running at all. Check Keel’s startup report and the BepInEx log in that case. The offline fixtures cover unsupported loaders, pending startup, a compatible later API, repeated teardown, and failure during capture. The offline reader requires no game installation. [Full acceptance](design/recording-tasks.md#120--versioning-requirements-for-the-keel-prerequisite)

## Smoke-test one package on both rigs

1. Build and stage the package once from a clean checkout. Run the offline fixture and record the source revision and `Sounding.dll` SHA-256.
2. With each game closed, copy the contents of the same staged folder into `Sea Power_Data/StreamingAssets/Sounding/` on both rigs. Check the deployed DLL hash with `Get-FileHash -Algorithm SHA256` on Windows and `sha256sum` on Ubuntu. Enable Keel and Sounding, then start Sea Power through Steam in one rig at a time. If a rig sets the load order directly, keep `NumberOfModFiles` equal to the number of mod entries. Record any diagnostic plugins loaded alongside Sounding.
3. At the main menu, confirm the fresh `BepInEx/Keel-report.txt` lists Sounding as a running BepInEx plugin. Press **Ctrl+Shift+K** and verify that the visible version and text report both show all four components from the package check. In `BepInEx/LogOutput.log`, expect `Sounding controls initialized` during startup and `Sounding startup discovery complete` after Keel’s `Started` line. Save the relevant report and log entries for each rig.
4. Quit the game, confirm that the deployed DLL hash still matches the build, and restore any rig files or settings you replaced. Record the game build and scripts hash, Keel and BepInEx versions, host and guest OS, player architecture, and Proton version where applicable.

This scenario qualifies loading and startup on the tested configurations. Later phases qualify the profiler features. [Task 1.1c](https://github.com/SEARATS/sp-sounding/issues/6) · [R.A.T.S. Test Rig guide](https://github.com/SEARATS/sp-testrig/blob/main/docs/agent-testing.md)

## Verify the planned recorder

Use the [task register](verification/planned-tests.md), [unattended scenarios](design/qualification.md), and [write limits](design/cli.md#31--exported-capability-reports-and-v1-io-acceptance). Check disabled and enabled configurations separately, including the actual Steam library used under Proton. Measure aggregate writes across the plugin and tools throughout publication. Record peak rolling windows, sustained rates, writer delays, and reads independently of frame pacing. Repeat the [four UI configurations](design/later-milestones.md#161--keel-as-the-only-required-mod-dependency) in 3.3.1c and for every shipped view in 4.3b.

## Test for performance regressions

Offline allocation checks run a blocking collection before taking the starting thread allocation count. This lets a background collection from large buffer setup finish before the sample window. Keep this step in the test assembly. The measured loops still require exactly zero managed bytes. Measure setup costs separately, including buffer allocation per arm. [Allocation check](../tests/Sounding.Tests/AllocationCheck.cs)

Choose the check that exposes the cost of the change. For work performed on a frame, input edge, probe call, or UI refresh, drive a known number of events and count the operations they cause. For a timing claim about a single callback, warm the code, alternate baseline and candidate batches, and measure an empty-call control. Keep measurement code in the test fixture. Record the runtime, units, workload size, and what the measurement covers.

**Startup work.** The normal offline command above exercises the plugin entry point with counted substitutes. After discovery, 10,000 frames with no shortcut must produce zero assembly searches, Keel snapshots, or focus queries. Waiting for startup uses the 250 ms poll interval. An unsupported loader produces one diagnostic per enable. Another 10,000 idle frames and subsequent shortcut presses must cause no new lookup or activation. Holding a supported shortcut consumes one input edge. Use the retail shortcut procedure above to verify actual input and loader behavior. [Offline fixture](../tests/Sounding.Tests/StartupPerformanceFixture.cs) · [Measured phase 1.1 costs](design/architecture-overview.md#cost-of-leaving-sounding-installed)

**As capture features land**, use a fake clock and counted providers first, then exercise the installed hooks on the rigs. Keep the same game process for the entire cleanup and re-arm sequence.

| Scenario | Observable result |
|---|---|
| Idle → Arm → Tail (1.2–1.3) | Drive frames in Idle and see zero capture samples. Arm once and count one heartbeat per active frame. Freeze and keep driving frames through the tail. Verify that samples continue up to the cutoff and counts stay fixed afterward. Stop during the tail and check the immediate cutoff separately. |
| Frozen, cancel, failed arm, and unload (1.2–1.3) | Continue driving frames after each exit. Counts for capture samples and provider reads stay fixed. Inspect capture-owned hooks, recorders, and subscriptions for cleanup. Frozen data remains reviewable, session controls still respond until unload, and other mods retain their hooks. |
| Finish or Discard → re-arm (1.2–1.3, then 3.2) | Release the frozen capture and arm again in the same process. Require a fresh generation, one heartbeat per frame, and, once detail exists, one probe entry per fixture invocation. A late exit from the retired generation leaves both captures’ counts intact. |
| Hidden UI and headless recording (1.5–2.3) | Hide the panel and overlay. Their content refreshes stop while frame sampling continues. Exercise visible views against the shared four-refreshes-per-second budget. Run the headless commands with the game unfocused. Delay a checkpoint writer and verify that sampling advances and skipped checkpoints are counted. |

**For game pacing**, compare the baseline and candidate revisions in the same mode. To measure Sounding’s own overhead, compare absent and installed-idle first, then add global capture, detail, and overlay visibility as they become available. Use fresh, warmed processes and alternate the order across at least three matched pairs per environment. Fix the game build, other mods, mission or save, camera route, simulation speed, graphics settings, frame cap, and observer. Record the renderer, driver, and VM GPU sharing.

Collect frame intervals with PresentMon on Windows and a qualified per-frame observer on Proton. Report each run’s p95 and p99 in milliseconds, hitch count and threshold, paired deltas, and the spread across pairs. Treat a change within the run-to-run spread as inconclusive. FPS claims need frame intervals, and input-to-display latency claims also need an observed input and its corresponding presentation. Task 4.3a defines the 120-second uncapped, CPU-limited workload and the proposed global and detail budgets. Keep raw traces in `artifacts/`, and put reproduction steps and the result in the task PR. [Comparison and acceptance](design/performance-analyzer-design.md#comparison-and-acceptance) · [Implementation plan](implementation-plan.md#43--qualify-overhead-accuracy-and-every-v1-view)
