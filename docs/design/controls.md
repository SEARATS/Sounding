# Recording controls, bookmarks, and investigation phases

**Planned v1 behavior and acceptance criteria.** Use this contract for the seven recording commands, timeline analysis, annotations, and manual shortcuts. Check ownership and publication before releasing data.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [14 · Approved v1 command inventory](#14--approved-v1-command-inventory)
- [15 · Recording command 1 of 7 — start](#15--recording-command-1-of-7--start)
- [16 · Recording command 2 of 7 — mark, ordinary bookmarks](#16--recording-command-2-of-7--mark-ordinary-bookmarks)
- [17 · Mark — nested investigation phases](#17--mark--nested-investigation-phases)
- [18 · Mark — creating and closing phases](#18--mark--creating-and-closing-phases)
- [19 · Unfinished phases, interrupted recordings, and phase retention](#19--unfinished-phases-interrupted-recordings-and-phase-retention)
- [20 · Phase statistical accounting](#20--phase-statistical-accounting)
- [21 · Investigation phase UI and milestone placement](#21--investigation-phase-ui-and-milestone-placement)
- [22 · Post-recording editing and annotations](#22--post-recording-editing-and-annotations)
- [23 · Recording command 3 of 7 — freeze](#23--recording-command-3-of-7--freeze)
- [24 · Recording command 4 of 7 — stop](#24--recording-command-4-of-7--stop)
- [25 · Recording command 5 of 7 — finish](#25--recording-command-5-of-7--finish)
- [26 · Recording command 6 of 7 — cancel](#26--recording-command-6-of-7--cancel)
- [27 · Recording command 7 of 7 — discard](#27--recording-command-7-of-7--discard)
- [28 · Configurable key bindings before v1](#28--configurable-key-bindings-before-v1)

## 14 · Approved v1 command inventory

All 20 CLI commands below have approved v1 behavior. Later sections record parameters, defaults, and shared conventions. The [implementation plan](../implementation-plan.md) tracks task assignments and verification requirements. The inventory covers both the external client and the in-game recorder. It does not require 20 separate in-game operations.

| Category | Commands | Intended behavior |
|---|---|---|
| Recording (7) | `start`, `mark`, `freeze`, `stop`, `finish`, `cancel`, `discard` | Start a capture, mark it, freeze through the tail without exporting, stop and publish while retaining Frozen, release a successfully published frozen capture, abandon active recording, or discard frozen data, respectively. |
| Inspection (5) | `status`, `capabilities`, `sessions`, `captures`, `inspect` | Read live state, report supported features and protocol versions, list sessions, list captures, and inspect a published recording. |
| Utilities (6) | `recover`, `wait`, `validate`, `doctor`, `version`, `help` | Recover an uncertain outcome, wait for a condition, validate a capture, diagnose setup, report versions, and explain usage. |
| Convenience (2) | `run`, `export` | Coordinate a timed recording through verified publication and release, or explicitly export an already frozen capture. |

Apply the §123 task split. Task #26 includes the revised Finish rule in §25. Task 2.1d adds Freeze, Cancel, and Discard using the replay protections from #27. Use §§44–46 for Run and §47 for Export's Frozen-only guard and shared publication behavior.

## 15 · Recording command 1 of 7 — start

`sounding-cli start` works without any of the following seven command-specific options. It requests a new recording from Idle and acknowledges success only once initialization is complete and the workload can begin.

| Option | Default | Behavior |
|---|---|---|
| `--session-name` | Preserve the current session name, otherwise unnamed | Set the investigation description if still editable. Reject a different name after the session destination locks. |
| `--name` | Unnamed | Set the capture description. |
| `--scenario` | Automatic detection | Override the scenario for this capture. Retain detected information and apply the fallback rules under §115. |
| `--mode` | `continuous` for External Control | Keep recording through hitches and record markers. Explicit `freeze-on-hitch` retains the normal trigger and tail. Keep the existing manual freeze-on-hitch default. |
| `--preset` | `baseline` | M2 provides baseline timing, memory, and available counters. M3 adds `discovery` and `focused` as their instrumentation becomes available. Keep mode independent of preset. Reject unavailable selections explicitly. |
| `--checkpoint-interval` | Disabled | Opt in with at least 30 whole seconds on the monotonic recording clock under §§99 and 102. |
| `--checkpoint-limit` | 30 when checkpoints are enabled | An explicit limit requires `--checkpoint-interval` under §101. Allow 1–480 completed checkpoints per capture under §100. Preserve completed output and continue recording after the limit. |

Validate readiness, ownership, Idle state, persistent session allocation, supported measurements and mode, naming rules, and checkpoint options. Rejections preserve existing recordings and configuration. Use §84 for the recording preparation reason codes shared with Run. Report the effective settings, identities, controller, coverage, unavailable providers, and probe failures as applicable. Custom presets remain outside this command’s v1 scope.

## 16 · Recording command 2 of 7 — mark, ordinary bookmarks

An authorized Mark in Armed or Tail inserts one bookmark into the named capture. An exact retry returns the original result without inserting another. All three ordinary bookmark options are optional.

| Option | Limit | Default and purpose |
|---|---:|---|
| `--label` | 96 characters | Generate a numbered label such as `Bookmark 0001` when omitted. |
| `--category` | 32 characters | Default to `General`. Accept user-defined categories for filtering and comparison. |
| `--note` | 256 characters | Empty unless the user provides additional context. |

- Suggested categories are General, Mission, Simulation, UI, Camera, Mod, Performance, Memory, and Test. Categories do not confer internal event types. Preserve international text, spaces, and punctuation under privacy, serialization, and safe CSV rules. Filesystem naming transformations do not apply.
- Distinguish Manual, External, and Automatic origins. Assign numbered bookmark references such as `M0003`. Preserve session, capture, segment, elapsed recording time, local time, and available frame, mission time, and requested compression context. Use existing observations. Identify unavailable or uncertain context and avoid expensive game queries.
- For external marks record client request time, Sounding receipt time, and recorder application time separately. Use applied monotonic time for the timeline. Treat client clock alignment and delay as supporting information. Preserve timing across replay.
- Give automatic events and manual/external bookmarks independent bounded retention. Target 512 entries for each group, 1,024 total, subject to memory verification. Count overwrites separately. An automatic event flood must not evict user bookmarks. Carry these changes through capture schema 2.0, export, review, and offline reopen while preserving legacy data.

## 17 · Mark — nested investigation phases

- A named investigation phase spans paired beginning and ending markers within a capture. Allow up to eight levels of nesting, counting the outermost phase as level one. End the innermost phase first. Independent intervals that cross each other are outside the v1 model.
- Assign sequential phase IDs within each capture, starting at `P0001`. Permit repeated phase names. Distinguish occurrences by their capture and phase ID, including when parent and child share a name. Depth and identity are independent. Siblings receive fresh IDs.
- Allow ordinary bookmarks at any point during an active phase, including at depth eight. They neither open nor close a phase and do not consume phase IDs.

## 18 · Mark — creating and closing phases

- Extend `mark` with `--begin`, `--end`, and `--phase`. Begin and End are mutually exclusive. A Begin needs a nonempty `--label`, accepts category and opening note, and creates a child of the innermost active phase, or a root at depth one. Return the allocated phase ID, parent, depth, capture, and applied elapsed time.
- `mark --end` closes the innermost phase. `mark --end --phase P0003` requires that exact innermost ID. `mark --end --label "Pop-Out Active"` requires the innermost label to match. A label never searches ancestors. Permit a separate closing note. Prefer explicit IDs for automation.
- The client resolves and pins the capture and intended phase before publishing, including implicit and label-based closure. Recheck on application. Delayed or repeated commands must never close a different phase. An exact retry of Begin or End returns its original result without changing the hierarchy again.
- Reject missing Begin labels, excessive depth, invalid recorder states including Frozen, End without an active phase, attempts to close an outer phase, and target mismatches. Rejections preserve the hierarchy and consume no phase or marker numbers. Apply ordinary ownership and timing rules. See §85 for phase-specific reasons.
- Preserve phase and parent IDs, depth, label, category, separate opening and closing notes, boundary marker IDs, start and end segments, elapsed boundaries, duration, and completion status. A phase may cross segments. Retain segment boundaries and measurement gaps in the analysis.
- Publish the active hierarchy in `session.json` as `active_phases` ordered outermost to innermost, with IDs, labels, depths, and timing information for status and controller recovery. Refresh on phase transitions. Compute durations from recorded times without per-frame file updates.

## 19 · Unfinished phases, interrupted recordings, and phase retention

| Phase lifecycle state | Meaning |
|---|---|
| Active | An open phase in a live recording or at the time of a checkpoint. |
| Completed | The phase was explicitly opened and closed. |
| Truncated | A known recording cutoff ended an open phase. |
| Interrupted | Recovery of an abandoned recording found the phase active in the latest completed checkpoint. |
| Incomplete | The phase's original boundaries or structure cannot be reliably reconstructed. |

- Stop from either interface truncates open phases at the recording cutoff, innermost first, all at the same tick. Manual Freeze and automatic freeze-on-hitch keep phases active through the tail. Truncate any still open at the actual cutoff, including an earlier Stop. Record the reason and effective endpoint without inventing an explicit End marker. Completed children remain completed.
- Controller failure and confirmed manual takeover preserve the hierarchy and ongoing recording. Cancel abandons in-memory recording data and Discard releases frozen data. Both preserve existing files, including completed checkpoints. Where checkpoint history exists, distinguish confirmed intentional cancellation from an interrupted recording as described in §26.
- Every periodic checkpoint includes a bounded, sealed, self-contained phase snapshot through its cutoff. Include all accepted IDs and relationships, metadata, completed and active summaries, marker references, cumulative measurements, availability, segment and coverage information, applicable reasons, and overwrite and loss counts. Continue sampling while the worker writes.
- Recover from the latest completed checkpoint independently of earlier files. Keep completed phases unchanged. For an interrupted run, present open phases as Interrupted through the last recovered cutoff without altering the stored snapshot. Do not infer crash time or missing duration from the checkpoint alone. Show an unknown tail when necessary. If there is evidence of an attempted recording but no completed checkpoint, report the absence of recoverable checkpoint data.
- Reserve independent storage for up to **256 phase records per capture**, subject to memory verification. Retain IDs, metadata, boundaries, state, and cumulative measurements even after marker or raw frame history rolls over. Keep the separate 512 automatic event and 512 user bookmark budgets and the eight-level phase depth limit.
- At capacity reject additional Begin requests with an explanation. If both phase limits apply, report `phase_capacity_reached` under §85. Retain every existing phase, allow open phases to close, and continue ordinary bookmarks and recording. Never overwrite an accepted phase to make room.
- Show structural completion, retained raw coverage, and cumulative measurement coverage independently in exports, recovery, and review. A completed phase may have partial raw frames and complete cumulative statistics. Missing marker rows alone do not invalidate boundaries retained by a phase record.

## 20 · Phase statistical accounting

1. **Inclusive and exclusive views.** Default to Inclusive, covering a phase and all its descendants. Exclusive covers just the portions when that phase was innermost. Exclude each direct child's entire interval once. Preserve independent capture-wide statistics, including periods outside phases. For a 120-second parent with 30-second and 40-second children, one containing a 10-second grandchild, the parent has 50 exclusive seconds.
2. **Measurements.** In M2 retain start, end, elapsed duration, observed frame duration, valid frame count, segment count, measurement gaps, and coverage. For each applicable scope report average FPS, average, minimum, p50, p95, p99, and maximum frame time, hitch count and rate per observed minute, and count and percentage above each of the three recorded frame budgets under §136. Hitches include 50 ms. Exceeding budget is strictly greater than the threshold. For each supported memory measurement retain first and last available values, minimum, maximum, comparable net change, valid and unavailable counts, timestamps, and coverage. M3 adds method-level evidence as instrumentation becomes available.
3. **Aggregation.** Sum counts and observed ticks exactly once. Derive rates and means from those totals, preserve actual extrema, and calculate percentiles from the applicable observations. For example, 600 frames over 10 seconds plus 600 over 20 seconds gives 40 FPS. Never average rates or percentiles. Compare valid memory readings over comparable intervals. Do not sum child deltas, attribute a change spanning an excluded child to its parent alone, or diagnose a leak solely from an increase.
4. **Recording overhead.** Update the capture and only the innermost active phase for each frame. Derive inclusive summaries from the hierarchy on phase completion or from a sealed snapshot. Bound recurring work regardless of depth or completed phase count. Preserve accurate parent totals for both open and closed children.
5. **Boundaries.** Use the recorder's applied monotonic time. Assign each complete valid frame by end tick in `(begin, end]`, matching [CaptureReducer](../../src/Sounding/CaptureReducer.cs). Do not split frames. Keep elapsed phase time separate from the sum of observed frame durations.
6. **Gaps.** Identify segment changes and discontinuities, exclude unobserved intervals from rate denominators, and distinguish unavailable values from measured zero. For example, 6,000 frames over 100 observed seconds in a 120-second phase give 60 FPS. Show the gap. With no valid observations leave derived statistics unavailable.
7. **Exact statistics in M2.** Keep cumulative measurements independently of raw rollover. Report exact nearest-rank full-phase percentiles only with complete applicable raw observations or a preserved exact result computed from them. Retain such completed-phase results after rollover. Otherwise label any retained-window percentile with its actual scope and sample count, and mark the full-phase result unavailable. Keep storage bounded.
8. **M3 investigation, task 3.2d (§165).** Investigate bounded-memory approximate percentiles for long phases. Compare accuracy against exact results, memory use, and recording cost before deciding whether to ship an estimator. Label any estimates explicitly. No implementation commitment from the investigation alone.
9. **Checkpoint integrity.** Include cumulative phase statistics through each sealed cutoff. Never sum successive snapshots. Difference only compatible additive measurements with matching scope, segment, and coverage. Keep extrema and percentiles tied to their own windows. Recovery uses the last trustworthy cutoff without extrapolating the missing tail. Lifecycle state and measurement coverage remain independent.

## 21 · Investigation phase UI and milestone placement

1. **Main window.** Establish a tabbed main window with Capture and a dedicated Phases tab in M2. Add tabs as their functions arrive, including Mods, Methods, Memory, Compare, and Options. Keep Phases inside the main window for v1. Preserve tab, selection, and investigation state through hiding, reopening, and Pop-Out transfers.
2. **Manual controls.** Show recording identity, innermost phase, elapsed time, depth out of eight, capacity used out of 256, and the active hierarchy. Allow preparation of a label, suggested or custom category, and note before the action. Begin Phase opens a root or child. End Phase closes the innermost phase with an optional separate closing note. Add Bookmark inserts an ordinary bookmark. Clear label and note after successful Begin, retaining category. Use the shared recorder, validation, ownership, and applied timestamps. Explain disabled controls with tooltips.
3. **Shortcuts.** Keep Ctrl+Shift+M for an ordinary bookmark. Default to Ctrl+Shift+B for Begin and Ctrl+Shift+E for End, subject to game and UI-mod conflict checks. Allow users to change or disable either new binding independently. Support panel-closed operation. Begin uses prepared information or generates a label such as `Phase 0003` when blank, without prompting. External Control still requires an explicit Begin label.
4. **Review.** For frozen and reopened recordings, offer an expandable hierarchy, scope switch defaulting to Inclusive, opening and closing notes, and distinct completion, gap, and coverage indicators. Navigate to applicable retained frames, worst available frame, and bookmarks. Return to the whole capture explicitly. Carry the selected analysis interval into applicable tabs. Support search by phase ID, name, category, or note, plus category and completion filters as the review workflow matures.
5. **Overlay.** Add the optional Show active phase setting, off by default. Show the innermost phase ID, name, elapsed duration, and depth in the live overlay only while a phase is active. Keep the recording indicator compact. Preserve click-through and the shared limit of four content refreshes per second.
6. **External Control.** Allow observation of active phases, completed-phase review, statistics, bookmarks, filter and selection changes, and overlay preferences while an external controller owns the capture. Lock manual Begin, End, and bookmark actions, including shortcuts, until confirmed manual takeover. Use a lock icon and explanatory tooltip.
7. **Delivery.** Create a dedicated M2 implementation phase for investigation phases, split into individually reviewable tasks. M2 covers the tab foundation, manual and external phase controls, shortcuts, hierarchy, accounting, retention, export, recovery, basic review, frame navigation, and optional overlay. M3 adds phase-specific mod and method analysis, hitch attribution, and the approximate percentile investigation. M4 adds advanced memory investigations, side-by-side phase comparisons across captures, advanced filtering and comparison workflows, and full UI, compatibility, and overhead qualification.

## 22 · Post-recording editing and annotations

1. **Preserve the original.** Keep the recorded evidence immutable. Provide Original and Annotated views that users can switch between at any time. Apply revised labels and descriptions consistently in the annotated view. Identify edited entries and show original values on inspection.
2. **Permitted edits.** Allow renaming phases and bookmarks, revising categories and opening and closing notes, adding investigation notes and retrospective bookmarks, creating retrospective phases, adjusting analysis boundaries, and hiding irrelevant items. Restore individual values without losing unrelated edits. Never delete original markers or change recorded measurements, timestamps, identifiers, or completion states. Boundary adjustments affect only the analysis scope.
3. **Retrospective review.** Preserve `P0001` and `M0001` for recorded phases and bookmarks. Use `R0001` for retrospective phases and `A0001` for annotation bookmarks. Allow a selected interval to become a named retrospective phase with category, boundaries, duration, and coverage. Give retrospective phases their own hierarchy and capacity. They may overlap recorded phases without changing the recorded hierarchy or statistics. Permit descriptions even when raw history is gone. For retrospective or adjusted intervals compute only supported measurements, disclose partial coverage, and leave unavailable values blank or explicitly unavailable.
4. **Storage.** Keep one optional `S0042-C0003.annotations.json` beside the recording as specified in §35. Store its own schema version, original session and capture GUIDs, overrides, notes, retrospective items, hidden-item preferences, and creation and modification timestamps. Support in-memory annotations in frozen review before first export. Create the file only when first saved and save atomically. Check capture identity before applying edits. Original recordings remain readable independently of missing or damaged annotations. Support confirmed Reset All Annotations, individual restoration, and sharing with or without annotations. Original files remain unchanged.
5. **Delivery.** M2 includes storage and schema, renaming phases and bookmarks, editing categories and notes, switching views, individual restoration, and retrospective bookmarks. M4 adds retrospective phases, interactive boundary adjustments, recalculation for custom intervals, advanced annotation management, and sharing. Reusable investigation templates remain future work beyond v1 as recorded in §11.

## 23 · Recording command 3 of 7 — freeze

1. **Syntax.** Use `sounding-cli freeze` with no command-specific parameters in v1. Shared options including `--timeout` apply.
2. **State handling.** Support continuous and freeze-on-hitch recording. Armed begins a two-second tail. Tail acknowledges the existing freeze without resetting the trigger or deadline. Frozen acknowledges the existing state. Closing reports finalization in progress. Reject Idle and report busy during Writing. Enforce capture and session identity, ownership, and replay protections.
3. **Completion.** Sounding acknowledges initiation and frees the shared request slot. The CLI waits for the targeted capture to reach Frozen before reporting success. Another authorized action can intervene during the tail. Report cancellation, ownership change, timeout, or uncertainty accurately. Do not infer successful completion from an initiation acknowledgement or another capture's state.
4. **During the tail.** Continue measurements, bookmarks, and applicable phase operations. Allow authorized Stop to cut the tail short and request final export, or Cancel to abandon the recording. Further hitches preserve the initial trigger time. Truncate remaining active phases at the actual cutoff and retain cumulative measurements independently of raw history.
5. **Retention.** Keep the existing target of ten seconds of preceding raw history and a fixed two-second tail, bounded by available history and capacity. Expose short prehistory and drops. Configurable durations are deferred beyond v1.
6. **Result.** Freeze preserves captured history for review without initiating a final export. Stop cuts off sampling immediately and requests final publication. Both retain ownership and require a separate release. An intervening Stop may publish the recording while the Freeze client is waiting.

## 24 · Recording command 4 of 7 — stop

1. **Syntax.** Use `sounding-cli stop` with no command-specific options in v1. Use the 120-second export wait by default. A shared override such as `--timeout 180` changes the client's wait for this invocation.
2. **State handling.** Reject Idle. From Armed or Tail, stop sampling immediately at the applied cutoff, truncate open phases there, and request final export. If a periodic checkpoint is writing, allow it to finish, start no further checkpoints, and prioritize the final export. Closing reports finalization in progress. Frozen permits first export, explicit retry after failure, or return of the validated existing publication. During final Writing report busy for a new request. An exact duplicate follows its original operation.
3. **Success.** Wait for successful publication before reporting export success. Report session and capture identities, relative destination, completion reason, coverage, warnings, and Frozen state. Include useful counts for frames, hitches, bookmarks, completed and truncated phases, and checkpoints. Direct the user to Finish for release.
4. **Failures and recovery.** Keep the frozen recording, ownership, original identity and destination, completed checkpoints, and previous exports. Report specific failure and recovery guidance. A confirmed export failure requires a new Stop or Export request for another export attempt. Exact replay retrieves the original outcome. Recover a missing acknowledgement or uncertain result with `sounding-cli recover`. A timeout does not cancel accepted work. Report annotation save failures separately from a successful capture publication.
5. **Repeated Stop.** A new Stop for an already published frozen capture validates the destination and returns the same path without rewriting evidence, allocating new IDs, resuming measurement, or creating another directory. Report a missing, moved, or replaced publication under §86. Never recreate, overwrite, or automatically relocate it in response.
6. **Release.** Keep the capture Frozen and owned after success or failure. No automatic release or `--finish` option. The planned Run command can coordinate release separately. Preserve the manual panel's Stop now behavior, which opens frozen review immediately and leaves export to the user.

## 25 · Recording command 5 of 7 — finish

1. **Publication required.** Finish releases only a successfully published frozen recording. No override. Discard is the deliberate way to abandon a frozen recording. Cancel applies to an active recording.
2. **Syntax.** Use `sounding-cli finish` with no command-specific parameters and the standard 30-second response wait. Finish never initiates an export.
3. **State handling.** Reject Idle. Reject Armed and Tail with guidance to Stop or Cancel. Report finalization in progress during Closing. Immediately reject Writing without queueing a release. Keep an unpublished Frozen capture intact and offer Export, Stop, or Discard. After export failure, offer retry or Discard. Check ownership, capture identity, successful final publication, and annotations before release.
4. **Annotations.** Proceed with no annotations or saved annotations. Unsaved edits or a failed annotation save block automatic release. External Control returns an actionable error without opening a dialog or silently dropping changes. The panel offers Save and Finish, Discard Changes and Finish, and Cancel. A failed save preserves the edits and the frozen recording. See §86 for publication and release reasons.
5. **Success.** Release capture resources, ownership, selections, temporary UI state, capture name, and scenario override. Preserve the session name, identity, and numbering, plus all published captures, checkpoints, and annotations. Acknowledge the released capture and Idle only after cleanup completes.
6. **Replay.** An exact retry with a retained result replays the original release outcome. A new Finish in Idle is rejected. Reject other controllers and stale capture targets. No release may affect a later recording.
7. **Manual parity.** Change the M1 panel behavior to match the updated rule. Enable Finish after successful publication, subject to the annotation choices. Keep Discard available on a frozen recording and require explicit confirmation before discarding an unsaved capture. Explain disabled controls. Preserve M1 verification as historical evidence and cover this change in M2 regression checks.

## 26 · Recording command 6 of 7 — cancel

1. **Confirmation.** Interactive `sounding-cli cancel` asks for confirmation, defaulting to No. Identify the capture, duration, completed checkpoints, active phases, and loss of unsaved data. Support `sounding-cli cancel --yes` for automation. In non-interactive use, including `--json` (§51), require `--yes` or return a confirmation-required error without waiting. Pin the intended capture before prompting and revalidate identity, ownership, and eligibility before applying the action.
2. **State handling.** Cancel Armed immediately on application. Cancel Tail only before its deadline. If the deadline has arrived, preserve the completed capture even before another heartbeat. Reject Idle and Writing. Report finalization in progress during Closing. Reject Frozen and suggest Discard. Do not create a final export.
3. **Checkpoints.** Stop sampling and scheduling checkpoints immediately. Let an already sealed checkpoint finish writing, report any write failure, and preserve all completed checkpoints. Finish cleanup after the writer releases its resources. When completed checkpoints exist, record deliberate cancellation as `cancelled` under §§104–105. Never create a capture directory solely to document cancellation.
4. **Investigation data.** Abandon the in-memory recording, including completed and active phases, pending notes, bookmarks, cumulative statistics, and retained measurements. Generate no new phase closures or final summaries. Previously checkpointed information remains available.
5. **Identity and cleanup.** Keep the session ID and name. The cancelled capture number remains consumed. Clear the capture name, scenario override, selections, and temporary capture state. Preserve published files, release capture resources and ownership, and return to Idle after cleanup.
6. **Response and replay.** Report the cancelled capture, recorded duration, absence of final export, preserved checkpoint count, release of ownership, and Idle. The standard 30-second wait applies. Accepted cancellation continues through timeout, with outcome recovery. Replay the original cancellation result for an exact retry while retained. Reject a new Cancel in Idle.
7. **Manual interface.** Require confirmation for Cancel recording with capture identity, duration, checkpoint availability, and an explicit warning about unsaved data loss. Do not add a default cancellation shortcut.

## 27 · Recording command 7 of 7 — discard

1. **Confirmation.** Interactive `sounding-cli discard` asks for confirmation, defaulting to No. Identify the frozen capture, duration, publication status, preserved checkpoints, and unsaved annotations. Describe what will be lost and what will remain. Support `sounding-cli discard --yes` for automation. In non-interactive use, including `--json` (§51), require `--yes` or return a confirmation-required error without waiting. Pin the target before confirmation and revalidate identity, ownership, and eligibility before release.
2. **State handling.** Permit confirmed Discard in Frozen whether the final export is absent, failed, or successful. Prefer Finish for a saved capture with no outstanding edits. Reject Idle, suggest Cancel for Armed or Tail, report finalization in progress during Closing, and immediately reject Writing. Never queue a later release.
3. **Scope.** Release in-memory measurements and abandon unsaved edits to annotations, phases, and bookmarks. Preserve published capture files, completed checkpoints, previously saved annotations, session identity and numbering, and persistent configuration. Discard never deletes saved recording files. No file deletion option.
4. **Annotations.** Tailor the warning to publication and unsaved changes. The `--yes` option covers the frozen recording and its unsaved annotations. If pending annotation edits change between interactive confirmation and execution, invalidate confirmation and request a fresh decision.
5. **Manual controls.** Keep Ctrl+Shift+D by default and allow changing or disabling it. Both the shortcut and the panel button must open the same confirmation dialog, including with the panel closed. The shortcut must never release data directly. Respect the manual input and ownership guards.
6. **Cleanup and response.** Release resources, ownership, capture-specific names, selections, and temporary state. Keep the session name, identity, and numbering. Never reuse the discarded number. Acknowledge Idle after cleanup, identifying the discarded capture, export status, checkpoints preserved, unsaved annotations abandoned, and ownership release. Apply the 30-second response wait and exact replay protections.
7. **Shared lifecycle.** All seven recording commands use the same recorder, ownership, identity, and replay rules. Start arms, Mark operates inside the recording, Freeze captures the tail without final export, Stop requests final publication, Finish releases a successfully saved capture, Cancel abandons an active recording, and Discard abandons a frozen recording.

## 28 · Configurable key bindings before v1

- Deliver **Options → Key Bindings** in M4 before phase 4.3. Cover every Sounding shortcut shipped by v1. Users can assign, change, clear, and restore bindings. Include conflict detection and Restore Defaults. Preserve customized bindings across upgrades, including existing Arm and Panel overrides.
- **M2 change.** Make Arm exclusively arm the recorder. Remove the existing [Arm handler's](../../src/Sounding/StartupSession.cs) implicit cancellation during sampling. A repeated Arm press must preserve an active recording. Cancel is unbound by default. Require confirmation for Cancel and Discard regardless of binding. Preserve ownership checks and input guards.

| Action | Approved default |
|---|---|
| Show or hide Sounding | Ctrl+Shift+F9 |
| Arm | Ctrl+Shift+F8 |
| Add bookmark | Ctrl+Shift+M |
| Begin phase | Ctrl+Shift+B |
| End phase | Ctrl+Shift+E |
| Freeze | Unbound |
| Stop immediately | Ctrl+Shift+S |
| Finish | Unbound |
| Cancel recording | Unbound |
| Discard recording | Ctrl+Shift+D |
