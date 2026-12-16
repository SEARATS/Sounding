# Investigation phases in schema 2.0

[Task 2.2.1c](investigation-tasks.md#138--task-221c--phase-export-checkpointing-and-recovery) · [Checkpoint files](storage.md#97--checkpoint-contents) · [Writer](../../src/Sounding/PhaseTable.cs) · [Format fixture](../../tests/Sounding.Tests/PhaseTableFixture.cs)

From build `0.2.14.1`, `phases.csv` has one row per accepted Begin in opening order, through the same sealed cutoff as the manifest and markers. The manifest’s `phase_count` equals the number of data rows. A recording with no phases has only the header. Checkpoints, final directories, and final ZIP entries use the same columns and include the file in `checksums.sha256`. Read each snapshot independently. Adding rows from earlier checkpoints would count the same observations again.

Earlier schema 2.0 writers reserved the first nine columns through `state` and wrote only that header. Readers accept this historical form without `phase_count`. It contains no phase evidence. Schemas 1.0 and 1.1 require no phase table.

## Column order

The 299 columns appear in the following order. Within each group, read the tables below from top to bottom and the names within each row from left to right. Concatenate each prefix and suffix literally.

| Columns | Group | Prefix |
|---|---|---|
| 1–19 | Phase and boundaries | None |
| 20–27 | Begin bookmark | `start_` |
| 28–35 | End bookmark | `end_` |
| 36–59 | Inclusive timing and pacing | `inclusive_` |
| 60–167 | Inclusive memory | `inclusive_` plus each metric and `_` |
| 168–191 | Exclusive timing and pacing | `exclusive_` |
| 192–299 | Exclusive memory | `exclusive_` plus each metric and `_` |

The writer uses UTF-8 without a BOM, commas, and CRLF line endings. Numbers use invariant formatting and round-trip precision for floating-point values. An empty numeric cell means unavailable. Zero is a measured value or count. Monotonic timestamps use the capture clock. Divide tick differences by the manifest’s `frequency_hz` to obtain seconds.

## Phase and boundaries

| Columns in order | Meaning |
|---|---|
| `phase_id`, `parent_id`, `depth` | Sequential capture-local ID from `P0001` through `P0256`, enclosing phase ID, and depth from 1 to 8. Roots have no parent. Labels may repeat. |
| `label`, `category`, `note` | Begin label, category, and opening note. |
| `start_ticks`, `end_ticks`, `state` | Applied Begin, effective endpoint if known, and stored lifecycle state. |
| `end_note` | Separate closing note from an explicit End. |
| `start_segment`, `end_segment` | Segment numbers at Begin and the effective endpoint. |
| `start_marker_ref`, `end_marker_ref` | Begin and explicit End bookmark references, preserved even after the corresponding marker rows roll over. |
| `through_ticks`, `through_segment` | Last boundary covered by this summary. For an active phase this is the checkpoint cutoff. For a closed phase it is the effective endpoint. |
| `cutoff_reason` | `Stopped` or `TailElapsed` for truncation, otherwise blank. |
| `start_elapsed_seconds`, `end_elapsed_seconds` | Seconds from capture start to Begin and the effective endpoint. |

As in `markers.csv`, the writer quotes labels, categories, and notes, doubling embedded double quotes. It prepends one apostrophe when the text starts with a literal apostrophe or when the first non-whitespace character is `=`, `+`, `-`, or `@`. Remove one leading protection apostrophe after decoding the CSV field.

| Stored state | Effective endpoint | End bookmark, context, and note |
|---|---|---|
| `Active` | End ticks, segment, and elapsed seconds are blank. | Absent |
| `Completed` | Applied End | Explicit End |
| `Truncated` | Known recording cutoff | Absent |

[Recovery](investigation-tasks.md#recovery-distinctions) can present `Interrupted` or `Incomplete` without changing the saved rows. A later recording outcome does not extend a checkpoint’s measurement interval.

## Bookmark context

Apply these suffixes first to `start_`, then to `end_`. Leave unavailable values blank. A truncation has an effective endpoint but no End bookmark.

| Suffixes in order | Meaning |
|---|---|
| `origin`, `frame` | `manual` or `external`, and the latest retained frame ID in the current segment at application. |
| `created_at`, `received_at`, `applied_at` | Request creation, receipt, and application timestamps with UTC offsets. Manual bookmarks omit the first two. |
| `mission_status`, `mission_seconds`, `requested_compression` | Mission clock status, simulation time in seconds, and requested time multiplier at the bookmark. |

## Timing and pacing

Each scope starts with the following 24 suffixes. The [inclusive scope](controls.md#20--phase-statistical-accounting) includes all descendants. Exclusive covers the intervals when the phase was innermost. A valid frame belongs to a phase when its end tick is in `(start_ticks, through_ticks]`. A frame crossing a boundary contributes its entire duration to its owning scope. Coverage counts only time inside the scope.

| Suffixes in order | Meaning |
|---|---|
| `elapsed_ticks`, `observed_ticks`, `gap_ticks` | Elapsed scope duration, sum of valid frame durations, and elapsed time without frame coverage. A crossing frame can make observed ticks differ from elapsed ticks minus gaps. |
| `segments`, `coverage` | Segment count and fraction of elapsed ticks covered by frames. Coverage is blank for zero elapsed time. |
| `frames`, `fps`, `mean_ticks`, `minimum_ticks`, `maximum_ticks` | Valid frame count, frames per observed second, and mean, shortest, and longest frame durations. |
| `hitches`, `hitches_per_minute` | Count of frames lasting at least 50 ms and rate per observed minute. |
| `above_30`, `above_60`, `above_120` | Counts of durations strictly greater than 1/30, 1/60, and 1/120 second, respectively. |
| `percent_30`, `percent_60`, `percent_120` | Corresponding percentages of valid frames on a 0–100 scale. |
| `percentile_scope`, `percentile_count` | `full` for all valid frames, `retained` for a surviving subset, or `unavailable` for no ranks, followed by the number of frames used. |
| `p50_ticks`, `p95_ticks`, `p99_ticks` | Nearest-rank frame durations for the stated population. All three are blank when unavailable. |
| `retained_frames` | Valid frames from this scope still in raw history at seal time. A completed phase can retain full ranks after all of its raw frames roll over. Checkpoints omit the raw table. |

With no valid frames, duration extrema, mean, rates, and budget percentages are blank. Counts remain zero.

## Memory

After each scope’s pacing columns, write all 12 suffixes for each metric before moving to the next. Metric order is `gc_used`, `gc_reserved`, `total_used`, `total_reserved`, `graphics`, `audio`, `collections`, `private_bytes`, and `working_set`. For example, `inclusive_gc_used_first` is the first valid managed usage reading in the phase or its descendants. Values are bytes except for `collections`, which counts generation-zero collections.

| Suffixes in order | Meaning |
|---|---|
| `valid`, `unavailable`, `coverage` | Counts of valid and missing readings and the valid fraction of all attempted readings. Coverage is blank if there were no attempts. |
| `first`, `first_ticks`, `last`, `last_ticks` | First and last valid values, each followed by its observation timestamp. |
| `minimum`, `minimum_ticks`, `maximum`, `maximum_ticks` | Lowest and highest valid values, each followed by the first timestamp at which it occurred. |
| `net_change` | Signed last minus first when at least two valid readings belong to the same segment and comparable interval. Leave blank across excluded child intervals or segment changes. |

With no valid readings, values, timestamps, and net change are blank.
