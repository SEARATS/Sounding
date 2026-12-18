# Investigation task acceptance

**Planned v1 behavior and acceptance criteria.** Follow the six tasks in order. The fixtures distinguish cumulative accounting from retained history and preserve original evidence during review.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [134 · Phase 2.2.1 task split and order](#134--phase-221-task-split-and-order) · [#92](https://github.com/SEARATS/sp-sounding/issues/92)
- [135 · Task 2.2.1a — Investigation phase hierarchy and lifecycle](#135--task-221a--investigation-phase-hierarchy-and-lifecycle) · [#98](https://github.com/SEARATS/sp-sounding/issues/98)
- [136 · Recorded frame budgets and display selection](#136--recorded-frame-budgets-and-display-selection) · [#99](https://github.com/SEARATS/sp-sounding/issues/99)
- [137 · Task 2.2.1b — Phase measurement and statistical accounting](#137--task-221b--phase-measurement-and-statistical-accounting) · [#99](https://github.com/SEARATS/sp-sounding/issues/99)
- [138 · Task 2.2.1c — Phase export, checkpointing, and recovery](#138--task-221c--phase-export-checkpointing-and-recovery) · [#100](https://github.com/SEARATS/sp-sounding/issues/100)
- [139 · Task 2.2.1d — Tabbed navigation and investigation controls](#139--task-221d--tabbed-navigation-and-investigation-controls) · [#101](https://github.com/SEARATS/sp-sounding/issues/101)
- [140 · Task 2.2.1e — Phase review, frame navigation, and overlay](#140--task-221e--phase-review-frame-navigation-and-overlay) · [#102](https://github.com/SEARATS/sp-sounding/issues/102)
- [141 · Task 2.2.1f — Recording annotations and retrospective bookmarks](#141--task-221f--recording-annotations-and-retrospective-bookmarks) · [#103](https://github.com/SEARATS/sp-sounding/issues/103)

## 134 · Phase 2.2.1 task split and order

Divide **Implement investigation phases and recording annotations** into six tasks. Start after 2.2e merges and follow the order below. Give each task its own issue, PR, and verification evidence. Use the first verification builds shown under §119.

| Task | Approved responsibility | First verification build |
|---|---|---|
| 2.2.1a [#98](https://github.com/SEARATS/sp-sounding/issues/98) | Implement investigation phase hierarchy and lifecycle | `0.2.12.1` |
| 2.2.1b [#99](https://github.com/SEARATS/sp-sounding/issues/99) | Implement phase measurement and statistical accounting | `0.2.13.1` |
| 2.2.1c [#100](https://github.com/SEARATS/sp-sounding/issues/100) | Implement phase export, checkpointing, and recovery | `0.2.14.1` |
| 2.2.1d [#101](https://github.com/SEARATS/sp-sounding/issues/101) | Implement tabbed navigation and investigation controls | `0.2.15.1` |
| 2.2.1e [#102](https://github.com/SEARATS/sp-sounding/issues/102) | Implement phase review, frame navigation, and overlay | `0.2.16.1` |
| 2.2.1f [#103](https://github.com/SEARATS/sp-sounding/issues/103) | Implement recording annotations and retrospective bookmarks | `0.2.17.1` |

1. **Hierarchy and lifecycle.** Implement nested phases, identifiers, parent-child relationships, and capacity limits. Route Begin and End through the shared recorder and External Control. Cover ownership, replay, recording termination, and interaction with ordinary bookmarks.
2. **Statistical accounting.** Implement inclusive and exclusive measurements, frame timing, memory statistics, hitches, percentiles, and coverage. Keep storage bounded and preserve cumulative accounting through history rollover.
3. **Export and recovery.** Populate `phases.csv` in checkpoints and final exports. Preserve hierarchy, statistics, boundaries, and completion states. Support offline reopening and recovery of interrupted phases.
4. **Navigation and controls.** Establish the Capture and Phases tabs, manual phase controls, keyboard shortcuts, and ownership restrictions. Include recording descriptions, scenario controls, destination previews, and locking indicators.
5. **Review and overlay.** Provide the expandable hierarchy, statistical scope selection, navigation to retained frames and bookmarks, and optional active-phase overlay. Verify presentation performance.
6. **Annotations.** Implement the separate annotation file and schema, editable descriptions, categories, and notes, Original and Annotated views, individual restoration, and retrospective bookmarks. Share annotations between matching ZIP and extracted representations.

Preserve the milestone boundaries in §§20–22. Milestone 3 covers mod and method attribution and investigation of approximate percentiles. Milestone 4 covers advanced memory analysis, cross-capture comparisons, retrospective phases, adjustable analysis boundaries, and advanced annotation management.

## 135 · Task 2.2.1a — Investigation phase hierarchy and lifecycle

Start after 2.2e merges under §134. The first verification build is `0.2.12.1`.

1. **Phase hierarchy.** Allocate sequential identifiers starting at `P0001` within each capture. Preserve parent-child relationships and distinguish repeated names by identity. Support eight levels of nesting and independent storage for 256 phase records per capture under §§17–19.
2. **Begin and End.** Extend Mark through the shared recorder and External Control in Armed and Tail. Apply §18 text validation, preserve separate opening and closing notes, and support implicit, ID-based, and label-based End. Only the innermost phase can close.
3. **Boundary recording.** Keep boundary marker references, applied monotonic times, segment identities, metadata, and completion states. Preserve phase continuity across segment changes and measurement gaps.
4. **State publication.** Publish `active_phases` in `session.json` from outermost to innermost. Each successfully applied Begin or End advances `state_revision` under §53 because the hierarchy changes command eligibility. A rejection or exact replay does not advance it again. Refresh on transitions without per-frame filesystem updates.
5. **Ownership and replay.** Enforce recording ownership and recheck the pinned capture, intended phase, and expected revision before applying a new mutation. Recognize exact retries under §§52–53 before checking a new mutation's revision. Preserve the hierarchy through controller failure and confirmed manual takeover.
6. **Recording termination.** Explicit End completes a phase. Freeze keeps open phases active through Tail. At the actual cutoff, including an earlier Stop, truncate any still open innermost first at the same tick without inventing End markers. Preserve completed children. Cancel abandons live data, and Discard releases frozen data. Both preserve existing files under §19.
7. **Capacity and rejection handling.** Implement all four §85 reasons. Give `phase_capacity_reached` precedence when both limits apply. Keep End and ordinary bookmarks usable at either limit. Preserve accepted records and consume no phase or marker identifiers on rejection.

| Verification | Acceptance coverage |
|---|---|
| Hierarchy | Exercise eight levels, a rejected ninth, same-name ancestors and siblings, and sequential identifiers. |
| Capacity | Retain 256 records, refuse Begin 257, exercise both limits together, and continue End and ordinary bookmarks. Closing a phase does not restore capacity. |
| Targeting and publication | Exercise all three End forms, mismatches, an attempted parent closure, and delayed requests after a phase is replaced. Verify hierarchy order and revision changes, including when the innermost label repeats. |
| Replay | Lose Begin and End acknowledgements. Exact retries return the original results with one mutation and one revision advance per successfully applied operation. |
| Lifecycle | Exercise both recording modes, segment changes, Freeze tails, early Stop, Cancel, Discard, controller loss, and takeover. Verify the cutoff and preserved evidence. |
| Retention | Roll over both marker buffers and raw history. Preserve phase structure and boundaries independently. |
| Performance | Measure bounded memory use, allocations, and transition costs. Check that phase tracking introduces no recurring filesystem work per frame. |
| Retail operation | Use controlled External Control requests on Windows and Ubuntu with Proton. Include panel-closed operation, a paused simulation, and an unfocused game. |

Task 2.2.1b owns statistics and measurement coverage. Task 2.2.1c owns persistence, checkpoint recovery, and offline reopening. Tasks 2.2.1d and 2.2.1e own manual controls, shortcuts, ownership indicators, graphical review, navigation, and the overlay. Phase 2.2.2 owns official client targeting, CLI syntax, and reporting. Phase 2.3 owns end-to-end unattended qualification.

## 136 · Recorded frame budgets and display selection

Apply the same three frame budgets to the whole capture and to Inclusive and Exclusive phase statistics under §20.

| Target | Exact frame budget | Approximate display value |
|---|---|---|
| 30 FPS | 1/30 second | 33.33 ms |
| 60 FPS | 1/60 second | 16.67 ms |
| 120 FPS | 1/120 second | 8.33 ms |

1. **Counts and percentages.** Count each valid frame against every budget it strictly exceeds. Use the exact durations for comparison. Divide each count by the valid frame count in the same scope to derive its percentage. With no valid frames, leave percentages unavailable.
2. **Retention.** Preserve all three cumulative counts through raw history rollover, checkpoints, final export, and reopening. Changing the displayed budget during or after recording leaves all recorded counts intact.
3. **Presentation.** Default to 60 FPS for presentation and comparison. Allow switching among the three budgets during live and offline review. Arbitrary custom budgets are outside v1.
4. **Hitches and cost.** Keep the independent hitch threshold at 50 ms, including exactly 50 ms. Measure the recording cost of maintaining all three counts.

## 137 · Task 2.2.1b — Phase measurement and statistical accounting

Start after 2.2.1a merges under §134. The first verification build is `0.2.13.1`. Apply §§20 and 136.

1. **Inclusive and exclusive accounting.** Keep capture-wide statistics independent, including unphased periods. Inclusive covers a phase and its descendants. Exclusive covers the periods when that phase was innermost. Count each observation once per applicable scope.
2. **Frame attribution and timing.** Assign complete valid frames by their end tick in `(begin, end]`. Preserve segment boundaries, gaps, elapsed duration, and observed duration separately.
3. **Frame pacing.** Derive average FPS, mean frame time, minimum, maximum, p50, p95, p99, hitch count, and hitches per observed minute. Use total valid frames and observed ticks to derive rates and means.
4. **Frame budgets.** Maintain cumulative counts and derive percentages for all three budgets under §136. Independently count hitches at or above 50 ms.
5. **Memory statistics.** For each supported measurement, retain first and last available observations, minimum, maximum, comparable net change, timestamps, valid and unavailable counts, and coverage. Exclude changes that cannot be attributed across an excluded child interval.
6. **Retention and accuracy.** Preserve cumulative measurements through raw rollover. Retain exact completed-phase nearest-rank percentiles when available. Identify retained-window results by scope and sample count, and disclose unavailable full-phase results.
7. **Performance and snapshot preparation.** Update only the capture and innermost active phase per frame. Derive inclusive summaries on phase completion or when preparing a sealed snapshot. Bound recurring work and memory use independently of nesting depth and completed phase count.

| Verification | Acceptance coverage |
|---|---|
| Nested accounting | A 120-second parent with 30-second and 40-second children has 50 exclusive seconds, including when one child has a child of its own. |
| Frame boundaries | Exclude a frame ending exactly at Begin and include a valid frame ending exactly at End. |
| Weighted statistics | Combining 600 frames over 10 seconds with 600 over 20 seconds gives 40 FPS. |
| Gaps | Report 60 FPS for 6,000 frames over 100 observed seconds in a 120-second phase. Identify the 20-second gap. |
| Empty intervals | Leave derived statistics unavailable when there are no valid observations. |
| Memory | Distinguish measured zero from missing data and avoid attributing changes across excluded intervals to the parent alone. |
| Rollover | Preserve cumulative totals and distinguish exact full-phase, retained-window, and unavailable percentiles. |
| Sealed snapshots | Include active and completed children exactly once through each cutoff. Never sum successive cumulative snapshots. |
| Performance | Count updates at depths 0, 1, and 8. Measure allocations, memory use, and recording overhead at the 256-record capacity. |
| Retail operation | Compare matched workloads on Windows and Ubuntu with Proton in both recording modes, including panel-closed operation. |

### Frame budget fixture

Use the 3,000 Hz fixture clock. Compare exact tick durations to verify strict budget thresholds and the inclusive hitch threshold.

| Interval in ticks | Exceeds 30 FPS budget | Exceeds 60 FPS budget | Exceeds 120 FPS budget | Hitch |
|---|---|---|---|---|
| 25 | No | No | No | No |
| 50 | No | No | Yes | No |
| 100 | No | Yes | Yes | No |
| 150 | Yes | Yes | Yes | Yes |
| **Total** | **1** | **2** | **3** | **1** |

Task 2.2.1c owns serialization, checkpoint persistence, recovery, and offline verification. Task 2.2.1e owns statistical presentation, scope selection, and graphical review. Phase 2.2.2 owns CLI inspection and reporting. Milestone 3 covers mod and method attribution and investigation of approximate percentiles. Milestone 4 covers advanced memory analysis and cross-capture comparisons. Keep additional estimators and custom frame budgets outside this task.

## 138 · Task 2.2.1c — Phase export, checkpointing, and recovery

Start after 2.2.1b merges under §134. The first verification build is `0.2.14.1`.

1. **Phase serialization.** Write one row per recorded phase in `phases.csv`. Include identifiers, hierarchy, metadata, boundaries, lifecycle state, and separate inclusive and exclusive statistics. Write the header alone when no phases exist. Define and document exact column names and ordering during implementation under the approved schema and verification requirements.
2. **Checkpoint integration.** Include all accepted phases in a self-contained snapshot at the shared sealed cutoff under §§96–98. Keep open phases Active in the snapshot. Continue recording during background publication.
3. **Final export integration.** Preserve identical phase information in ZIP and directory exports, including all three frame budgets, memory statistics, percentile availability, measurement coverage, and structural completion under §§19–20 and 136–137.
4. **Offline reopening.** Reconstruct the hierarchy, relationships, boundaries, notes, and statistics from stored data. Read ZIP entries directly. Retain compatibility with Milestone 1 schemas 1.0 and 1.1 without requiring phase records.
5. **Interrupted recording recovery.** Recover independently from the latest completed checkpoint under §129. Preserve completed phases. Apply the recovery distinctions below without altering the saved snapshot.
6. **Integrity and consistency.** Extend §§39–40 validation to phase identifiers, relationships, nesting, boundaries, completion states, marker references, statistical accounting, and checksums. Recalculate statistics where sufficient original observations remain.
7. **Evidence and performance.** Keep recovery read-only and preserve original evidence. Maintain bounded snapshot preparation and comply with the background publication and aggregate I/O requirements in §31.

| Verification | Acceptance coverage |
|---|---|
| Empty recording | Require a header-only `phases.csv` with a matching checksum. |
| Nested recording | Preserve eight levels, repeated names, relationships, metadata, and all 256 accepted records. |
| Checkpoint consistency | Compare active and completed phases against one sealed cutoff while recording continues. |
| Final export | Compare phase contents and per-file checksums across ZIP and directory versions of the same recording. |
| Statistical accuracy | Reproduce the §137 accounting fixtures after reopening, including the three frame budgets. |
| History rollover | Preserve phase records and cumulative statistics through both marker and raw measurement rollover. |
| Independent recovery | Reopen an isolated completed checkpoint without earlier checkpoints or final output. |
| Integrity failures | Detect duplicate IDs, missing parents, impossible nesting, inconsistent boundaries, altered statistics, and checksum mismatches. |
| Compatibility | Reopen historical Milestone 1 recordings without requiring phase data. |
| Performance and portability | Measure maximum-capacity snapshot and export costs on Windows and Ubuntu with Proton. |

### Recovery distinctions

| Evidence | Presentation |
|---|---|
| Explicit End before the checkpoint | Completed. |
| Open phase at a live checkpoint | Active at the checkpoint cutoff. |
| Open phase at the last recoverable checkpoint with reliable evidence of interruption | Interrupted through the last recoverable cutoff. |
| Final export establishes that a known recording cutoff ended the open phase | Truncated. |
| Original boundaries or structure cannot be reliably reconstructed | Incomplete. |
| Documented marker rollover with intact phase boundaries | Preserve the recorded boundaries and completion state. |
| Missing final output without reliable termination evidence | Recording outcome unknown. |

If recording completes at 20 minutes, the last successful checkpoint was at 18 minutes, and final export fails, report the known recording completion and the 18-minute measurement cutoff separately. A phase open at 18 minutes was Active at that cutoff. Leave its subsequent endpoint and completion state unknown unless later evidence establishes them. Never extrapolate the missing measurements.

Task 2.2.1b owns calculation and sealed snapshot preparation. Tasks 2.2.1d and 2.2.1e own manual controls, tabs, graphical phase review, and retained frame navigation. Task 2.2.1f owns annotation storage, editing, and retrospective bookmarks. Phase 2.2.2 owns CLI inspection, validation, recovery, and reporting. Phase 2.3 owns end-to-end unattended interruption and recovery qualification.

## 139 · Task 2.2.1d — Tabbed navigation and investigation controls

Start after 2.2.1c merges under §134. The first verification build is `0.2.15.1`.

1. **Tabbed navigation.** Establish Capture and Phases tabs in the existing main window. Preserve the selected tab, prepared inputs, and investigation state through hiding, reopening, and transfers between in-game and Pop-Out presentation.
2. **Recording descriptions.** Support editable session and capture names, generated defaults, length limits, validation, and the separate lifetimes under §05. Display recording identities independently of descriptive names.
3. **Scenario controls.** Display detected scenario information, support manual overrides, and expose the persistent automatic detection preference. Preserve original context and subsequent transitions under §§115–116 and 160.
4. **Destination previews and locking.** Preview the actual ZIP or directory destination, including automatic shortening under §§110–111. Show lock icons and explanatory tooltips when the names and destinations become fixed under §103.
5. **Manual investigation controls.** Route Begin Phase, End Phase, and Add Bookmark through the shared recorder. Show the active hierarchy, innermost phase, elapsed time, depth, and remaining capacity. Support prepared labels, categories, opening notes, and separate closing notes under §21.
6. **Keyboard shortcuts.** Keep Ctrl+Shift+M for Add Bookmark. Default Begin Phase to Ctrl+Shift+B and End Phase to Ctrl+Shift+E. Use the existing BepInEx `[Controls]` section to change or disable either new shortcut independently. Support panel-closed operation and §21 automatic naming. Preserve input guards for held keys, conflicts, and unfocused input.
7. **Ownership and availability.** Apply External Control restrictions consistently to buttons, editable recording fields, and shortcuts. Preserve read-only inspection. Integrate confirmed manual takeover under §§08 and 117 without disturbing the active hierarchy.

| Verification | Acceptance coverage |
|---|---|
| Navigation | Preserve the selected tab and prepared inputs through hiding, reopening, and Pop-Out transfers. |
| Naming | Exercise empty, repeated, maximum-length, Unicode, and invalid descriptions. Verify session and capture lifetimes independently. |
| Scenario handling | Check supported contexts, overrides, fallback descriptions, detection failures, and confirmed transitions. |
| Destination preview | Compare previews with generated ZIP and directory destinations. Exercise shortening and path-budget failures. |
| Locking | Exercise skipped checkpoints, first checkpoint attempts, failed writes, frozen review, first final export attempts, and retries. |
| Manual controls | Check nested phases, separate notes, category retention, field clearing, automatic naming, and capacity restrictions. |
| Shortcuts | Exercise rebinding, disabling, held keys, simultaneous shortcuts, text-entry focus, panel-closed operation, and conflicts with the game and UI mods. |
| Ownership | Prevent conflicting manual recording mutations during external ownership while preserving inspection and confirmed takeover. |
| Performance | Verify the shared limit of four content refreshes per second, responsive input, and bounded UI work. |
| Retail operation | Exercise both window presentations and both recording modes on Windows and Ubuntu with Proton. |

Tasks 2.2.1a–c own recorder behavior, accounting, persistence, and recovery. Task 2.2.1e owns expandable phase review, statistics presentation, frame navigation, and the active-phase overlay. Task 2.2.1f owns annotation editing and retrospective bookmarks. Phase 2.2.2 owns official client and CLI integration. Keep the comprehensive Options interface, graphical key binding management under §28, and advanced UI qualification in Milestone 4. Leave exact placement, dimensions, and styling to implementation within the approved behavior and existing interface conventions.

## 140 · Task 2.2.1e — Phase review, frame navigation, and overlay

Start after 2.2.1d merges under §134. The first verification build is `0.2.16.1`.

1. **Expandable hierarchy.** Present the original hierarchy with phase IDs, names, categories, durations, completion states, and opening and closing notes. Allow branches to expand and collapse and individual phases to be selected.
2. **Statistical scope.** Default to Inclusive and offer Exclusive under §20. Present timing, memory, hitch, percentile, and frame budget statistics. Allow switching between 30, 60, and 120 FPS with 60 FPS as the default under §136.
3. **Coverage.** Distinguish structural completion, raw frame availability, cumulative measurement coverage, gaps, and percentile availability. Explain unavailable measurements and incomplete coverage.
4. **Frame and bookmark navigation.** Apply the selected phase and scope to Previous, Next, Slowest, Latest, and navigation to applicable retained bookmarks.
5. **Investigation state.** Carry the selected phase and scope into applicable views and preserve them through hiding, reopening, and Pop-Out transfers. Provide an explicit Whole Capture action to clear the phase restriction.
6. **Active-phase overlay.** Default Show active phase to off. When enabled, show the innermost active phase's ID, name, elapsed time, and depth. Hide these details automatically when no phase remains active.
7. **Ownership and performance.** Keep read-only review and display preferences available during external ownership. Preserve click-through behavior and the shared limit of four content refreshes per second. Bound repeated processing and allocations.

### Frame navigation rules

For a parent covering frames 1–1,000 and a child covering 301–600, with all frames retained, apply the following scopes.

| Action | Inclusive | Exclusive |
|---|---|---|
| Eligible frames | 1–1,000 | 1–300 and 601–1,000 |
| Next from 300 | 301 | 601 |
| Previous from 601 | 600 | 300 |
| Slowest | Slowest retained frame in the parent, including its child | Slowest retained frame outside the child within the parent |
| Latest | 1,000 | 1,000 |

- Stay within the selected scope. Disable Previous or Next at the corresponding boundary.
- Select the earliest eligible retained frame when slowest durations tie. Distinguish the slowest retained frame from a cumulative maximum whose frame has rolled out of history.
- Keep bookmarks visible when their associated raw frames are unavailable and explain the limitation.
- Preserve statistical review for checkpoint-only recordings and disable unavailable frame-level navigation.

| Verification | Acceptance coverage |
|---|---|
| Hierarchy | Exercise eight levels, 256 records, repeated names, collapsed branches, and independent selections. |
| Statistics | Compare displayed results with the §137 fixtures and §138 reopened data. |
| Scope | Exercise nested children, disjoint exclusive intervals, empty intervals, and all three frame budgets. |
| Navigation | Check boundaries, excluded children, tied durations, overwritten frames, and unavailable bookmark targets. |
| Recovery | Review Completed, Truncated, Interrupted, and Incomplete phases, including checkpoint-only data. |
| State | Switch tabs, hide, reopen, transfer to and from Pop-Out, and return to Whole Capture. |
| Overlay | Verify default visibility, nested transitions, elapsed time, automatic hiding, and click-through behavior. |
| Ownership | Change review selections and display settings without affecting external recording ownership. |
| Performance | Measure refresh frequency, allocations, and presentation overhead at maximum capacity with the overlay enabled and disabled. |
| Retail operation | Exercise both window presentations and recording modes on Windows and Ubuntu with Proton. |

Task 2.2.1f owns annotation editing, retrospective bookmarks, and Original and Annotated views. Phase 2.2.2 owns CLI inspection and statistical reporting. Milestone 3 covers phase-specific mod rankings, method analysis, and hitch attribution. Milestone 4 covers advanced memory investigations, search, filtering, cross-capture comparisons, and comprehensive UI qualification.

## 141 · Task 2.2.1f — Recording annotations and retrospective bookmarks

Start after 2.2.1e merges under §134. The first verification build is `0.2.17.1`.

1. **Storage and schema.** Use the separate sibling file `<capture_ref>.annotations.json`, for example `S0042-C0003.annotations.json`, under §§22 and 35. Start its independent `schema_version` at `"1.0"` under §06. Store the original session and capture GUIDs, overrides, investigation notes, retrospective bookmarks, and creation and modification timestamps. Define the exact field names and ordering during implementation within the approved schema and compatibility rules.
2. **Editing.** Allow renaming phases and bookmarks, revising categories, editing opening and closing notes, and adding investigation notes. Preserve original measurements, timestamps, identifiers, and completion states.
3. **Views and restoration.** Switch between Original and Annotated views, mark edited entries visually, expose original values, and restore individual values without losing unrelated edits.
4. **Retrospective bookmarks.** Assign independent identifiers beginning at `A0001`. Distinguish them from recorded bookmarks and support navigation to retained frames where available under §140.
5. **Saving and recovery.** Support in-memory drafts during Frozen review before first export. Create the file on first save, replace it atomically on subsequent saves, and retain edits after a failed save.
6. **Identity and conflicts.** Validate both original GUIDs before applying or saving edits. Share one file across matching ZIP and extracted representations. Detect conflicting identities, duplicate annotation sources, and concurrent modifications. Preserve evidence and prevent silent overwrites.
7. **Recording lifecycle.** Integrate annotations with Stop, Export, Finish, Discard, and External Control ownership under §§08, 24–25, 27, 47, and 86.

### Save and release behavior

| Situation | Required behavior |
|---|---|
| Frozen with unsaved edits before first export | Retain drafts in memory. |
| Successful recording export and failed annotation save | Preserve the published recording, retain edits, and report the annotation failure separately. |
| Successful annotation save | Update the separate annotation file and preserve the original recording. |
| Manual Finish with unsaved edits after publication | Offer Save and Finish, Discard Changes and Finish, or Cancel. A failed save preserves the edits and Frozen recording. |
| External Finish with unsaved edits | Reject with `unsaved_annotations` and CLI exit code 3 without opening a dialog. |
| Confirmed Discard | Abandon unsaved edits and preserve previously saved annotations and recordings. |
| Edits change during Discard confirmation | Invalidate the confirmation and require a fresh decision. |
| Damaged or incompatible annotation file | Keep the original recording readable and report the annotation problem. |

### Verification coverage

| Area | Acceptance coverage |
|---|---|
| Original evidence | Compare original files byte for byte before and after edits and verify unchanged checksums. |
| Editing | Exercise renaming, categories, Unicode, notes, multiple edits, and individual restoration. |
| Views | Compare Original and Annotated presentations across phases, bookmarks, and applicable review displays. |
| Retrospective bookmarks | Check independent numbering, timestamp association, retained frame navigation, and unavailable frame handling. |
| Persistence | Exercise Frozen drafts, first save, subsequent saves, interrupted writes, failed saves, and retries. |
| Capture representations | Verify that matching ZIP and extracted copies share one file, including after descriptive filename changes. |
| Identity and conflicts | Exercise conflicting GUIDs, identical short references, concurrent saves, and conflicting annotation revisions. |
| Compatibility | Exercise missing, malformed, damaged, incompatible, and newer compatible annotation schemas. |
| Lifecycle | Verify Finish, Discard, ownership restrictions, stale confirmations, and independent publication and annotation outcomes. |
| Performance and portability | Verify path limits, bounded processing, aggregate I/O requirements, and equivalent behavior on Windows and Ubuntu with Proton. |

Phase 2.2.2 owns CLI annotation inspection, validation, reporting, and release safeguards. Phase 2.3 qualifies unattended operation with saved and unsaved annotations. Milestone 4 covers retrospective phases, adjustable analysis boundaries, recalculation for custom intervals, hiding items, Reset All Annotations, advanced management, and sharing. Reusable investigation templates remain beyond v1 under §11.
