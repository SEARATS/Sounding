# Sounding user guide

**Current development build.** [Milestone 1](../verification/milestone-1.md) supports the panel, overlay, bounded recording, bookmarks, export, and offline reopening on the tested configurations. **Planned for v1** sections describe later builds. Check your build sheet before using them.

[First recording](quick-start.md) · [Preview testers](preview.md) · [Investigation](#investigate-a-slow-frame) · [Command reference](#cli-reference) · [Troubleshooting](#troubleshooting)

## Set up and find the controls

With the game closed, copy the complete [development folder](../building.md#build-stage-and-test) to `Sea Power_Data/StreamingAssets/Sounding/` under the game installation. Keep `Sounding.dll`, `Controls.dll`, `_info.ini`, `LICENSE.txt`, and the two tools under `CLI/` together. Enable Keel and Sounding in the mod manager, restart, and check **Ctrl+Shift+K** for one running Sounding plugin, one Controls & Settings image, and the expected versions. Keel 0.9.0 or newer is the sole separately required mod. Alternative Game Interface and Sea Power Pop-Out are optional. Check your setup against the [tested configurations](../building.md#tested-window-configurations). Public distribution remains planned.

Open the panel with **Ctrl+Shift+F9** while the game has focus and Keel’s report is closed. Show the overlay for graphs. **Move displays** exposes handles and title bars. Lock them again for click-through during play. Drag each view separately. Use a single placement owner per window. Resetting Sounding’s layout leaves positions managed by another mod alone. When available, Pop-Out supplies the title command to transfer a window and bring it back.

Closing the panel or overlay leaves sampling alone. Closing the recording indicator hides it for this capture. Choose **Show indicator** to restore it. Return to the mission and reopen the panel after leaving a mission screen.

### Choose a recording mode

While idle, click **Freeze on hitch** to switch to **Continuous**. Click again to switch back. The selection applies to **Arm** and **Ctrl+Shift+F8**. You can change it again after releasing the capture. A new game session starts in **Freeze on hitch**.

- **Freeze on hitch** keeps two seconds of follow-up after the first frame lasting at least 50 ms.
- **Continuous** marks those frames and keeps recording. Use **Freeze** for two more seconds or **Stop now** to end immediately. Export before releasing a recording you want to keep. Periodic summaries are optional.

The panel shows the best available game context beside the recording number. Use a short, nonpersonal scenario override for checkpoints and final export if needed. To disable automatic detection, set `DetectScenario = false` under `[Recording]` in Sounding’s configuration before launching.

### Name a recording and mark phases

Open the panel with **Ctrl+Shift+F9**. On **Capture**, leave either name blank to use its generated reference. A session name lasts through successive captures. A capture name lasts for one recording. Each accepts up to 64 characters. Avoid paths, personal details, and line breaks. Review the text before sharing. The input check can miss a path enclosed in backticks. After Arm, check the destination preview. Hover to see the full path, any checkpoint folder, and whether Sounding shortened the names to fit. The full descriptions stay in the recording.

The first checkpoint or export attempt locks both names and the destination, even if the write fails. A skipped checkpoint leaves them editable. Correct any invalid field before the next checkpoint. Without an attempt, you can still rename a frozen capture before exporting. Finish keeps the session name and clears the capture name.

**Auto scenario** changes the saved detection preference while idle. With detection on, compare the starting and current contexts. A scenario override of up to 128 characters leaves the original context and subsequent changes intact. Clear it to use detection again. **Waiting for clock** means the briefing still reports the previous mission’s paused time.

On **Phases**, prepare a label, a category, and an opening note. Select **Begin phase** or press **Ctrl+Shift+B**. The shortcut can generate a label when the field is blank. Begin clears the label and opening note and keeps the category. **Add bookmark** or **Ctrl+Shift+M** records a point using the prepared fields. Type a separate closing note and press **Ctrl+Shift+E** to end the innermost phase. The stack shows the active path, elapsed time, depth, and remaining phase count. One recording allows 256 phases with up to eight open at once.

Shortcuts also work with the panel closed. Release the keys before another command. Leave the text field first. To change either phase shortcut, edit its letter under `[Controls]` in `BepInEx/config/dev.sewerlabs.sounding.cfg` before launch. Use distinct letters A–Z except M, S, and D. Set either value to `None` to disable just that shortcut.

```ini
[Controls]
BeginPhaseKey = B
EndPhaseKey = E
```

If you use Pop-Out, return the panel to the main screen before pausing. In one Proton campaign test, the panel was invisible after resuming with it still popped out. It reappeared in the next mission. [Recovery check](../verification/planned-tests.md#open-cases-and-evidence)

During External Control you can inspect the recording and change tabs. To take over the current recording, select **Take Manual Control**, check the reference, and confirm. Active phases stay open.

### Review a phase

Open **Phases** and choose **Review phases**. Stopping a recording opens this view on the Phases tab. Choose **Phase controls** to return to your prepared text. **Show active phase** adds the innermost ID, name, elapsed time, and depth to the timing overlay. Turn on **Show overlay** to see it. The phase line starts off and disappears after the last phase ends.

1. Use **+** and **−** to open and close branches. **Earlier** and **Later** page through the visible rows. Select the row itself to see the full label, category, notes, and duration. IDs distinguish phases with the same name. Collapsing a branch leaves the selection alone.
2. **Inclusive** counts the phase and its children. Press it to switch to **Exclusive**, which skips the children. **Whole capture** clears the restriction. **Budget** cycles through 60, 120, and 30 FPS without changing the measurements.
3. Browse the bookmarks and choose **Go to frame**, or switch to **Capture**. **Previous**, **Next**, **Slowest**, and **Latest** stay inside the selected scope. Slowest picks the earliest tie among retained frames. A bookmark can outlive its frame. An out-of-scope bookmark becomes accessible in Whole capture if its frame still exists.
4. Read the completion state, measurement gaps, and retained counts separately. A completed phase can have gaps or lose raw frames. The maximum covers all measured frames. Percentiles say whether they cover the full scope or only the listed retained samples. A missing memory counter differs from a measured zero.

The selection survives hiding, reopening, and transfer to Pop-Out. You can inspect an externally owned capture without taking over. The live overlay continues to show current game timing. For files on disk, use the [offline review fixture](../building.md#check-phase-review). A checkpoint can show statistics without individual frames.

### Recording numbers in the development build

The panel starts at **Unassigned**. Your first recording gets a short reference such as `S0042-C0001`. The next recording in that session gets `S0042-C0002`, even if you canceled the first. Gaps are normal. Current exports use the short reference in the folder name and keep the full identifiers in the manifest.

**Temporary** means Sounding could not safely reserve a session number. You can keep recording. The `TMP-` reference lasts until Sounding restarts. Check the panel for details, make sure only one instance is recording, and check free space and write access. Preserve [the state files and recordings](../building.md#check-session-and-capture-identities) before attempting repairs.

### Periodic checkpoints

From build `0.2.8.1`, you can save summaries during either recording mode. Close Sea Power and edit the existing `[Recording]` section of `BepInEx/config/dev.sewerlabs.sounding.cfg` before the next launch.

```ini
[Recording]
CheckpointInterval = 30
CheckpointLimit = 2
```

This example saves up to two checkpoints at 30-second intervals. Use whole seconds of at least 30. Leave the limit blank for 30 successful saves, or choose 1 through 480. Leave both blank to disable checkpoints, the default. Invalid combinations prevent manual arming. External starts have [separate settings](integrators.md#controlled-command-verification).

If Arm warns that saving may be impossible, you can still record manually. Check folder permissions and free space before relying on a save. Start and Run refuse a known storage failure before recording. If you lose access during recording, Sounding keeps sampling.

The padlock appears at the first checkpoint attempt or final export. It stays locked if a write fails. Check the saved, skipped, and failed counts. A busy writer skips a deadline. If saving fails, restore access to the same folder before a later deadline. Recording continues at the limit.

Find the numbered folders under `BepInEx/Sounding/Captures/` beside the final recording. Each checkpoint summarizes the recording so far. Keep the latest complete one and avoid adding their totals together. Cancel and Discard leave completed checkpoints in place. **Export** the frozen recording for individual frame details. Keep the [final ZIP](../building.md#check-compressed-recordings) intact. If you extract it, keep the whole named folder together, including the checksums. Use the [offline check](../building.md#validate-a-final-recording) to verify a copy. Damage confined to the capability report leaves the measurements usable. The manifest distinguishes totals across the recording from statistics for the retained frames. The [offline recovery test](../building.md#check-recording-recovery) can read the latest completed summary. If a script marked phases, each checkpoint preserves their [boundaries and statistics](../building.md#verify-saved-phases). An open phase was active at that cutoff. Its later end may be unknown. Use [Inspect and Validate](integrators.md#inspect-a-saved-recording) to read a saved checkpoint. Use Recover for an uncertain command.

### When a save fails

Keep the game open. If the recorder is **Frozen**, correct the problem at the original destination and choose **Export** again. A missing final recording does not prove a crash. A checkpoint from 18 minutes into a 20-minute recording preserves the first 18 minutes of summary data. If the end time is unknown, the missing duration is unknown too.

Keep any matching `.outcome.json` beside the recording. It can explain a cancellation, Discard, failed save, or confirmed interruption. If you see `outcome_write_failed`, check folder access and keep the original files. Recording history may be incomplete or outdated. The warning leaves the command result unchanged. Check the reference beside the warning. It may refer to a previous recording while the counts show the current one. A saved checkpoint cannot restore unsaved frames, restart a recording, or recreate a lost final export.

### Publish recorder state

**Controlled verification only.** Enabling this setting allows tools with access to the installation to send recorder commands. Leave it off for ordinary play. [Recovery](integrators.md#recover-a-mutation) is available to protocol testers. The [.NET client](integrators.md#read-a-session-from-net) supports queries and recovery. The [standalone CLI](#cli-reference) also supports inspection, waits, and recovery. External Control defaults to off. To enable it, close Sea Power and set the following in `BepInEx/config/dev.sewerlabs.sounding.cfg` before the next launch.

```ini
[ExternalControl]
Enabled = true
```

Use `--sounding-external-control` or `--sounding-no-external-control` to override the saved setting for one launch. Supplying both turns publication off and logs a warning. Enabling it leaves the recorder idle. The [snapshot](integrators.md#controlled-command-verification) reports command readiness separately from recording and the ability to arm.

If the panel reports a blocked request, stop any tool writing to the installation. Back up `BepInEx/Sounding/Control/request.json` and check its format, version, casing, and permissions. Preserve the original request and any matching response until the outcome is clear. Sounding resumes polling automatically. A missing response alone gives no assurance that a command failed.

The panel shows the owner. When an external controller owns a recording, you can inspect it, change views, and move the displays. The recording shortcuts and buttons stay restricted even if the controller stops sending commands. To interrupt automation, choose **Take Manual Control**. Choose **No, keep automation** to decline, or **Yes, take control** to take ownership until release. This preserves the capture and any active writer.

**Arm** works only while idle. For an active recording, choose **Freeze** to record a two-second tail or **Stop now** to open frozen review immediately. To abandon a recording, choose **Cancel recording** and check the capture and duration before confirming. If the tail has ended, the completed recording stays available for review. If cleanup fails, choose **Retry**.

In frozen review, choose **Export** and wait for success before **Finish**. Retry a failed export with the same recording. **Discard** and **Ctrl+Shift+D** open the same confirmation even with the panel closed or the recording already saved. Choose **No, keep capture** to return to review. Confirming releases the recording and leaves any saved files intact.

Only one instance per installation publishes. If another instance owns the file, you can still record manually. Restart after closing the owner to try again. For temporary write failures, Sounding retries every five seconds while recording continues. For a protected file, preserve it, check the spelling and permissions under `BepInEx/Sounding/Control/`, and restart after resolving the problem.

## Keyboard reference

Hold **Ctrl+Shift** with the key below. Check your configuration for changes. Currently, only Arm and Panel have configurable function keys. The planned **Options → Key Bindings** page lets you assign, clear, check conflicts, and restore defaults for every shortcut.

| Action | Current build | Planned default |
|---|---|---|
| Panel | F9 | F9 |
| Arm | F8, starts only | F8, starts only |
| Bookmark | M | M |
| Begin or end phase | [B or E in M2](#name-a-recording-and-mark-phases) | B or E |
| Freeze | Panel | Unbound |
| Stop immediately | S | S |
| Finish | Panel | Unbound |
| Cancel active recording | Panel, confirmation required | Unbound, confirmation required |
| Discard frozen data | D, confirmation required | D, confirmation required |

## Read the overlay and the panel

- **Game FPS** uses the latest second of valid frame intervals. Frame time measures milliseconds per interval. A spike above the reference line exceeded the selected budget. Median and peak cover five seconds. Compare values across graphs, since each graph scales independently.
- **CPU and GPU** depend on available providers. A gap means the sample is missing. GPU readings marked unaligned follow their arrival time. A reading beside a selected frame cannot establish that frame’s GPU cost.
- **Mission time** shows what the simulation achieved alongside requested speed. A pause, load, rewind, or change of frame source can break continuity. Compare complete intervals within a segment. A smooth display can accompany slow simulation.
- **Bottleneck** is a placeholder in M1. Planned diagnosis separates sustained main-thread, render-thread, and GPU limits. A tie, frame cap, wait, or missing evidence can leave the result **Undetermined**.
- **Review** shows the selected frame separately from current statistics. Use Slowest, Previous, Next, and Latest to locate a spike. Note the segment and frame. Missing provider values differ from a measured zero.

## Record a session

A session spans one enable of the plugin. It can contain several recordings. The [baseline walkthrough](quick-start.md) uses automatic freeze at 50 ms and a two-second tail. M1 keeps a bounded window, so mark and stop near the event. Save before Finish.

### Planned for v1

1. On **Capture**, choose a session name for the investigation and a capture name for this attempt. Check the scenario and correct it if necessary. Names lock on the first checkpoint or final export attempt. Use the displayed reference, such as `S0042-C0003`, to find the result later.
2. Use **freeze-on-hitch** for one spike or **continuous** for a longer session. Manual recording defaults to the former. External Control defaults to the latter. A continuous recording keeps measuring after a hitch. Detailed frames can roll out of memory even when totals still cover the whole investigation.
3. Arm once. Mark an instant with a bookmark or begin a phase for an interval. A phase inside another becomes its child. End the innermost phase first. You can have eight levels and 256 recorded phases. **Show active phase** adds the innermost phase to the overlay.
4. Freeze for a two-second tail, or stop immediately to cut off now. Wait for cleanup to reach **Frozen**. Open phases at the cutoff are marked truncated. Review, export, save notes, and Finish. A failed publication keeps the recording for retry. Cancel abandons active data. Discard releases frozen data. Neither deletes files already published.
5. For long runs, enable periodic checkpoints. Start at 30 seconds or longer. The default limit is 30 successful checkpoints, adjustable from 1 to 480. A busy writer may skip a checkpoint. Recording continues at the limit. After an interruption, reopen the last complete checkpoint and check how much time is missing. Checkpoints preserve summaries, phases, and markers. Only final exports include retained frame detail.

**Who controls the recorder?** An external controller and the panel can inspect the same recording. Only its owner can change it. Confirm **Take Manual Control** to interrupt an automation workflow and keep the data. This transfer lasts for the rest of the recording.

## Investigate a slow frame

Select the relevant interval in **Phases**. Inclusive includes its children. Exclusive removes child intervals, which can leave several separate stretches of time. Use **Whole Capture** to clear the selection. Check gaps, missing frames, and completion flags before interpreting a percentile. Select a bookmark or the worst retained frame to open the detail.

**Planned for M3.** Follow a hitch from a mod to a measured call.

1. With no known suspect, use **discovery**. In **Mods**, sort by observed main-thread self time per covered frame. Compare eligible, instrumented, and observed counts. Distinguish an unmeasured method from an installed probe that never ran.
2. Choose a suspect and save a **focused** selection. Restart, confirm the binary and selected methods, and repeat the workload. With more than 256 eligible methods, repeat in batches. Keep each run’s totals separate.
3. In **Methods**, inspect call counts, worst calls, and measured time. An 8 ms call containing a 3 ms measured child has 5 ms of observed self time. Unmeasured callees can remain inside that 5 ms. Adding parent and child inclusive times double-counts work.
4. In **Call tree**, expand the selected thread. Choose **Callers** to see which measured methods led here or **Callees** to see where the work went next. Check both owners. A helper shared by several mods may have no single known owner. A missing probe can hide an intermediate call.
5. Choose **Hot path** to highlight the connected chain with the most observed self time. Open **Invocations** for a single call, its parent, thread, start, end, duration, and frame range. Return to the same frame. If the recording lost detail, check the gap before drawing a conclusion.
6. Check the thread and heartbeat source at the hitch. A worker can overlap the main thread. Shared ownership, dropped spans, and time outside measured methods limit the conclusion. Reopen the saved capture and confirm that ownership, frame, and coverage still agree. Repeat under matched conditions before attributing a regression.

**Reading the planned statistics.** Compare total, average, minimum, maximum, median, p95, and p99 for inclusive and observed self time. Check the number of valid calls. A frame may contain part of a call that began earlier. Its overlapping work counts toward the frame, while the duration distribution uses complete calls in the selection. A retained interval may cover only part of a long recording.

**Planned for M4.** In Compare, select matching scopes. Check whether a caller invoked the method more often or each call took longer. Follow each run's own hot path. If a method changed identity or coverage differs, check the explanation beside the unavailable change. [Measurement rules](../design/later-milestones.md#167--method-and-caller-analysis)

## Annotate a recording

In the development build, stop a manual recording and open **Notes** while it is Frozen. While an external controller owns the recording, you can review it, but editing is locked.

1. On **Phases**, select an interval or a bookmark. Open **Notes** and select its ID. Edit the label, category, and note. Phases also have a separate closing note. Use **Investigation note** for a finding that applies to the whole recording.
2. To flag a frame after the event, select it on **Capture** and choose **Add at frame** on **Notes**. These bookmarks start at `A0001`. The recorded bookmarks keep their `M` IDs. If there is no frame, you can mark the phase start or recording cutoff. The bookmark will have no frame to jump to.
3. Changes go into a draft as you type. Compare the values above the fields, or choose **Show Original** to see the recording without edits or added bookmarks. **Show Annotated** brings them back. An asterisk marks a change. Use **Restore** beside one field to return just that value to its original.
4. **Export** saves the recording first, then the draft. For later changes, use **Save annotations**. If that save fails, the recording stays published and your draft stays open. Preserve any conflicting files, correct the reported problem, and retry before leaving review.
5. With unsaved edits after export, **Finish** offers **Save and Finish**, **Discard Changes and Finish**, or **Cancel**. A failed save returns you to review. Confirming **Discard** also drops unsaved edits. Previously saved files survive either discard.

Review the text for private details before sharing. Keep the optional file, such as `S0042-C0003.annotations.json`, beside the matching ZIP or extracted folder to include the edits. Both copies use the same file. The original recording opens independently. See [how to check each view offline](../building.md#check-recording-annotations).

## Review, compare, and share

**Planned for M4.** Add retrospective phases and adjust analysis boundaries. Review the missing-data warning when a new interval lacks raw frames. Search by ID, category, name, or note. Filter by completion, hide irrelevant entries, or confirm a reset.

- **Memory** compares process, managed, and Unity readings at equivalent points after unloading a mission. Repeat several cycles after warm-up. A pool can grow and then settle. Increasing callback counts or retained memory suggest a follow-up experiment. Neither proves a leak.
- **Compare** uses matching missions, mod versions, speed, display settings, phases, and coverage. Alternate at least three pairs of fresh runs. Read p95 and p99 as the times at or below which 95% and 99% of frames fell. Compare hitch counts, paired differences, and variation between runs. Keep incompatible metrics separate.
- **Options** shows saved and effective settings. Select, validate, open, or reset the capture folder. A change after recording begins applies next session. Existing files stay where they are. Use history reconciliation for imported libraries. Back up data before changing or removing an installation.

## Run the packaged tools

Manual Control needs neither tool. Leave External Control off for ordinary play. To use the CLI, open a terminal in the Sounding mod folder and choose the x64 executable for your operating system. Linux runs it natively even while Sea Power runs under Proton.

| Platform | Check the packaged tool | Copy just the tool to an existing directory |
|---|---|---|
| Windows PowerShell | `.\CLI\Windows\sounding-cli.exe --version` | `Copy-Item .\CLI\Windows\sounding-cli.exe -Destination "$HOME\sounding-cli.exe" -Force` |
| Linux | `./CLI/Linux/sounding-cli --version` | `install -m 755 ./CLI/Linux/sounding-cli "$HOME/sounding-cli"` |

If Linux reports permission denied, check `ls -l ./CLI/Linux/sounding-cli`. Run `chmod u+x ./CLI/Linux/sounding-cli` on a writable copy and retry. If the volume disallows execution, copy the executable to a location that allows it. No separate .NET installation, game DLLs, or companion files are needed beside the executable.

Each tool contains a compressed copy of the runtime it needs. Run it directly. The first launch can take longer while the runtime extracts native files to a per-user location. Manual Control works without launching either tool.

Use the full path, or put the copy on PATH and use `sounding-cli` as below. When updating, close the tool, replace the mod folder from the new complete package with the game closed, and copy the new executable over your standalone copy. Compare both `--version` results. Check `Get-Command sounding-cli` or `command -v sounding-cli` if a shell still finds an older version. There is no separate CLI download.

## CLI reference

Manual recording needs no CLI. The [packaged executable](#run-the-packaged-tools) supports both offline and live commands. Run `sounding-cli` to see what is installed, `sounding-cli help help` to learn the syntax, or `sounding-cli help --json` for machine-readable discovery. For controlled tests, use the following commands with the same installation. They leave ownership with the in-game user or the controller that started the recording.

| Command | What to expect |
|---|---|
| `sounding-cli doctor` | Check the installation, settings, storage, and communication files with the game closed. No repair or write test runs. Follow the guidance for each failed check. |
| `sounding-cli version --verbose` | Check installed versions and build details. Use `--version` alone for the CLI number. Add `--live` to the version command to compare installed and running components. |
| `sounding-cli status` | The last published observation, its time, and its age. An old observation can be normal while the state stays the same. Add `--live` to check that the recorder responds. |
| `sounding-cli capabilities --verbose` | The evidence available for this build and its measurements. Use `--live` during a recording for current provider details. Without a snapshot, this command can still identify a local plugin or describe the client alone. |
| `sounding-cli wait` | Check for readiness immediately, then wait up to 30 seconds. Select `--for ready`, `idle`, `startable`, `recording`, `frozen`, `exported`, or `checkpoint`. A matching condition needs a live reply. |
| `sounding-cli wait --for frozen --capture S42-C3 --timeout 900` | Wait up to 15 minutes for that capture. You can also use `--session S42 --capture C3` or full GUIDs. Restart, cancellation, or replacement ends the wait for the original target. Ctrl+C stops waiting and leaves the recording alone. |
| `sounding-cli recover` | Check the default controller’s one pending operation. Choose a named workflow with `--controller benchmark`. If several requests remain, select one listed GUID with `--request`. Use `--timeout` to bound recovery in seconds. |

Add `--verbose` for identifiers and diagnostics or `--json` for [structured results](integrators.md#verify-a-running-session). If Recover reports work in progress or an unknown outcome, keep the pending record and try recovery again. Repeating the action may duplicate work.

To review saved recordings, run `sounding-cli sessions`, then `sounding-cli captures --session S42`. Use `sounding-cli inspect --capture S42-C3` for the original or add `--annotated` for saved edits. Select a phase with `--phase P2`. Add `--exclusive` to exclude time inside its children. You can use these commands with Sea Power closed. Only `current` needs a live response.

Run `sounding-cli validate --path "S0042-C0003_Baseline.zip"` before sharing a copy. To check a whole library’s latest recording, use `--root` with the library folder instead. Keep the damaged file if a final fails. Use `sounding-cli inspect --capture S42-C3 --checkpoint latest` to see what survived. See [filters, selectors, and validation outcomes](integrators.md#inspect-a-saved-recording).

To [record from a terminal](integrators.md#bracket-a-workload-yourself), enable External Control and run `sounding-cli start`. Wait for Armed, then use `sounding-cli mark --label "Air/Sea"`. Run `sounding-cli stop` to publish and keep the recording open for review. Check the saved file and resolve any unsaved notes before `sounding-cli finish`. Finish returns the recorder to Idle. Use the same controller throughout.

To review before saving, use `sounding-cli freeze`. It waits through the original two-second tail. Run `sounding-cli export` to save the Frozen recording. Check `sounding-cli validate --capture current --strict` before Finish. If a save fails, keep the recording open and follow the [retry steps](integrators.md#freeze-and-export-separately).

To abandon live data, use `sounding-cli cancel` before cutoff. To abandon a Frozen recording or unsaved notes, use `sounding-cli discard`. Both default to No and preserve saved files. Check the capture shown before answering. A changed recording or draft requires a new decision. Scripts must supply `--yes` and should include the capture GUID.

For a five-minute recording, use `sounding-cli run --duration 300`. The timer counts time spent paused or loading. Leave the client running while it saves, checks the recording, and returns to Idle. Ctrl+C requests a shorter save. A successful partial save still exits with code 9. If the client closes unexpectedly, the game freezes the recording at the scheduled cutoff. See [recovery and example results](integrators.md#one-timed-recording).

Help, Version, and reading a supplied recording by `--path` work without a game installation. Version can report just the client and warn about a missing installation. Live commands require access to the running installation.

For a temporary session, add `--sounding-external-control` to the game’s launch options. For subsequent launches, set `Enabled = true` under `[ExternalControl]` in `BepInEx/config/dev.sewerlabs.sounding.cfg`. The disable flag `--sounding-no-external-control` wins if both flags are present. Remove temporary flags when done. Use `status --live` to verify the running game. Use `doctor` for startup problems and `doctor --live` when the recorder is ready.

| After `sounding-cli` | Use it to… |
|---|---|
| [`start`](../design/controls.md#15--recording-command-1-of-7--start) | Begin from Idle. Choose a name, scenario, mode, preset, and optional checkpoint schedule. |
| [`mark`](../design/controls.md#16--recording-command-2-of-7--mark-ordinary-bookmarks) | Drop a bookmark, or use `--begin --label "Turn"` and `--end` to bracket an action. |
| [`freeze`](../design/controls.md#23--recording-command-3-of-7--freeze) | Collect a two-second tail and wait for Frozen. Review before exporting. |
| [`stop`](../design/controls.md#24--recording-command-4-of-7--stop) | Stop immediately and publish. Keep the recording Frozen. |
| [`finish`](../design/controls.md#25--recording-command-5-of-7--finish) | Release a published capture after saving edits. Confirm Idle. |
| [`cancel`](../design/controls.md#26--recording-command-6-of-7--cancel) | Abandon live sampling before the cutoff. Confirm data loss. |
| [`discard`](../design/controls.md#27--recording-command-7-of-7--discard) | Abandon frozen data and unsaved edits. Confirm data loss. |
| [`status`](../design/cli.md#29--inspection-command-1-of-5--status) | See the last observation and its age. Add `--live` for a fresh response. |
| [`capabilities`](../design/cli.md#30--inspection-command-2-of-5--capabilities) | Check which measurements, presets, and protocol versions are available. |
| [`sessions`](../design/cli.md#32--inspection-command-3-of-5--sessions) | Find an investigation by name or date. The default list shows up to 20. |
| [`captures`](../design/cli.md#34--inspection-command-4-of-5--captures) | List recordings and interruptions. Use `--session S0042` to narrow the list. |
| [`inspect`](../design/cli.md#36--inspection-command-5-of-5--inspect) | Read the final or a checkpoint. Use `--phase P0003 --exclusive` for a parent without children. |
| [`recover`](../design/cli.md#37--utility-command-1-of-6--recover) | Resolve an uncertain command under the same controller. |
| [`wait`](../design/cli.md#38--utility-command-2-of-6--wait) | Wait for readiness or use `--for frozen --timeout 900` for a particular stop. |
| [`validate`](../design/cli.md#39--utility-command-3-of-6--validate) | Verify one saved item, including integrity. Use `--strict` for stricter checks. |
| [`doctor`](../design/cli.md#41--utility-command-4-of-6--doctor) | Check installation, version, storage, configuration, and optional live access. |
| [`version`](../design/cli.md#42--utility-command-5-of-6--version) | Identify tool and component versions when reporting a problem. |
| [`help`](../design/cli.md#43--utility-command-6-of-6--help) | Read general help or use `help start` for one command. |
| [`run`](../design/cli.md#45--run--parameters-and-recording-mode) | Record for `--duration 300` seconds, publish, validate, and finish. Continuous only. |
| [`export`](../design/cli.md#47--convenience-command-2-of-2--export) | Publish a Frozen recording without changing its cutoff. |

For example, use `sounding-cli start --checkpoint-interval 30` during a mission and `sounding-cli stop` when the workload ends. Read the reported location and warnings. Use `sounding-cli inspect --capture S0042-C0003` with your own reference. See [automation and recovery](integrators.md) for machine-readable results.

### Script results and exit codes

For a read-only check in PowerShell, use the copied executable and replace the example ZIP path with your own.

```powershell
$report = & "$HOME\sounding-cli.exe" validate --path "./capture.zip" --json
$code = $LASTEXITCODE
if (-not $report) { throw "No report (exit $code)" }
$result = $report | ConvertFrom-Json -ErrorAction Stop
if ($result.exit_code -ne $code) { throw "Exit status mismatch" }
$result.warnings
if ($code -ne 0) { throw "$($result.reason_code) $($result.guidance)" }
```

Keep stderr separate. On Linux, use `"$HOME/sounding-cli" validate --path ./capture.zip --json > result.json` and save `code=$?` immediately. See the [Python example](integrators.md#discover-installed-commands) and [failure handling](integrators.md#handle-failures-without-duplicating-work).

| Exit | Meaning |
|---|---|
| 0 | Success. Check warnings. |
| 1–5 | Confirmed failure, usage error, rejection, busy, or expired before acceptance, respectively. |
| 6, 7 | In progress or unconfirmed. Recover a pending action using the original controller before trying again. |
| 8, 9 | Wait timed out or the user interrupted the command. A shortened Run can still have saved data. |
| 10–15 | Unknown source, plugin, client, mod dependency, game, or runtime error, respectively. |
| 16, 17 | OS or file error, or a confirmed external interruption reported by the surviving CLI. |
| 99 | Unclassified error. |

A killed process may have no complete report. Preserve its native status and check [recovery](integrators.md#recover-a-persistent-request) before issuing another action.

## Troubleshooting

| Symptom | Next step |
|---|---|
| A view is missing | Return focus to the game. Reopen the panel, restore the indicator, or reset placement. Check the mod that owns the position. |
| Commands are unavailable | Confirm the build, Keel report, controller, launch settings, and live state. Wait for startup. Use `doctor --live` in an automation build. |
| An export failed | Keep Frozen, restore space or access to the original destination, and retry. A timeout can leave a write in progress. Recover the command first. |
| A recording is missing | Check the reported folder. Builds from `0.2.8.1` write under `BepInEx/Sounding/Captures/`. The CLI accepts `--root` for another library or `--path` for one item. M1 used `BepInEx/PerformanceAnalyzer/Captures/`. |
| You need uncompressed files | Before starting the game, set `CaptureFormat = Uncompressed` under `[Storage]` in `BepInEx/config/dev.sewerlabs.sounding.cfg`. The default is `Compressed`. The first checkpoint attempt or final export locks the choice for that recording. Retrying keeps the original format. Existing recordings stay unchanged. |

[Detailed recorder rules](../design/recording.md) · [Storage and recovery](../design/storage.md) · [Planned release coverage](../preview-schedule.md)
