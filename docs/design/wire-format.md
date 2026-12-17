# Protocol files, CLI JSON, and diagnostics

**Planned v1 behavior and acceptance criteria.** The game and the CLI report results at different levels. Use the matching fields to correlate a single request, then use the CLI outcome and exit code to judge the whole invocation.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [71 · External Control — file identification](#71--external-control--file-identification)
- [72 · External Control — safe quarantine of malformed requests](#72--external-control--safe-quarantine-of-malformed-requests)
- [73 · External Control — common request structure](#73--external-control--common-request-structure)
- [74 · External Control — common response structure](#74--external-control--common-response-structure)
- [75 · External Control — machine-readable reason code rules](#75--external-control--machine-readable-reason-code-rules)
- [76 · External Control — shared rejection reason codes](#76--external-control--shared-rejection-reason-codes)
- [77 · External Control — busy and in-progress reason codes](#77--external-control--busy-and-in-progress-reason-codes)
- [78 · External Control — expiration and timeout reason codes](#78--external-control--expiration-and-timeout-reason-codes)
- [79 · External Control — recovery reason codes](#79--external-control--recovery-reason-codes)
- [80 · External Control — filesystem failure reason codes](#80--external-control--filesystem-failure-reason-codes)
- [81 · External Control — fallback failure reason codes](#81--external-control--fallback-failure-reason-codes)
- [82 · Interruption and termination reason codes](#82--interruption-and-termination-reason-codes)
- [83 · Cancel and Discard confirmation reason codes](#83--cancel-and-discard-confirmation-reason-codes)
- [84 · Start and Run reason codes](#84--start-and-run-reason-codes)
- [85 · Mark and investigation phase reason codes](#85--mark-and-investigation-phase-reason-codes)
- [86 · Publication and recording release reason codes](#86--publication-and-recording-release-reason-codes)
- [87 · Inspection and validation selection reason codes](#87--inspection-and-validation-selection-reason-codes)
- [88 · Validation reason codes](#88--validation-reason-codes)
- [89 · Live External Control availability reason codes](#89--live-external-control-availability-reason-codes)
- [90 · Structured warnings and errors](#90--structured-warnings-and-errors)
- [91 · Native error information](#91--native-error-information)
- [92 · Common CLI JSON structure](#92--common-cli-json-structure)
- [93 · Shared CLI result groups](#93--shared-cli-result-groups)
- [94 · CLI recorder observations](#94--cli-recorder-observations)
- [95 · Protocol and CLI example assignments](#95--protocol-and-cli-example-assignments)

## 71 · External Control — file identification

Include a top-level `file_type` string alongside `schema_version` in the three External Control JSON file types.

| Location | Required `file_type` |
|---|---|
| `Control/session.json` | `sounding.external_control.session` |
| `Control/request.json` | `sounding.external_control.request` |
| `Control/Responses/<request_guid>.json` | `sounding.external_control.response` |

Example request header

```json
{
  "file_type": "sounding.external_control.request",
  "schema_version": "1.0"
}
```

1. **Recognition.** Require the expected file type and a supported schema version. Accept compatible additive minor revisions under §06. Validate the remaining structure and applicable identities before processing a file.
2. **Protection.** Leave unreadable, incomplete, unrecognized, and incompatible files untouched. Apply §63 to stale handshakes. A recognizable malformed request is eligible for §56 quarantine only when Sounding can also establish that it is safe to move under §72.
3. **Scope.** These identifiers describe the file format. They add no authentication, signatures, or extra files.

## 72 · External Control — safe quarantine of malformed requests

A missing or invalid request GUID does not by itself prevent quarantine. Before moving `Control/request.json`, Sounding must establish all seven conditions.

1. The current instance owns External Control for this installation under §62.
2. The file contains a complete, parseable JSON document.
3. The file has the expected request type and a supported schema version under §71.
4. The request is structurally malformed and cannot be handled through ordinary rejection under §56.
5. No writer is still writing the file.
6. The move is protected against replacement so that only the exact file inspected can be moved.
7. The quarantine destination is unique and cannot overwrite existing evidence.

Move the original file atomically into `Control/Quarantine/` on the same filesystem, preserving its contents. If any condition cannot be established, leave the file untouched and provide corrective guidance through the existing interface, logs, and `sounding-cli doctor`.

Keep ordinary invalid commands, incorrect parameters, and stale requests on the §56 rejection path. Retain quarantined requests for seven days with a maximum of 32 files under the existing housekeeping rules.

## 73 · External Control — common request structure

Include all 12 common fields at the top level of every `Control/request.json`. Group command-specific parameters in the `parameters` object.

| Field | Rule |
|---|---|
| `file_type` | Use `sounding.external_control.request` under §71. |
| `schema_version` | Use the request schema version under §06, initially `"1.0"`. |
| `command` | Use the lowercase command identifier. |
| `request_guid` | Identify this request and preserve the GUID on exact retries. |
| `session_guid` | Identify the intended live session. |
| `controller_guid` | Identify the selected logical controller. |
| `sequence` | Use the shared session sequence under §54. |
| `capture_guid` | Identify the existing target capture, or use JSON `null` when the request targets no existing capture. |
| `expected_state_revision` | Supply the revision observed at target selection for mutations under §53. Use JSON `null` for read-only requests. |
| `created_at` | Record when the request was created. |
| `expires_at` | Record the original admission deadline under §12. |
| `parameters` | Use an object for command-specific parameters and `{}` when there are none. |

For `cancel` and `discard`, send `{"confirmed": true}` in `parameters` only after an affirmative decision for the selected capture. Missing, false, or non-boolean confirmation returns `invalid_parameters`. Freeze and Export take `{}`. A recovery query uses `{}` and the original identity, without repeating the confirmation.

Use ISO 8601 timestamps with the applicable UTC offsets under §51. Preserve the expiration, sequencing, and retry rules in §§12–13 and 54. Recovery queries additionally carry the top-level `original_request` object under §65. Keep CLI-only options such as `--json`, `--verbose`, and `--timeout` out of protocol parameters.

Example request for continuous recording

```json
{
  "file_type": "sounding.external_control.request",
  "schema_version": "1.0",
  "command": "start",
  "request_guid": "4f397f82-6895-4876-8393-8cdf219aa412",
  "session_guid": "7f3a91c2-4b80-4523-a891-f8a036ef6152",
  "controller_guid": "985b4732-9f21-4ce5-a213-37610c4fb637",
  "sequence": 42,
  "capture_guid": null,
  "expected_state_revision": 7,
  "created_at": "2026-12-14T15:30:00-06:00",
  "expires_at": "2026-12-14T15:30:10-06:00",
  "parameters": {
    "name": "Baseline",
    "mode": "continuous",
    "preset": "baseline"
  }
}
```

## 74 · External Control — common response structure

Include all 19 common fields at the top level of every protocol response in `Control/Responses/<request_guid>.json`. Group command-specific data in the `result` object.

| Purpose | Fields |
|---|---|
| File identification | `file_type`, `schema_version` |
| Request matching | `command`, `request_guid`, `session_guid`, `controller_guid`, `sequence`, `capture_guid` |
| Timing and state | `responded_at`, `recorder_state`, `state_revision` |
| Outcome | `outcome`, `reason_code`, `message` |
| Guidance | `guidance`, `recovery_required` |
| Diagnostics | `warnings`, `errors` |
| Command-specific data | `result` |

1. **Matching.** Echo the original request's six matching fields under §§61 and 73. For a successful Start, the top-level `capture_guid` remains `null`. Return the newly allocated capture identity inside `result`.
2. **Representation.** Use the seven outcomes under §48. Use JSON `null` for inapplicable scalar values, empty arrays for absent warnings and errors, and `{}` for an empty result. Use §90 for each entry in the diagnostic arrays.
3. **Recovery.** Recovery responses retain the three additional top-level fields `original_request`, `original_result`, and `recovery_source` under §66. Keep the lookup's own outcome separate from the original command's outcome.
4. **Exit codes.** Omit numerical CLI exit codes from protocol responses. Sounding.Client and the CLI derive the applicable exit code from available evidence under §§49–50.

Example response to the §73 Start request if the recorder state changed before execution

```json
{
  "file_type": "sounding.external_control.response",
  "schema_version": "1.0",
  "command": "start",
  "request_guid": "4f397f82-6895-4876-8393-8cdf219aa412",
  "session_guid": "7f3a91c2-4b80-4523-a891-f8a036ef6152",
  "controller_guid": "985b4732-9f21-4ce5-a213-37610c4fb637",
  "sequence": 42,
  "capture_guid": null,
  "responded_at": "2026-12-14T15:30:00.142-06:00",
  "recorder_state": "idle",
  "state_revision": 9,
  "outcome": "rejected",
  "reason_code": "state_revision_mismatch",
  "message": "The recorder state changed.",
  "guidance": "Check the current status before trying again.",
  "recovery_required": false,
  "warnings": [],
  "errors": [],
  "result": {
    "expected_state_revision": 7
  }
}
```

## 75 · External Control — machine-readable reason code rules

Define reusable reason codes when conditions warrant different explanations or corrective actions. Apply the same meanings across the protocol, Sounding.Client, and CLI output. Preserve the seven outcomes under §48 and the independent exit-code rules under §§49–50.

1. Use stable, lowercase `snake_case` identifiers.
2. Share a reason code across commands whenever its meaning agrees.
3. Report one primary `reason_code` per outcome.
4. Use JSON `null` for ordinary success, including success with nonfatal warnings.
5. Preserve secondary problems in the `warnings` and `errors` arrays.
6. Keep human-readable explanations separate from machine-readable identifiers.
7. Permit additional reason codes in compatible minor schema revisions under §06.
8. Clients must tolerate unfamiliar reason codes while respecting the known outcome.

For example, the §74 rejection identifies `state_revision_mismatch`. The message explains the change, and the guidance gives the next action. For recovery under §66, apply these rules independently to the lookup outcome and the original command's outcome.

## 76 · External Control — shared rejection reason codes

Use these ten shared codes for confirmed rejection of an External Control request. They ordinarily produce the `rejected` outcome and CLI exit code 3. Supply command-specific context through `message`, `guidance`, and `result` under §74.

| Reason code | Meaning |
|---|---|
| `unknown_command` | Sounding does not recognize the requested command. |
| `invalid_parameters` | Required parameters are missing, invalid, or incompatible. |
| `session_mismatch` | The request targets a different session. |
| `capture_mismatch` | The request targets a different capture. |
| `controller_mismatch` | Another external controller owns the recording. |
| `manual_control_active` | The recording is under Manual Control. |
| `sequence_mismatch` | The request has an unexpected sequence number. |
| `request_conflict` | An existing request identity has been reused with different contents. |
| `state_revision_mismatch` | Recorder eligibility changed after the client selected its target. |
| `invalid_recorder_state` | The current recorder state disallows the requested operation. |

1. **Local usage.** Invalid CLI syntax detected locally retains exit code 2.
2. **Exact duplicates.** Apply §§13, 52, and 54 to exact pending or retained duplicates. Preserve the original operation and its outcome.
3. **Expiration.** Confirmed expiration before acceptance retains the `expired` outcome and exit code 5.
4. **Unresolved operations.** Rejection of a retry cannot establish the outcome of an earlier unresolved operation. Apply §§50 and 64 to the original request.

## 77 · External Control — busy and in-progress reason codes

| Reason code | Meaning | Outcome | CLI exit code |
|---|---|---|---:|
| `request_slot_busy` | The shared request slot remained occupied through the five-second wait under §12. | `busy` | 4 |
| `finalization_in_progress` | The recorder is Closing, preventing the requested operation. | `busy` | 4 |
| `export_in_progress` | An existing export prevents an otherwise eligible new operation. | `busy` | 4 |
| `operation_in_progress` | The client stops waiting with confirmation that the original accepted operation is still underway. | `in_progress` | 6 |

1. **New requests.** During final Writing, a new Freeze, Stop, or Export that is otherwise eligible reports `export_in_progress`. Finish, Cancel, and Discard retain their explicit rejection rules under §§25–27 and return `rejected` (3). Preserve the existing command-specific rules for Closing.
2. **Original operation.** An exact duplicate follows the original operation under §§13 and 52. If the original export is confirmed to be continuing when the client stops waiting, return `in_progress` (6). If its status cannot be established, return `unconfirmed` (7) and preserve the pending record.
3. **Recovery contention.** Another client holding the request-specific lock under §67 cannot establish that Sounding accepted or is executing the original mutation. Return `unconfirmed` (7) when the original outcome remains unknown.
4. **Scope.** These codes introduce no queueing, additional automatic retries, or deadline extensions.

## 78 · External Control — expiration and timeout reason codes

| Reason code | Meaning | Outcome | CLI exit code |
|---|---|---|---:|
| `request_expired` | The admission deadline passed and the evidence under §64 establishes that the request was never accepted. | `expired` | 5 |
| `response_timeout` | The client's response deadline passed without sufficient evidence to establish the operation's outcome. | `unconfirmed` | 7 |
| `wait_condition_timeout` | Wait reached its deadline without verifying the requested condition. | `failed` | 8 |

1. **Admission and response.** Elapsed time alone cannot establish nonacceptance. On `response_timeout`, preserve the pending mutation record when applicable and provide recovery guidance under §37. Use the shared reason code across commands and identify the operation through `command`.
2. **Wait.** A condition timeout applies only to Wait under §38. It leaves the recording unaffected and establishes no failure of the underlying operation.
3. **Other deadlines.** Keep `operation_in_progress` (6) when the original accepted operation is confirmed to be continuing. Keep `request_slot_busy` (4) when the five-second wait for an occupied request slot elapses under §§12 and 77.

## 79 · External Control — recovery reason codes

Use these four codes when Recover cannot establish the original operation's outcome. In each case, report `unconfirmed`, return exit code 7, and preserve the pending record.

| Reason code | Meaning |
|---|---|
| `request_in_use` | Another client holds the request-specific lock under §67. |
| `session_changed` | The original session ended or was replaced, and no retained response establishes the original outcome. |
| `insufficient_evidence` | The available information cannot establish whether the operation was accepted or completed. |
| `conflicting_evidence` | Available records contradict one another and prevent reliable recovery. |

1. **Nothing pending.** Return `succeeded` with a null `reason_code` and exit code 0.
2. **Established result.** Preserve the original reason code and applicable exit code when recovery establishes the original outcome, including from a validated retained reply after a session change. Keep the lookup's own result separate under §66.
3. **Continuing work and timeout.** Use `operation_in_progress` (6) for confirmed continuing work. Use `response_timeout` (7) when a recovery response deadline passes and the original outcome remains unknown. Preserve the pending record in both cases.
4. **Session identity.** Use `session_changed` for unresolved recovery after the original session ends or changes. Keep `session_mismatch` under §76 for a confirmed rejection of a request targeting a different session.

## 80 · External Control — filesystem failure reason codes

When a confirmed filesystem error establishes that the operation failed, ordinarily report `failed` and CLI exit code 16 under §§49–50. Use these shared reason codes across commands.

| Reason code | Meaning |
|---|---|
| `disk_full` | Available storage space is insufficient. |
| `permission_denied` | The operating system denied the required access. |
| `path_not_found` | A required file or directory could not be located. |
| `path_too_long` | The operating system or filesystem rejected the path length. |
| `file_in_use` | A file lock or sharing violation prevented the operation. |
| `io_error` | A filesystem I/O failure is confirmed, but no more specific cause can be established. |

1. **Diagnostics.** Preserve the original native error code and diagnostic information when available. Keep the shared codes portable across Windows and Linux. Distinguish an operating system or filesystem path rejection from Sounding's own path budget of 240 UTF-16 code units under §§05 and 110.
2. **Communication.** Keep the transient communication retry rules under §13. If an error prevents reading a response and the original outcome remains unknown, preserve the filesystem error as a secondary diagnostic, report `unconfirmed` (7), and retain the pending mutation record.
3. **Successful workaround.** If a workaround succeeds, report success with a null primary reason code and record the filesystem problem as a warning under §§49 and 75. Preserve the existing strict validation rule in §39.
4. **Export failure.** Preserve the Frozen recording, ownership, identity, and destination under §§24 and 47. A new explicit Stop or Export can retry publication. An exact replay retrieves the original result.

## 81 · External Control — fallback failure reason codes

Use a fallback reason only when no more specific reason applies. The exit codes below follow §§49–50. Sounding.Client and the CLI derive them from the evidence under §74.

| Reason code | Meaning | CLI exit code |
|---|---|---:|
| `command_failed` | Expected, confirmed command failure without a more specific classification. | 1 |
| `unknown_source_error` | Unexpected but handled error whose source cannot be identified. | 10 |
| `plugin_error` | Sounding plugin error. | 11 |
| `client_error` | Sounding CLI or client library error. | 12 |
| `dependency_error` | Keel, BepInEx, HarmonyX, or another modding dependency error. | 13 |
| `game_error` | Sea Power or Unity error affecting Sounding. | 14 |
| `runtime_error` | .NET, Mono, Wine, Proton, or another runtime or compatibility layer error. | 15 |
| `os_error` | Operating system or system resource error. | 16 |
| `unclassified_error` | Final fallback for an error outside all defined classifications. | 99 |

1. **Specificity.** A confirmed disk-full failure retains `disk_full` (16) under §80. Use `os_error` (16) when the operating system is the established source and no more specific reason applies.
2. **Attribution.** Attribute an error to its established source even when another component catches it. Preserve available native error information and diagnostic details.
3. **Evidence and precedence.** A lost connection or missing response alone cannot establish the underlying cause. Preserve the existing exit-code precedence and recovery rules, including confirmed continuing work (6) and unresolved outcomes (7).

## 82 · Interruption and termination reason codes

| Reason code | Meaning | Command outcome | CLI exit code |
|---|---|---|---:|
| `user_interrupted` | Sounding handled a user interruption such as Ctrl+C. | `failed` | 9 |
| `external_interruption` | A confirmed external signal or system event interrupted the operation while the CLI survived. | `failed` | 17 |

1. **Wait.** A handled Ctrl+C ends the wait with `user_interrupted` (9). Leave any recording unchanged.
2. **Run.** When a handled Ctrl+C shortens the recording, the requested duration was not completed. Report Run as `failed` with `user_interrupted` (9) even when the partial recording is saved, validated, and released successfully under §46. Report the requested and actual durations, publication, validation, release, and recording availability independently in text and JSON.
3. **Precedence.** If subsequent work fails or remains uncertain, apply §50 and retain the interruption details. For example, a confirmed disk-full failure during publication takes precedence with `disk_full` (16). A lost connection alone cannot establish external termination. Return `unconfirmed` (7) when the original outcome remains unknown.
4. **Native termination.** Preserve observed signal names, signal numbers, native termination codes, and affected processes where available under §49. Retain Linux signal conventions and Windows native status reporting. If the CLI itself is forcibly terminated, preserve the observed native termination status through the observing process where available. Forced termination can prevent final JSON output.

## 83 · Cancel and Discard confirmation reason codes

Apply these rules locally in the CLI for Cancel (§26) and Discard (§27). Add two confirmation codes and reuse `user_interrupted` under §82.

| Reason code | Condition | Outcome | CLI exit code |
|---|---|---|---:|
| `confirmation_required` | A non-interactive invocation, including `--json`, omits the required `--yes` argument. | `rejected` | 2 |
| `confirmation_declined` | The user answers No or accepts the default No. | `rejected` | 3 |
| `user_interrupted` | The CLI handles Ctrl+C during confirmation. | `failed` | 9 |

1. **Local handling.** In all three cases, submit no mutating request and create no pending mutation record. Preserve the recording, ownership, annotations, and existing files.
2. **User feedback.** Report a declined confirmation as a normal user decision. Explain plainly that the requested action was skipped. For a missing `--yes` in non-interactive use, return immediately without prompting.
3. **Affirmative confirmation.** After a Yes response or an explicit `--yes`, retain all checks on the pinned target, ownership, state, and eligibility before applying the action.

## 84 · Start and Run reason codes

Share these five reasons between Start (§15) and Run (§45) where applicable. During pre-execution validation, they ordinarily produce `rejected` and CLI exit code 3.

| Reason code | Meaning |
|---|---|
| `recorder_not_ready` | External Control is responsive, but recording initialization prerequisites are unavailable. |
| `preset_unavailable` | Sounding recognizes the requested preset, but it is unavailable in the current build or environment. |
| `session_name_locked` | The requested session name differs from the name locked by the first export or checkpoint attempt. |
| `session_allocation_unavailable` | Sounding cannot safely allocate a persistent session number. |
| `path_budget_exceeded` | The generated path cannot fit Sounding's budget of 240 UTF-16 code units even after shortening optional suffixes. |

1. **Validation.** Keep the existing CLI usage and `invalid_parameters` rules for invalid arguments. If an existing recording blocks Start, use `invalid_recorder_state` under §76. Run remains continuous-only in v1.
2. **Measurements.** Warn about unavailable optional measurements when recording can proceed. Apply §75 to successful results with warnings.
3. **Allocation and storage.** Preserve the temporary manual identity fallback under §69. A confirmed underlying filesystem failure retains its more specific reason and applicable exit code under §80.
4. **Path budget.** Reuse `path_budget_exceeded` in other commands that generate output paths. Reserve `path_too_long` for an actual operating system or filesystem rejection.

## 85 · Mark and investigation phase reason codes

Use these four reasons for rejected phase operations under §§17–19. Each produces `rejected` and CLI exit code 3.

| Reason code | Meaning |
|---|---|
| `phase_depth_limit` | Beginning another phase would exceed eight levels of nesting. |
| `phase_capacity_reached` | The capture has reached its retention limit of 256 phase records. |
| `no_active_phase` | An End request was issued with no active phase. |
| `phase_mismatch` | The requested ID or label does not match the innermost active phase. This includes attempts to close an outer phase. |

1. **Argument validation.** Keep the existing argument validation rules for missing Begin labels, invalid text lengths, and incompatible parameters.
2. **Precedence.** When a Begin request encounters both limits, report `phase_capacity_reached`. Closing an active phase reduces nesting depth but cannot restore capacity.
3. **Preservation.** Rejections leave the phase hierarchy intact and consume no phase or marker numbers. Ordinary bookmarks remain available at either phase limit.
4. **Bookmark retention.** Rollover is normal behavior. Count bookmark and automatic event overwrites independently under §16. Add no bookmark-specific error codes in v1.

## 86 · Publication and recording release reason codes

Share these four codes across Stop, Export, Finish, and Run where applicable under §§24–25 and 46–47.

| Reason code | Meaning | Outcome | CLI exit code |
|---|---|---|---:|
| `publication_required` | Finish requires a successfully published recording. | `rejected` | 3 |
| `unsaved_annotations` | Unsaved annotation changes prevent release. | `rejected` | 3 |
| `publication_moved` | Reliable evidence positively identifies the previously published recording at another location. | `failed` | 1 |
| `publication_mismatch` | The existing publication's identity differs from the expected recording. | `failed` | 1 |

1. **Missing or moved output.** When the original publication is confirmed missing at its recorded location and relocation is unverified, use `path_not_found` (16). Require positive evidence before reporting `publication_moved`. Do not automatically search the entire filesystem.
2. **Storage and annotations.** Preserve more specific filesystem errors under §80 when publication or annotation saving fails. Report an annotation save failure separately from a successful recording export.
3. **Preservation.** Never recreate, overwrite, or automatically relocate an existing publication in response to these conditions. Preserve the Frozen recording and ownership until an authorized release or discard.

## 87 · Inspection and validation selection reason codes

Share these three reasons when selecting a session, capture, checkpoint, or investigation phase under §§32–34, 36, and 39. Each produces `failed` and CLI exit code 1.

| Reason code | Meaning |
|---|---|
| `target_not_found` | A valid selector matches no applicable target. This includes Inspect or Validate with no recording available for the default selection. |
| `ambiguous_target` | A selector matches multiple distinct targets and requires clarification. |
| `no_published_data` | The selected session or capture exists but has no published recording or completed checkpoint available. |

1. **Listings.** A successful Sessions or Captures listing with no matching results returns `succeeded`, a null `reason_code`, and exit code 0.
2. **Paths and arguments.** A confirmed missing explicit `--path` or `--root` retains `path_not_found` (16) under §80. Invalid selector syntax and incompatible arguments retain exit code 2.
3. **Ambiguity.** Identify the candidates and explain how to select an exact target under §33. For example, when two imported sessions share `S0042`, show their full GUIDs for selection.
4. **Live selection.** Distinguish failure to verify `current` under §61 from verification of a live target that has no published data. Never silently substitute another target.

## 88 · Validation reason codes

Preserve the five validation classifications in §39 independently of the command outcome. Apply §87 to selection failures. Once a recording has been selected, use the following mapping.

| Validation classification | Mode | Primary reason code | Command outcome | CLI exit code |
|---|---|---|---|---:|
| Valid | Normal or strict | `null` | `succeeded` | 0 |
| Valid with warnings | Normal | `null` | `succeeded` | 0 |
| Valid with warnings | `--strict` | `strict_validation_warnings` | `failed` | 1 |
| Invalid | Normal or strict | `recording_invalid` | `failed` | 1 |
| Incompatible | Normal or strict | `recording_incompatible` | `failed` | 1 |
| Unable to validate | Normal or strict | Applicable underlying error | `failed` | Applicable code |

1. **Findings.** Use structured diagnostics for individual findings such as checksum mismatches, missing required files, inconsistent measurements, and damaged annotations. Preserve the distinction between required and supplementary data under §§39–40. Avoid a separate primary reason code for every check.
2. **Strict mode.** A recording with a damaged supplementary capability report can still be Valid with warnings. Strict mode changes the command outcome and exit code while preserving that classification. Documented coverage limitations remain informational in both modes.
3. **Operational failures.** When an operational failure prevents validation, report Unable to validate and use the applicable filesystem or fallback reason and exit code under §§49–50 and 80–81.
4. **Run.** Apply the same classifications during automatic verification using normal validation rules. Follow §46 for release, preservation of evidence, and failure handling.

## 89 · Live External Control availability reason codes

When a command requires live communication and cannot proceed before submission, these conditions ordinarily produce `failed` and CLI exit code 1.

| Reason code | Meaning |
|---|---|
| `external_control_disabled` | External Control is confirmed disabled for the current game session. |
| `startup_in_progress` | Sounding is known to be initializing External Control. |
| `session_unavailable` | No usable session can be located, and a more specific cause cannot be established. |
| `protocol_incompatible` | The client and plugin cannot communicate using a compatible protocol version. |
| `invalid_session_data` | The session handshake is malformed, incomplete, or structurally invalid. |

1. **Evidence.** A missing `session.json` alone cannot establish that External Control is disabled or Sea Power is closed. A saved setting alone cannot establish the effective state when launch overrides are possible. Preserve specific filesystem errors under §80.
2. **Readiness.** Distinguish known initialization from `recorder_not_ready` under §84, which requires responsive External Control. Wait continues observing startup until its condition succeeds or its deadline expires under §38.
3. **Submitted requests.** Preserve the existing timeout, expiration, and recovery rules for requests already submitted. Apply §61 to live verification and session changes.
4. **Offline use.** Keep default offline operations available. Doctor treats deliberately disabled External Control as informational unless `--live` is requested.
5. **Inventory complete.** The v1 primary reason-code inventory closes here with 64 distinct identifiers in §§76–89, counting reused codes once. Follow §75 for their use. Put additional diagnostic detail in structured warnings and errors.

## 90 · Structured warnings and errors

Use the same five fields for every entry in the `warnings` and `errors` arrays in protocol responses and CLI JSON. The containing array identifies the severity. Omit a separate severity field.

| Field | Purpose |
|---|---|
| `code` | Stable, machine-readable diagnostic identifier. |
| `source` | Identified source of the problem, or JSON `null` when unknown. |
| `message` | Human-readable explanation of the finding. |
| `guidance` | Recommended corrective action, or JSON `null` when inapplicable. |
| `details` | Additional structured diagnostic information, including applicable native error information. Use `{}` when no details are available. |

1. **Identifiers.** Reuse existing reason codes where appropriate. Allow more specific diagnostic identifiers for individual findings under §§39, 88, and 106 without extending the 64 primary reason codes in §§76–89.
2. **Privacy.** Exclude usernames, absolute paths, raw exception dumps, and unrelated system information from every field, including nested details.
3. **Native information.** Preserve applicable native error information in `details.native` under §§49, 80, 82, and 91.

Example diagnostic arrays for a checksum mismatch confined to a supplementary capability report

```json
{
  "warnings": [
    {
      "code": "checksum_mismatch",
      "source": "validation",
      "message": "The capability report checksum does not match.",
      "guidance": "Obtain an unmodified copy of the recording.",
      "details": {
        "file": "capabilities.json"
      }
    }
  ],
  "errors": []
}
```

## 91 · Native error information

Use the optional `details.native` object in §90 diagnostics for native errors and termination events in protocol responses and CLI JSON.

| Field | Purpose |
|---|---|
| `platform` | Platform associated with the native error or event, such as `windows` or `linux`. |
| `domain` | Error numbering system or event type. |
| `code` | Original numerical error or event code. |
| `name` | Symbolic error or event name, when available. |
| `process` | Affected process, such as `sea_power` or `sounding_cli`. |

| Initial domain | Meaning |
|---|---|
| `win32` | Windows system errors |
| `hresult` | HRESULT error values |
| `errno` | Native filesystem and operating system errors |
| `posix_signal` | POSIX signals |
| `windows_console_event` | Windows console control events |
| `process_exit` | Observed operating system process exit codes |
| `shell_status` | Observed shell termination statuses |

1. **Availability.** Omit `native` entirely when no native information is available. When present, include all five fields and use JSON `null` for unavailable values.
2. **Representation.** Preserve original numerical values without translating between numbering systems. Identify the applicable platform and domain independently, particularly under Proton.
3. **Evidence.** Never infer a signal or termination cause from insufficient evidence. Keep native codes separate from Sounding's primary reason codes and numerical CLI exit codes under §§49–50, 75, and 82.
4. **Privacy.** Exclude process IDs, executable paths, and raw exception dumps. Apply §90 throughout.

Example diagnostic details for a Windows access error affecting Sea Power

```json
{
  "details": {
    "native": {
      "platform": "windows",
      "domain": "win32",
      "code": 5,
      "name": "ERROR_ACCESS_DENIED",
      "process": "sea_power"
    }
  }
}
```

## 92 · Common CLI JSON structure

Include all 11 top-level fields in every completed `--json` response across the 20 v1 commands, including offline commands and commands involving multiple protocol requests.

| Field | Purpose |
|---|---|
| `schema_version` | CLI JSON schema version, initially `"1.0"`. |
| `command` | Invoked CLI command. |
| `outcome` | Overall invocation outcome using the seven values in §48. |
| `exit_code` | Numerical CLI exit code under §§49–50. |
| `reason_code` | Primary machine-readable reason under §§75–89. |
| `message` | Human-readable explanation. |
| `guidance` | Recommended next action. |
| `recovery_required` | Whether request recovery is required. |
| `warnings` | Structured warnings under §§90–91. |
| `errors` | Structured errors under §§90–91. |
| `result` | Command-specific data and applicable operational evidence. |

1. **Representation.** Use JSON `null` for inapplicable scalar values, `[]` for empty diagnostic arrays, and `{}` for an empty result. Preserve the output, verbosity, and privacy rules under §§31, 51, and 90–91.
2. **Versioning.** Version the CLI JSON schema independently of the External Control protocol under §06. Keep the 19-field protocol response in §74 unchanged.
3. **Invocation.** Report the overall CLI invocation outcome, including for composite commands such as `run` under §46. Apply §50 precedence. When `recover` establishes the original operation's result, report that outcome and its applicable exit code under §§64–66.
4. **Operational evidence.** Preserve applicable request identities, target information, recorder state, and recovery evidence inside `result` under §93.

Example response to `sounding-cli discard --json` without `--yes` under §83

```json
{
  "schema_version": "1.0",
  "command": "discard",
  "outcome": "rejected",
  "exit_code": 2,
  "reason_code": "confirmation_required",
  "message": "Discard requires confirmation.",
  "guidance": "Use --yes to confirm the discard.",
  "recovery_required": false,
  "warnings": [],
  "errors": [],
  "result": {}
}
```

## 93 · Shared CLI result groups

Use four optional groups inside the CLI `result` object under §92. Omit groups that do not apply to the command. Keep command-specific fields directly alongside the applicable groups.

| Group | Contents |
|---|---|
| `target` | Object identifying the session and capture the command operated on. Use the six §68 fields `session_guid`, `session_ref`, `session_name`, `capture_guid`, `capture_ref`, and `capture_name`. |
| `recorder` | Object describing the observed recorder state, state revision, observation time, information source, and current session and capture identities under §§68 and 94. |
| `requests` | Ordered array of relevant protocol request identities. Use the six §74 matching fields `command`, `request_guid`, `session_guid`, `controller_guid`, `sequence`, and `capture_guid` for each entry. |
| `recovery` | Object containing `original_request`, `original_result`, and `recovery_source` under §§65–66. |

1. **Target and recorder.** Preserve the target identity after Finish, Cancel, Discard, or successful Run completion, even when the recorder has returned to Idle and cleared the current capture fields. Distinguish last-known snapshots from verified live recorder observations under §§29 and 61.
2. **Start.** Keep the original request's `capture_guid` set to JSON `null` in `requests`. Report the newly allocated capture through `target`.
3. **Run.** Include each distinct mutating request and any read-only request needed to explain the outcome. Exclude routine polling and duplicate retries.
4. **Recover.** Distinguish the read-only query from the original mutation. When a validated saved response resolves the original request directly, preserve that evidence without inventing a live query.
5. **Scope.** Exclude complete request payloads and redundant copies of protocol responses. Introduce no additional persistent request history.

## 94 · CLI recorder observations

Include all 10 fields whenever `result.recorder` is present under §93. Use JSON `null` for unavailable values. Apply the identity lifecycle under §68.

| Field | Purpose |
|---|---|
| `session_guid` | Session GUID. |
| `session_ref` | Session reference. |
| `session_name` | Optional session name. |
| `capture_guid` | Current capture GUID at the time of observation. |
| `capture_ref` | Current capture reference at the time of observation. |
| `capture_name` | Optional current capture name at the time of observation. |
| `recorder_state` | Observed recorder state. |
| `state_revision` | Observed recorder state revision under §53. |
| `observed_at` | Original observation timestamp, including its UTC offset. |
| `source` | Source of this recorder observation. |

| Observation source | Meaning |
|---|---|
| `session_snapshot` | Last-known state published in `Control/session.json`. |
| `live_response` | State established through a fresh, verified response under §61. |
| `retained_response` | Historical state preserved in an earlier response, including replay or recovery. |

1. **Consistency.** Take every field from the same observation. Preserve its original timestamp and offset when reading, replaying, or recovering it. Never combine fields from different recorder revisions.
2. **Responsiveness.** Only `live_response` establishes responsiveness at the time of observation. A saved reply can establish an earlier Export outcome and Frozen state without establishing that the game is still running.
3. **Target.** Keep the observed recorder state and identities separate from the command's `target` under §93. An Idle observation after Finish has null current capture fields even though the target still identifies the released recording.
4. **Scope.** Add no live queries, heartbeat, or persistent history solely to populate these fields.

## 95 · Protocol and CLI example assignments

Run reuses Start with a positive integer `parameters.duration_seconds`. On handled early cutoff, Stop carries `parameters.reason` set to `user_interrupted`. The game advertises `capabilities.scheduled_cutoff`. Timed observations include `requested_duration_seconds`, `start_ticks`, and `frequency_hz`. At cutoff, compare `cutoff_ticks`, `elapsed_seconds`, `overshoot_seconds`, and `run_cutoff_reason` (`scheduled`, `user_interrupted`, or `early_stop`) with the final manifest. The CLI reports the elapsed interval as `actual_duration_seconds`. Checkpoints retain the requested duration and their own elapsed interval.

See the [protocol and file versions](../guides/integrators.md#protocol-and-file-versions) for the compatibility boundaries. The examples in §§65, 71, 73–74, and 90–92 illustrate individual fields and exchanges. Use the complete documents below with the versions and recording identities stated for each set.

| Owner | Required examples or verification |
|---|---|
| #25 · Session publication | [Initial Idle `session.json`](../guides/integrators.md#initial-session-snapshot) before the first recording allocation. |
| #26 · Command execution | [Active recording snapshot, successful Start response, and successful Finish response](../guides/integrators.md#controlled-command-verification). |
| #27 · Replay and recovery | [Complete recovery queries and responses for a retained failure and an unresolved operation](../guides/integrators.md#recover-a-mutation). |
| Sounding.Client | [Persistent controller identity](../guides/integrators.md#controller-identity-example) and [pending mutation](../guides/integrators.md#pending-mutation-example) files. Session readers expect an explicit `controller_name`, including null when unowned. |
| #113 · Combined package | [Timed session snapshot](../guides/examples/session-timed.json) from the [Python Run example](../guides/integrators.md#one-timed-recording) using the copied native Linux CLI. |
| CLI | [Snapshot Status, live Status, and Recover](../guides/integrators.md#verify-a-running-session). [Offline Validate](../guides/examples/validate.json) with [reproduction and interpretation](../guides/integrators.md#inspect-a-saved-recording). [Successful Run](../guides/examples/run.json) and [interrupted Run](../guides/examples/run-interrupted.json) with [reproduction and interpretation](../guides/integrators.md#one-timed-recording). |
| #34 · Qualification | Check representative examples against actual end-to-end behavior. |

1. **Production.** Supply complete, valid JSON alongside the relevant implementation. Derive examples from verified output wherever practical. Sanitize the data and keep identities, timestamps, and relative paths internally consistent.
2. **Verification.** Verify documented examples against the applicable readers and writers. Test all 20 v1 CLI commands. Published examples need only cover the representative cases above and the examples required by the individual command contracts.
3. **Scope.** Keep formal JSON Schema definition files and automated schema-generation tooling outside v1 unless an implementation requirement establishes a concrete need.
