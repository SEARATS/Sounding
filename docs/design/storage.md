# Checkpoints, storage, and recording evidence

**Planned v1 behavior and acceptance criteria.** Each checkpoint stands on its own at a particular cutoff. Use a final export for detailed frame analysis. Preserve incomplete and contradictory evidence.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [96 · Shared checkpoint and final export manifest](#96--shared-checkpoint-and-final-export-manifest)
- [97 · Checkpoint contents](#97--checkpoint-contents)
- [98 · Checkpoint layout and publication](#98--checkpoint-layout-and-publication)
- [99 · Checkpoint interval bounds](#99--checkpoint-interval-bounds)
- [100 · Checkpoint count limits](#100--checkpoint-count-limits)
- [101 · Checkpoint limit without an interval](#101--checkpoint-limit-without-an-interval)
- [102 · Fixed checkpoint scheduling](#102--fixed-checkpoint-scheduling)
- [103 · Checkpoint name and destination locking](#103--checkpoint-name-and-destination-locking)
- [104 · Terminal outcome file placement](#104--terminal-outcome-file-placement)
- [105 · Terminal outcome file publication rules](#105--terminal-outcome-file-publication-rules)
- [106 · Terminal outcome file write failures](#106--terminal-outcome-file-write-failures)
- [107 · Imported recording histories](#107--imported-recording-histories)
- [108 · Contradictory allocation evidence](#108--contradictory-allocation-evidence)
- [109 · Unsafe session number allocation](#109--unsafe-session-number-allocation)
- [110 · Cross-platform path length measurement](#110--cross-platform-path-length-measurement)
- [111 · Filename shortening priority](#111--filename-shortening-priority)
- [112 · Capture storage location changes](#112--capture-storage-location-changes)
- [113 · Unavailable capture storage](#113--unavailable-capture-storage)
- [114 · Discovery across capture roots](#114--discovery-across-capture-roots)
- [115 · Automatic scenario detection and fallback](#115--automatic-scenario-detection-and-fallback)
- [116 · Scenario transitions during recording](#116--scenario-transitions-during-recording)
- [117 · Manual takeover evidence](#117--manual-takeover-evidence)

## 96 · Shared checkpoint and final export manifest

Use `manifest.json` and the same capture schema for periodic checkpoints and final exports. Apply the versioning and historical Milestone 1 compatibility rules under §06.

| Field | Checkpoint | Final export |
|---|---|---|
| `schema_version` | `"2.0"` baseline, `"2.1"` explicit focused, or `"2.2"` whole-mod batch | Same as checkpoint |
| `kind` | `"checkpoint"` | `"final"` |
| `checkpoint_sequence` | Assigned sequence number | JSON `null` |
| `skipped_checkpoints` | Cumulative number skipped through the sealed cutoff | Total number skipped for the recording |

1. **Shared definitions.** Use the same identity, timing, configuration, scenario, measurement, segment, and coverage definitions for both kinds. Apply the validation requirements specific to each kind under §39.
2. **Checkpoint independence.** Preserve cumulative measurements through the sealed cutoff under §§19–20. Include compact capability information under §31 and independent checksums under §40. Each completed checkpoint must be recoverable without any earlier checkpoint or final export.
3. **Outcome.** Keep recording outcome separate from export kind under §34. A completed checkpoint alone establishes neither successful recording completion nor interruption.
4. **Contents and layout.** See §97 for the four required checkpoint files and §98 for their layout and publication.

For `preset: "focused"`, schema 2.1 adds `focused_selection`. It stores `mod_guid`, `module_mvid`, `catalog_revision`, `catalog_limited`, `requested_tokens`, `installed_tokens`, and `failed_tokens`. Tokens are decimal MethodDef values in JSON. The installed and failed arrays are disjoint subsets of the requested array. Their union is the attempted subset. A requested token outside that union was stale at Arm. Checkpoints and final exports use the same immutable arm-time selection. Schema 2.0 baseline recordings remain readable, and readers that only recognize the baseline preset may reject focused captures.

Schema 2.2 uses the same preset name for a whole-mod batch. The selection keeps `mod_guid`, `catalog_revision`, and `catalog_limited` for the Arm catalog. A `whole_mod_batch` object adds the one-based `number`, `eligible_methods`, and `catalog_limited` at preset creation. The ordered `requested_methods`, `installed_methods`, and `failed_methods` arrays use `{module_mvid, token}` pairs in place of the single module and three token arrays. The disjoint attempted-subset and stale-key rules still apply. Frame totals describe the individual capture.

## 97 · Checkpoint contents

Include all four files in every completed checkpoint. Write a header-only CSV when there are no applicable records for that table.

| File | Required contents |
|---|---|
| `manifest.json` | Shared schema under §96, capture identity, configuration, timing, cutoff, cumulative statistics, compact capability information, segments, coverage, gaps, and loss accounting. |
| `markers.csv` | Retained automatic events and user bookmarks with their original context and metadata under §16. |
| `phases.csv` | All accepted investigation phases, hierarchy, boundaries, lifecycle states, inclusive and exclusive statistics, and coverage under §§19–20. See the [ordered columns](phase-table.md). |
| `checksums.sha256` | Independent SHA-256 digests covering the other three files under §40. |

1. **Consistent cutoff.** Seal all information at the same recording cutoff. Keep active phases open in the snapshot. Continue sampling while the background worker serializes and publishes the checkpoint under §31.
2. **Measurement retention.** Preserve cumulative statistics independently of raw measurement rollover. Retain available exact percentile results with their applicable scope under §20. Preserve separate overwrite counts for automatic events and user bookmarks, along with measurement loss information.
3. **Final exports.** Reserve the detailed raw frame, memory, trend, GPU, method, and span tables and the full `capabilities.json` report for final exports. Each checkpoint carries its compact capability information in `manifest.json`.
4. **Recovery.** A checkpoint alone supports recovery of the summaries, phases, and retained markers through its cutoff. It lacks the individual frame timings needed for frame-by-frame analysis.

## 98 · Checkpoint layout and publication

Publish each completed checkpoint as an uncompressed directory. The §35 `CaptureFormat` preference governs final exports. Checkpoint storage stays the same for either final format.

Example session with checkpoint 3 skipped

```text
Captures/
└── S0042_20261214-143000_AGI_Investigation/
    ├── S0042-C0001_Baseline.zip
    ├── S0042-C0001.annotations.json
    └── S0042-C0001.checkpoints/
        ├── 0001/
        │   ├── manifest.json
        │   ├── markers.csv
        │   ├── phases.csv
        │   └── checksums.sha256
        ├── 0002/
        └── 0004/
```

Each numbered directory contains all four §97 files. The example expands only the first directory.

1. **Location.** Create `<capture_ref>.checkpoints/` in the session directory alongside the final export only when checkpoint output is needed. Omit the optional capture description, as for the annotation file. Apply the §110 budget of 240 UTF-16 code units to complete paths, including staging paths.
2. **Sequence.** Start at `0001`, use at least four digits, expand as necessary, sort numerically, and preserve gaps. Select by the actual checkpoint sequence under §33.
3. **Publication.** Write each checkpoint into a uniquely named temporary sibling directory on the same filesystem. Close all files before publishing by atomic rename. Never overwrite a completed checkpoint. Ignore incomplete staging directories during ordinary inspection and recovery.
4. **Retention.** Preserve completed checkpoints after final export, Finish, Cancel, Discard, or interruption.
5. **Direct access.** Support Inspect and Validate with `--path` pointing to a single published checkpoint directory under §§33, 36, and 39.

## 99 · Checkpoint interval bounds

Apply identical `--checkpoint-interval` rules to Start and Run under §§15 and 45.

1. **Opt-in.** Leave checkpoints disabled when the interval is omitted. When supplied, require a whole number of seconds on the monotonic recording clock under §102 with a minimum of **30 seconds**. The only upper bounds are the supported numeric and recorder timing limits.
2. **Validation.** Reject values below 30, including zero and negative numbers, as well as fractional, suffixed, and unrepresentable values before arming.
3. **Short runs.** Allow an interval longer than the requested Run duration. Explain that the recording may finish before the first checkpoint.
4. **Recording overhead.** Preserve background writing, counted skips when the writer is busy, and the aggregate I/O limits under §31. Verify actual checkpoint sizes and recording overhead during qualification.

## 100 · Checkpoint count limits

Apply the same per-capture `--checkpoint-limit` rules to Start and Run under §§15 and 45.

1. **Bounds.** When checkpoints are enabled, default to **30 completed checkpoints**. Accept only whole numbers from **1 through 480**, inclusive. Reject invalid or out-of-range values before arming.
2. **Accounting.** Count only successfully published checkpoints toward the limit. Track skipped and failed checkpoints separately. Sequence gaps under §98 do not consume the allowance.
3. **At the limit.** Stop scheduling checkpoints, preserve every completed checkpoint, and continue recording normally. Report that the limit has been reached through Status, the in-game interface, and the final export.
4. **Scope.** Exclude unlimited checkpoint counts and automatic overwrite modes from v1.

## 101 · Checkpoint limit without an interval

For both Start and Run, an explicit `--checkpoint-limit` requires `--checkpoint-interval`, even when the supplied limit equals the default of 30.

| Interval in seconds | Limit | Result |
|---|---|---|
| Omitted | Omitted | Checkpoints disabled. |
| 60 | Omitted | Checkpoint every 60 seconds, up to 30 completed checkpoints. |
| 60 | 120 | Checkpoint every 60 seconds, up to 120 completed checkpoints. |
| Omitted | 120 | Rejected. |
| Omitted | 30 | Rejected. |

1. **Local validation.** Reject the invalid combination before submitting a recording request or arming the recorder. Report `rejected` with `invalid_parameters` and CLI exit code 2 under §§49 and 76.
2. **Recorder validation.** If the invalid combination reaches the recorder, reject it before arming under §§76 and 84. Report `rejected` with `invalid_parameters`. A confirmed protocol rejection ordinarily maps to CLI exit code 3. Keep numerical exit codes out of protocol responses under §74.
3. **Guidance.** Explain that the user can supply an interval of at least 30 whole seconds to enable checkpoints or remove the explicit limit to leave checkpoints disabled.

## 102 · Fixed checkpoint scheduling

Schedule periodic checkpoints at fixed multiples of the configured interval from the instant recording successfully begins. Use the in-game monotonic recording clock under §44.

1. **Clock.** Count simulation pauses, hitches, and loading delays. Mission time, time compression, and writer completion times leave the schedule unchanged. Track gaps and observed measurement coverage separately.
2. **Cutoff.** While sampling in Armed or Tail, seal a due checkpoint at the first applicable recorder update at or after its deadline. Preserve the scheduled time, actual cutoff, and scheduling delay in checkpoint metadata.
3. **Stalls.** If several deadlines pass before the next update, count all earlier missed intervals as skipped and attempt only the latest due checkpoint. Preserve the scheduled sequence numbers and gaps under §98.
4. **Busy writer.** If the writer is busy, skip and count the due checkpoint. Never queue catch-up writes. Apply the aggregate I/O limits under §31 and count only successful publications toward the limit under §100.
5. **Termination.** When a checkpoint deadline coincides with the recording cutoff, ending the recording takes precedence. Start no new checkpoint at the cutoff. Allow a previously sealed checkpoint to finish under §§23–24, 26, and 44.

Example with a 60-second interval and a stall from 290 to 375 seconds

| Elapsed seconds | Result |
|---:|---|
| 60 | Seal `0001`. |
| 120 | Seal `0002`. |
| 180 | The writer is still busy. Count `0003` as skipped. |
| 240 | Seal `0004`. |
| 375 | Count `0005` (due at 300) as skipped. With the writer available, seal `0006` (due at 360) at 375, recording a 15-second delay. |
| 420 | Seal `0007` on the original schedule. |

## 103 · Checkpoint name and destination locking

The first checkpoint attempt begins when the recorder commits to writing the checkpoint and seals its snapshot for publication. Apply the same rules to Manual Control and External Control.

1. **Before sealing.** A skipped checkpoint under §102 leaves existing lock states unchanged. Validate the destination and the §05 path budget before locking.
2. **First attempt.** Lock the applicable session and capture names and destinations as part of sealing the first checkpoint. If no checkpoint has been attempted, the first final export attempt establishes the locks. Freezing alone leaves an unlocked capture name editable during frozen review.
3. **Failures and retries.** Keep the locks even if serialization, directory creation, writing, or publication fails. Preserve the established destinations across subsequent checkpoints, final export, and retries under §§35 and 98.
4. **Lifetimes.** The session name and folder stay locked for the remainder of the enabled session. The capture name stays locked for the remainder of that capture's lifecycle. Finish, Cancel, and Discard clear the capture name and preserve the session lock. A new capture starts with its own editable name.
5. **Visibility.** Immediately reflect the lock state in the in-game interface and applicable CLI reporting. Use the §05 lock icon and explanatory tooltip.

## 104 · Terminal outcome file placement

Keep at most one supplementary `<capture_ref>.outcome.json` per capture in the session directory. Omit the optional capture description from its filename. The same placement applies to checkpoint-only recordings, ZIP exports, and uncompressed exports.

Example session with a supplementary outcome file

```text
Captures/
└── S0042_20261214-143000_AGI_Investigation/
    ├── S0042-C0001_Baseline.zip
    ├── S0042-C0001.annotations.json
    ├── S0042-C0001.outcome.json
    └── S0042-C0001.checkpoints/
        ├── 0001/
        └── 0002/
```

1. **Identity.** Require matching session and capture GUIDs before applying the file's contents. Use the outcome evidence described in §34.
2. **Publication.** Apply the existing same-filesystem staging and atomic publication conventions under §03. Never create a capture directory solely to record an outcome when no published recording data exists.
3. **Independence.** Keep the file separate from original captures, checkpoints, annotations, and their checksums under §§35 and 40. Leave those files unchanged.
4. **Inspection.** Support inspection and validation without the supplementary file. Its absence alone never establishes interruption.
5. **When to write.** Apply §105 to decide when a supplementary record is needed and §106 if writing or updating it fails.

## 105 · Terminal outcome file publication rules

Write or update the §104 file only when published recording data exists and the relevant outcome changes in a way the published manifest cannot adequately describe.

| Event | Published data | Supplementary outcome |
|---|---|---|
| Successful final export or Finish | Final export | No additional record required. |
| Freeze without immediate export | Completed checkpoints | `completed` with the known recording cutoff. |
| Failed final export after sampling ends | Completed checkpoints | `completed` with the final publication failure recorded separately. |
| Cancel | Completed checkpoints | `cancelled`. |
| Discard | Completed checkpoints, a final export, or both | `discarded`. |
| Confirmed interruption while sampling | Completed checkpoints | `interrupted` when writing remains possible. |
| Any termination | No published recording data | No outcome file. |

1. **Completion and availability.** Preserve recording completion, the last recoverable checkpoint, and final publication status separately under §34. A recording frozen at 20 minutes with a last completed checkpoint at 18 minutes can report completion at 20 minutes while recoverable measurements extend only through the 18-minute cutoff.
2. **Later evidence.** A later successful final export's manifest supersedes earlier checkpoint-only completion evidence. A subsequent explicit Discard establishes `discarded` even when the final export remains available. Preserve the original files under §104.
3. **Interruption.** Game disappearance or a missing final export alone cannot establish interruption. A crashed or forcibly terminated process has no obligation to produce an outcome file. Keep offline inspection and validation read-only.
4. **Command outcomes.** Keep the recording outcome distinct from the CLI command outcome. Under §§46 and 82, an interrupted Run can report `failed` even when its partial recording was successfully saved, validated, and released.

## 106 · Terminal outcome file write failures

Treat a failure to create or update `<capture_ref>.outcome.json` as a supplementary warning. Preserve the actual recording outcome, command result, and applicable CLI exit code under §§48–50.

1. **Recorder lifecycle.** Never reverse a completed operation or prevent recorder cleanup because the supplementary write failed. Preserve existing recordings, checkpoints, annotations, and any previously published outcome file.
2. **Reporting.** Report the problem through the in-game interface, applicable CLI output, and bounded diagnostic logging under §31. Warn that historical outcome information may be incomplete or outdated.
3. **Diagnostics.** Use `outcome_write_failed` in the `warnings` array under §90. This supplementary identifier leaves the 64 primary reason codes unchanged. Preserve the underlying failure reason and any available native error information under §§80–81 and 91.
4. **Later writes.** Make no automatic background retries. A subsequent qualifying outcome transition under §105 can publish updated evidence.
5. **Offline inspection.** Report only what the available evidence establishes. A missing or outdated outcome file alone cannot establish an interruption or a later state change.

| Operation when the supplementary write fails | CLI outcome | Exit code | Warning |
|---|---|---:|---|
| Successful Cancel, Discard, or Freeze | `succeeded` | 0 | `outcome_write_failed` |
| Final export failed because the disk was full | `failed` with primary reason `disk_full` | 16 | `outcome_write_failed` |

## 107 · Imported recording histories

When allocating a new session number, treat credible sequential session references in the managed capture library as occupied regardless of which installation created them.

1. **Allocation.** Under §04, allocate above the highest credible number established by `state.json`, `state.json.bak`, and recognized recording history in the managed library. Preserve any identity already assigned to a live session under §§69–70. Exclude legacy GUID-only and temporary `TMP-` identities from sequential allocation.
2. **Preservation.** Keep imported session and capture references, GUIDs, names, and original measurements intact. Never automatically rename, move, rewrite, or renumber imported recordings.
3. **Copies and collisions.** Group matching copies by authoritative GUIDs under §§32–35. Keep distinct recordings with conflicting short references separate. Flag ambiguity and require an unambiguous selection under §§33 and 87.
4. **Inspection.** Reading a recording through `--root` or `--path` never advances the local counter or changes the configured library. Apply the existing read-only inspection rules under §§32–33.

For example, if the last local reservation is `S0042` and a session copied into the managed library establishes `S0150` as the highest credible reference, the next reservation is `S0151`. If the same session is only inspected outside the managed library and the local history is otherwise unchanged, the next reservation is `S0043`.

## 108 · Contradictory allocation evidence

Treat every credible session number as occupied and allocate above the highest credible number under §§04 and 107. Resolve a discrepancy automatically when Sounding can establish a safe next number.

| Evidence | Effect on sequential allocation |
|---|---|
| Valid `state.json` or `state.json.bak` | Count the highest reservation established by either file. |
| Recognizable top-level session directory following §03 | Count its session number, even when the directory is empty. |
| Valid session reference in a recognized capture or checkpoint manifest | Count the manifest's session number. |
| Legacy GUID-only or temporary `TMP-` identity | Exclude from sequential allocation. |
| Arbitrary directory containing a session-like number | Ignore the number. |
| Malformed or unparseable numerical reference | Ignore that reference. |
| Changed descriptive suffix with matching identity | No effect on allocation. |

1. **Conflicts.** If the directory and manifest identify different credible session numbers, reserve both. Preserve distinct GUIDs sharing a short reference and require unambiguous selection under §§33 and 107.
2. **Recovery.** Never decrease the highest credible reservation because recordings were removed. Reconstruct allocation state only. Leave recording files unchanged and keep reconciliation outside measured callbacks under §04.
3. **Reporting.** Report discrepancies in the in-game interface, Doctor, and applicable CLI diagnostics. Require no manual intervention when a safe next number can be established.

For example, valid primary and backup reservations of 142 and 147, a recognized `S0150` session directory, and a recognized manifest identifying `S0120` in that directory yield `S0151` as the next reservation. Report the discrepancies and preserve both recorded identities.

## 109 · Unsafe session number allocation

Recover automatically when the evidence under §§04 and 107–108 supports a safe reservation. Block new persistent session number allocation when a safe reservation cannot be established.

| Condition | Behavior |
|---|---|
| Primary state missing or corrupted and a valid backup available | Reconcile the backup with recording history. |
| Both state files missing and recognizable history available | Reconstruct allocation state from history. |
| Both state files missing and no recorded history | Start at `S0001`. |
| Both state files corrupted and recognizable history available | Reconstruct allocation state from history and warn. |
| Both state files corrupted and no credible allocation evidence | Block persistent allocation. |
| Unsupported newer state schema | Preserve the file and block persistent allocation. |
| Individual damaged capture in a recognizable session directory | Reserve the directory's session number and warn. |
| Required allocation evidence inaccessible | Block persistent allocation. |
| Unable to coordinate simultaneous allocators | Block persistent allocation. |
| Unable to persist a reservation safely | Block persistent allocation. |
| Session counter exhausted | Block persistent allocation without wrapping. |

1. **Manual Control.** When a new persistent session number cannot be assigned safely, allow manual recording with a visible warning and a temporary `TMP-` identity under §69.
2. **External Control.** Reject Start or Run when it requires an unavailable persistent allocation. Use `session_allocation_unavailable` under §84. Preserve the more specific reason and applicable exit code for a confirmed underlying filesystem failure under §80.
3. **Existing sessions.** Retain already assigned identities and apply §70 to persisted or uncertain reservations.
4. **Diagnosis.** Have Doctor explain the problem and recommend corrective action. Preserve existing recordings and retain offline inspection wherever possible.
5. **Preservation.** Exclude automatic deletion of damaged state files and automatic downgrading of newer schemas from v1. Apply §06 to compatible additive changes.

## 110 · Cross-platform path length measurement

Apply a Sounding portability budget of **240 UTF-16 code units** to each complete absolute path generated on Windows and Linux/Proton. Apply native compatibility checks independently.

1. **Counting.** Include the installation or storage root, directory separators, directory names, filenames, and extensions. Account for expanded identifiers and checkpoint sequence numbers.
2. **Coverage.** Check published files, temporary files, staging directories and their contents, control and client files, checkpoints, annotations, and supplementary outcome files. For compressed captures, check both the ZIP path and the equivalent extracted paths under §35.
3. **Platform compatibility.** Check the actual destination against native path, component, and encoding limits, including UTF-8 byte limits where applicable. Under Proton, account for both Windows-facing and Linux-facing paths wherever available. Verify both platforms during qualification.
4. **Names.** Measure session and capture names in user-perceived characters under §05. Allow up to 64 for display and metadata and up to 32 for each optional filesystem suffix. Preserve complete user-perceived characters during shortening and keep the full validated names in metadata. Apply §103 before locking destinations.
5. **Existing data.** Allow inspection of existing paths longer than Sounding's generation budget whenever the underlying filesystem supports access.
6. **Diagnostics.** Use `path_budget_exceeded` when the generated path cannot meet Sounding's budget after shortening. Reserve `path_too_long` for an actual operating system or filesystem rejection under §§80 and 84.

## 111 · Filename shortening priority

When a complete generated path exceeds the §110 budget, shorten the optional session suffix first while its destination remains unlocked. Shorten the optional capture suffix next if necessary.

1. **Locked destinations.** Once the session directory is locked under §103, shorten only the optional suffix of a new, unlocked capture. Preserve all established destinations across subsequent writes and retries.
2. **Component limits.** When an individual filesystem component exceeds its native limit, shorten that component's optional suffix directly. Preserve the existing locks.
3. **Truncation.** Remove whole user-perceived characters from the end and trim trailing separators. If necessary, remove the entire optional suffix, including its preceding separator. Never shorten identifiers, timestamps, extensions, or required filenames.
4. **Metadata and preview.** Preserve the full validated descriptions in metadata and display the actual shortened destination in the interface under §05.
5. **Failure.** Report `path_budget_exceeded` if the required path still cannot fit after permitted shortening. Apply §§80 and 84 to actual filesystem rejections.

For example, if an unlocked path needs eight fewer UTF-16 code units, shortening `S0042_20261214-143000_AGI_Testing/` to `S0042_20261214-143000_AGI/` keeps `S0042-C0001_Baseline.zip` intact. The full session name remains in metadata.

## 112 · Capture storage location changes

Keep `BepInEx/Sounding/Captures/` as the default capture root. Use the same effective capture root for Manual Control and External Control. Configurable storage remains M4 Options work under §11.

1. **Before the first recording.** Validate a newly selected destination before saving it. While the enabled session has never recorded, apply a saved change immediately.
2. **First successful recording.** Fix the effective capture root when the session's first recording successfully begins. Keep that root for the rest of the enabled session, including after Finish, Cancel, or Discard. Session and capture descriptions remain editable until their respective publication locks under §103.
3. **Later changes.** Allow a different validated root to be saved while the current session retains its effective root. Apply the change when the next Sounding session begins. Display both configured and effective destinations when they differ and explain when the change takes effect.
4. **Preservation.** Never automatically move, copy, or delete existing recordings. Keep installation state, controller identities, pending requests, and External Control files in their existing locations under §§03 and 58–59.
5. **Inspection.** Preserve the read-only, per-invocation behavior of `--root` and `--path` under §§32–33 and 107. Neither selector changes the configured or effective recording destination.

## 113 · Unavailable capture storage

Preserve the configured and effective capture roots under §112. Never silently redirect output or automatically reset the configured root. Distinguish a known unavailable destination from a capture directory that has never needed creation under §03.

| Situation | Behavior |
|---|---|
| Destination known to be unavailable before manual recording | Allow recording with a prominent warning that saving may be impossible. Apply §109 if session allocation is also unavailable. |
| Destination known to be unavailable before Start or Run | Reject the command before arming. Report the applicable error and corrective guidance under §§80 and 84. |
| Access lost during recording | Continue sampling and preserve in-memory measurements. |
| Checkpoint publication fails | Report and count the failure separately from skips and successful publications. Continue recording and attempt subsequent scheduled checkpoints under §§100 and 102. |
| Final export fails | Preserve the Frozen recording, ownership, identity, and destination under §§24 and 47. |
| Access restored after a confirmed export failure | Allow an explicit export retry using the original destination. Preserve existing replay and recovery rules. |

1. **Detection and reporting.** Avoid recurring filesystem availability checks during recording. Preserve specific filesystem errors and available native diagnostic information under §§80 and 91. Doctor should identify the storage problem and recommend corrective action under §41.
2. **Release.** Keep Cancel available for active recordings and Discard for Frozen recordings, subject to the existing state, ownership, and confirmation rules under §§26–27. Preserve published files.
3. **Recovery limitation.** Unsaved measurements can be lost if access cannot be restored before the in-memory recording is released or the session ends. See §11 for the deferred alternative destination idea.

## 114 · Discovery across capture roots

Search the following distinct locations on demand when listing or inspecting recordings without an explicit location under §§32–33.

| Location | Default discovery |
|---|---|
| Configured capture root | Include. |
| Current session's effective root | Include when known and different from the configured root under §112. |
| Original default `BepInEx/Sounding/Captures/` | Include even after a custom destination has been selected. |
| Recognized legacy `PerformanceAnalyzer/Captures/` locations | Include. |
| Other previously configured custom locations or arbitrary external libraries | Require explicit selection. |

1. **Combined results.** Search each distinct location once. Combine results into one chronological listing using recorded timestamps. Group matching copies by authoritative GUIDs. Preserve conflicting identities and apply the ambiguity and selection rules under §§32–35 and 87.
2. **Missing or inaccessible locations.** Skip nonexistent default and legacy directories without creating them. Warn about inaccessible known locations and mark results incomplete. Preserve the §32 error for an inaccessible root explicitly requested by the user.
3. **Explicit selection.** Use `--root` for one library or `--path` for one published item where supported under §33. Keep discovery read-only and independent of session number allocation under §107.
4. **Scope.** Avoid background scanning and persistent indexing in v1. See §11 for possible future management of multiple recording libraries.

## 115 · Automatic scenario detection and fallback

At capture start, display the most specific reliably established game context available. Apply the same rules to Manual Control, Start, and Run under §§05, 15, and 45.

| Condition | Display |
|---|---|
| Explicit user override | The supplied description, such as `AGI Benchmark 3`. |
| Known scenario title | Actual scenario title. |
| Known campaign mission title | Actual mission title. |
| Confirmed campaign mission without a known title | `Campaign mission` |
| Confirmed standalone scenario without a known title | `Scenario` |
| Confirmed mission editor | `Mission editor` |
| Confirmed main menu | `Main menu` |
| Confirmed loading state | `Loading` |
| Automatic detection disabled | `Detection disabled` |
| Insufficient information | `Unknown` |

1. **Title and override.** Prefer the game's localized display title when reliably available. A manual override takes display precedence. Preserve the original detected information separately.
2. **Representation.** Distinguish an unavailable title from an unidentified game context. Keep machine-readable context and detection status separate from display text. Use JSON `null` for an unavailable actual title.
3. **Evidence and privacy.** Never infer the scenario from filesystem paths, save filenames, or unrelated window titles. Investigate and verify the availability and reliability of each game context during implementation.
4. **Recording.** Keep detection outside measured callbacks. Detection failure must never prevent recording.

## 116 · Scenario transitions during recording

Preserve the original detected scenario throughout the recording, track the latest confirmed context and cumulative transition count, and record individual confirmed transitions as automatic markers.

1. **Context and overrides.** Preserve any explicit user override independently of subsequent transitions. A temporary detection failure does not establish a transition. Treat a newly available title for an already identified scenario as improved metadata without incrementing the transition count.
2. **Transition evidence.** Include the previous context, new context, elapsed recording time, and applicable segment information in each transition marker. Use the bounded automatic event storage under §16. Keep the latest confirmed context and cumulative count independently of marker rollover.
3. **Continuity.** Preserve existing segment boundaries for scene changes and mission clock resets. Avoid duplicate boundaries for the same event. Allow active investigation phases to continue across transitions under §§18–20. Continue recording subject to the existing cutoff and freeze rules.
4. **Checkpoints.** Preserve context, cumulative counts, and retained transition markers through each checkpoint's sealed cutoff under §97. Later changes leave earlier snapshots unchanged.
5. **Detection.** Perform no additional scenario detection when automatic detection is disabled. Keep detection outside measured callbacks under §115. Verify which transitions the game exposes reliably during implementation.

Example with five confirmed transitions

| Elapsed time (minutes and seconds) | Detected context | Cumulative transitions |
|---|---|---:|
| 00:00 | Main menu | 0 |
| 00:15 | Loading | 1 |
| 00:32 | Scenario A | 2 |
| 12:40 | Main menu | 3 |
| 13:05 | Loading | 4 |
| 13:22 | Scenario B | 5 |

The summary retains Main menu as the initial context, Scenario B as the latest confirmed context, and a transition count of five.

## 117 · Manual takeover evidence

Apply the following rules at the actual transfer of ownership after confirmation under §08.

1. **While sampling.** In Armed or Tail, insert one automatic takeover marker at the transfer time under §16. Preserve the recording, active phases, existing samples, and applicable cutoff.
2. **Checkpoint in progress.** Leave the sealed checkpoint snapshot untouched. While sampling continues, record the marker in the live recording so it is eligible for subsequent checkpoints and the final export under §97.
3. **After sampling ends.** In Closing, Frozen, or Writing, preserve the sealed recording. Never backdate a marker, modify an in-progress export, rewrite a published recording, or recalculate its checksums to add takeover evidence.
4. **Live information.** Retain one record per transferred capture containing the transfer timestamp, previous controller identity, and recorder state at transfer. Show it in `status --verbose` and the corresponding JSON output under §29. Clear it when the capture is released.
5. **Diagnostic logging.** Write one concise log entry for each confirmed transfer in any recorder state. Include the session and capture references, transfer time, previous controller identity, and recorder state at transfer.
6. **Ownership and recovery.** Advance `state_revision` under §53 and publish the ownership change under §09. Preserve writer protections and request recovery information. Reject further external mutations of the capture and keep read-only inspection available.
7. **Persistence.** Add no files. Keep takeover evidence separate from annotations and terminal outcome files under §§104–105. A transfer alone establishes no recording outcome. After sampling ends, the log may be the only persistent evidence of a subsequent transfer.
