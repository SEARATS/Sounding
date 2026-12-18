# Automate a capture and integrate the results

The [development package](user-guide.md#run-the-packaged-tools) contains all 20 commands. Use [Run](#one-timed-recording) for a fixed duration, [separate invocations](#bracket-a-workload-yourself) to bracket a workload, or the [standalone library](#read-a-session-from-net) for a .NET integration. Leave External Control off for offline inspection.

The Windows and native Linux executables each include a trimmed, compressed runtime. Neither depends on Steam’s redistributables or Unity’s embedded runtime. Allow for process startup and decompression when setting an outer timeout. For frequent polling, use `wait` or keep a `Sounding.Client` instance in your .NET program.

## Protocol and file versions

| Boundary | How to read it |
|---|---|
| Installed components | Compare the four-part plugin, CLI, and client versions with [Version](#check-the-installed-and-running-versions). Check Keel 0.9.0 or later, live capabilities, and protocol support separately. A different product build alone does not imply a protocol mismatch. |
| External Control 1.0 | Identify [files by type and schema](../design/wire-format.md#71--external-control--file-identification). Read the [session](#initial-session-snapshot), pin its GUID and revision, and use the [request and response fields](../design/wire-format.md#73--external-control--common-request-structure). A snapshot alone cannot prove liveness. |
| Controller and pending files 1.0 | Reopen the [same installation and controller](#recover-a-persistent-request). Check the original request GUID and outcome before issuing another mutation. See the [recovery query](../design/external-control.md#65--external-control--recovery-query-fields) and [response sources](../design/external-control.md#66--external-control--recovery-response-fields-and-sources). |
| CLI JSON 1.0 | Parse the [envelope](../design/wire-format.md#92--common-cli-json-structure) once per invocation. Preserve warnings, compare the exit status, and [handle uncertainty](#handle-failures-without-duplicating-work). |
| Recordings | Read schema 2.0 checkpoints and [ZIP or directory finals](../building.md#check-compressed-recordings) by identity. The [offline reader](../building.md#reopen-a-capture-offline) also opens Milestone 1 exports. Check the manifest and file digests before relying on a publication. |

Allow compatible additions, reject unsupported major versions, and check required fields and identities even when versions match. The [example index](../design/wire-format.md#95--protocol-and-cli-example-assignments) distinguishes historical exchanges from current workflows. Each recording or exchange has its own session unless explicitly linked.

## Initial session snapshot

With [publication enabled](user-guide.md#publish-recorder-state), read `Sounding/Control/session.json` relative to the running player’s BepInEx root. Open the file for reading with replacement allowed, read one complete UTF-8 document, and close it. Reopen the path for the next observation. The writer replaces the file when the recorder changes. The observation time can remain unchanged throughout a long idle interval.

This example adapts the [#25](https://github.com/SEARATS/sp-sounding/issues/25) Proton snapshot after Keel startup, before the first arm. It retains the historical capability list and adds the explicit null `controller_name` required by the current reader. The original build omitted that field. The launch flag overrides the saved setting only for that process.

```json
{
  "file_type": "sounding.external_control.session",
  "schema_version": "1.0",
  "sounding_version": "0.2.3.1",
  "session_started_at": "2026-12-16T00:15:08.0788853+00:00",
  "observed_at": "2026-12-16T00:15:08.6480731+00:00",
  "session_guid": "1ffbe9d4-9a2d-41c0-9036-c2bbe59349fa",
  "session_ref": null,
  "session_name": null,
  "capture_guid": null,
  "capture_ref": null,
  "capture_name": null,
  "temporary_numbering": false,
  "recorder_state": "idle",
  "state_revision": 1,
  "owner": null,
  "controller_guid": null,
  "controller_name": null,
  "recording": false,
  "can_arm": true,
  "ready": false,
  "readiness_reason": "commands_unsupported",
  "external_control_enabled": true,
  "saved_enabled": false,
  "launch_override": "enable",
  "next_sequence": 1,
  "pending_operation": null,
  "last_completion": null,
  "capabilities": {
    "keel_version": "0.9.0",
    "game_version": "0.9.3-261116",
    "unity_version": "6000.0.85f2",
    "capture_schema": "1.1",
    "manual_control": true,
    "manual_mode": "freeze_on_hitch",
    "commands": [],
    "measurement_state": "unverified",
    "measurement_reason": "snapshot_has_no_provider_evidence"
  }
}
```

Here `can_arm` describes recorder availability. Manual input still follows the focus and Keel gates. `ready` describes command handling. Build `0.2.3.1` published snapshots only. The empty command list and unverified measurement state keep planned features and unobserved counters out of the capability claims.

Use the GUIDs to identify the enabled session and its current capture. Returning to Idle clears the capture fields. The session reference remains assigned. A new enable gets a new session GUID and starts at sequence 1. The [controller GUID](#recover-a-persistent-request) survives a restart if its identity file stays with the installation. The next session normally reserves its number on the first recording. See [allocation and fallback](../design/recording.md#04--identity-allocation-persistence-and-recovery) for gaps and temporary references. Saved descriptions remain in their recordings. A new session does not inherit them.

A stale file can survive an interruption. Neither its presence nor a lock filename proves that the owner is running. The [protocol](../design/external-control.md#61--external-control--on-demand-live-verification) requires a matching response for live verification.

## Controlled command verification

Build `0.2.13.1` accepts the ten commands below and [read-only recovery](#recover-a-mutation) for controlled tests on a disposable installation. Leave External Control off for ordinary use. No client or CLI ships in this build.

1. [Opt in](user-guide.md#publish-recorder-state) before launching. Wait for a fresh session and a successful live `status` or `capabilities` reply. Both are read-only. When reading `session.json` on Windows, allow replacement while the handle is open (`FileShare.ReadWrite | FileShare.Delete`). Retry transient sharing errors within the original deadline. Use null capture and revision fields, an observer GUID, and empty parameters. The returned snapshot includes provider evidence from the latest retained observations in the current capture.
2. Send one [request](../design/wire-format.md#73--external-control--common-request-structure) at a time. Keep a stable controller GUID for the recording. Take the current session GUID, sequence, and revision from the snapshot. Use a fresh request GUID, an offset timestamp, and an admission deadline ten seconds later. Close a unique temporary sibling, then rename it to `request.json` without replacement. Wait for the [response](../design/wire-format.md#74--external-control--common-response-structure) under `Responses/<request_guid>.json`. Check all six matching fields before consuming your reply. Stop the test on uncertainty and preserve the evidence.
3. For `start`, use a null capture GUID. Omit `mode` for continuous recording, or choose `"mode": "continuous"` or `"mode": "freeze-on-hitch"`. Any other value fails validation. The preset defaults to `baseline`. Optional strings include `session_name`, `name`, `scenario`, and `controller_name`. Session and capture destinations lock on the first checkpoint or final export attempt, even on failure. The scenario override applies to one capture. The controller name is for display.
4. Target the allocated capture GUID for every subsequent mutation. Mark accepts optional `label`, `category`, and `note`. The current baseline manifest includes bookmark metadata and separate request, receipt, and application timestamps. The CSV marker timeline retains its existing columns. Use empty parameters for Stop and Finish. Stop waits for any sealed checkpoint, publishes the final ZIP or directory, and retains ownership. After a confirmed failure, correct the problem and submit a new Stop. Finish requires success and returns the released identity while the recorder returns to Idle.
5. Use `freeze` with `{}` to start the two-second tail. The reply acknowledges initiation. Check live status for Frozen. A new Freeze during Tail or Frozen leaves the cutoff unchanged. No automatic export follows.
6. Use `export` with `{}` only when Frozen. The writer, failure handling, and existing-path validation are shared with Stop. Both the ZIP and directory formats include `checksums.sha256`. During Writing, observers can read state. New release attempts fail immediately.
7. Pin the session, capture, controller, and state revision before seeking confirmation. Send `{"confirmed": true}` as the parameters for `cancel` during recording or `discard` during frozen review. At or after the tail deadline, Cancel preserves the completed capture. The release reply identifies the recording, duration, publication status, and ownership release. Saved files survive Discard. Completed checkpoints survive Cancel and Discard. An edit changes the revision. A stale Discard requires a fresh confirmation. Read [the annotation result](#recording-annotations) before releasing a published recording.

From `0.2.30.3`, Start and Run check the [recording destination](../design/storage.md#113--unavailable-capture-storage) before arming, even when the session already has a number. A known storage failure prevents sampling and leaves the next capture number available. Follow the returned guidance and restore access before submitting a fresh request. A missing first-use directory under a writable parent is allowed. Access and available space can still change during recording.

For periodic summaries, include `{"checkpoint_interval":30,"checkpoint_limit":2}` in Start parameters. Omit both for no checkpoints. Supply integer seconds of at least 30. The optional limit defaults to 30 successful saves and accepts 1 through 480. A limit alone is invalid. Manual settings apply only to manual starts.

Check `session_name_locked`, `capture_name_locked`, `checkpoint_in_progress`, `completed_checkpoints`, `skipped_checkpoints`, `failed_checkpoints`, `last_checkpoint_error`, and `checkpoint_limit_reached` with live Status. Keep the GUIDs for targeting. A skipped interval leaves existing locks unchanged. The recorder continues sampling after failure or limit. Use the [checkpoint procedure](../building.md#check-periodic-checkpoints) to verify outputs.

### Begin and end investigation phases

Use `mark` in Armed or Tail. Keep the same request envelope and supply one of these parameter objects.

| Operation | Example parameters |
|---|---|
| Begin | `{"begin":true,"label":"Pan","category":"Camera","note":"Opening view"}` |
| End the selected innermost phase | `{"end":true,"phase_id":"P0001","note":"View restored"}` |
| End with an additional label check | `{"end":true,"phase_id":"P0001","label":"Pan"}` |

Begin requires a label. The [bookmark limits](../design/controls.md#16--recording-command-2-of-7--mark-ordinary-bookmarks) apply. End accepts a separate closing note and uses the original category. Each boundary returns a marker reference, applied elapsed time, phase ID, parent ID, and depth.

Read `active_phases` in `session.json` or live status from outermost to innermost. For an implicit End, select the last entry. For a label or ID, match only that entry. Pin its `phase_id` together with the capture GUID and expected revision before waiting for the slot. Always send the pinned ID on End. A replacement can have the same label. Retry an uncertain request with identical bytes.

Successful boundaries advance `state_revision` once each. An ordinary bookmark, rejected request, or exact retry leaves it unchanged. At eight levels or 256 accepted records, End and bookmarks remain available. See the [four rejection reasons](../design/wire-format.md#85--mark-and-investigation-phase-reason-codes). Frozen records retain boundaries and [phase statistics](../building.md#check-phase-statistics) in memory. The command replies expose the boundaries. Use the phase ID to distinguish matching labels. From `0.2.14.1`, [saved phase rows](../design/phase-table.md) include both scopes and independent boundary metadata. Match them by phase ID within the recording GUID. Check `through_ticks` before comparing snapshots.

### Recording evidence after release

The [offline reader](../building.md#check-recording-recovery) checks the selected checkpoint without contacting the game. Never add consecutive cumulative snapshots together. A matching `<capture_ref>.outcome.json` may establish a later cutoff or explain a missing final. Compare both GUIDs. An existing final supersedes an earlier export failure. Discard can leave that final available.

If the recorder cannot update this supplementary file, keep the primary result and check `warnings` for `outcome_write_failed`. From `0.2.30.2`, the CLI preserves `details.capture_ref`, `details.reason_code`, and the [native error](../design/wire-format.md#91--native-error-information). For example, a disk-full Export can return exit 16 and a separate `file_in_use` warning if a reader blocks replacement of the outcome file. The Windows player reports its original HRESULT on Windows and under Proton. The CLI also reads the earlier `native.hresult` form.

A Freeze reply acknowledges initiation. For failures after that reply, check subsequent live Status and the panel. Compare the warning’s reference with the current capture because a previous recording can still have a warning. Use an exact replay to recover the result of an uncertain command. Use a **new** Stop or Export request only to retry a confirmed failed publication while the original capture is still Frozen.

### Scenario and command examples

Read `mode` and `scenario` from the session or live Status. The effective scenario prefers the explicit `scenario_override`. The separate `initial_context` and `latest_context` objects report `context`, `detection`, and the localized `title` when available. A null title can accompany a confirmed context. `scenario_transitions` counts confirmed changes even after events roll out of memory. Get live Status for current totals. A new context can refresh the snapshot without changing the mutation revision.

These complete examples come from one Ubuntu/Proton menu test on `0.2.4.1`, before `recover` joined the command list. The Start request selected freeze-on-hitch and supplied a scenario override. Mark and Stop followed before Finish.

### Active session

```json
{
  "file_type": "sounding.external_control.session",
  "schema_version": "1.0",
  "sounding_version": "0.2.4.1",
  "session_started_at": "2026-12-16T01:14:02.5194681+00:00",
  "observed_at": "2026-12-16T01:14:57.6702955+00:00",
  "session_guid": "3ba1d895-35f2-4c1a-bf29-1fde64afdab1",
  "session_ref": "S0001",
  "session_name": null,
  "capture_guid": "922eae2b-f2e3-4de1-9be5-36bbedf52217",
  "capture_ref": "S0001-C0002",
  "capture_name": "Test menu",
  "scenario": "Controlled menu",
  "mode": "freeze-on-hitch",
  "preset": "baseline",
  "capture_started_at": "2026-12-16T01:14:57.6694681+00:00",
  "elapsed_seconds": 0.0003324,
  "segment": 1,
  "frames": 0,
  "hitches": 0,
  "bookmarks": 0,
  "completion": null,
  "destination": null,
  "export_error": null,
  "owner": "external",
  "controller_guid": "36c9f333-3397-4971-b1d7-bd50929c1618",
  "controller_name": "Lab",
  "temporary_numbering": false,
  "recorder_state": "armed",
  "state_revision": 7,
  "recording": true,
  "can_arm": false,
  "ready": true,
  "readiness_reason": null,
  "poll_interval_ms": 100,
  "external_control_enabled": true,
  "saved_enabled": true,
  "launch_override": null,
  "next_sequence": 4,
  "pending_operation": null,
  "last_completion": {
    "command": "start",
    "request_guid": "a93f82b5-5207-4df4-8a8c-db96eec58347",
    "session_guid": "3ba1d895-35f2-4c1a-bf29-1fde64afdab1",
    "controller_guid": "36c9f333-3397-4971-b1d7-bd50929c1618",
    "sequence": 3,
    "capture_guid": null,
    "responded_at": "2026-12-16T01:14:57.6702934+00:00",
    "recorder_state": "armed",
    "state_revision": 7,
    "outcome": "succeeded",
    "reason_code": null
  },
  "capabilities": {
    "keel_version": "0.9.0",
    "game_version": "0.9.3-261116",
    "unity_version": "6000.0.85f2",
    "capture_schema": "1.1",
    "manual_control": true,
    "manual_mode": "freeze_on_hitch",
    "graphics_api": "Direct3D11",
    "compatibility": "Wine detected (ntdll)",
    "scripts_sha256": null,
    "preset": "baseline",
    "external_mode": "freeze-on-hitch",
    "controlled_verification_only": true,
    "commands": [
      "start",
      "mark",
      "stop",
      "finish",
      "status",
      "capabilities"
    ],
    "measurement_state": "unverified",
    "measurement_reason": "no_frame_observed",
    "measurement": "frame_interval"
  }
}
```

### Successful Start

```json
{
  "file_type": "sounding.external_control.response",
  "schema_version": "1.0",
  "command": "start",
  "request_guid": "a93f82b5-5207-4df4-8a8c-db96eec58347",
  "session_guid": "3ba1d895-35f2-4c1a-bf29-1fde64afdab1",
  "controller_guid": "36c9f333-3397-4971-b1d7-bd50929c1618",
  "sequence": 3,
  "capture_guid": null,
  "responded_at": "2026-12-16T01:14:57.6702934+00:00",
  "recorder_state": "armed",
  "state_revision": 7,
  "outcome": "succeeded",
  "reason_code": null,
  "message": "Recording started.",
  "guidance": null,
  "recovery_required": false,
  "warnings": [],
  "errors": [],
  "result": {
    "session_guid": "3ba1d895-35f2-4c1a-bf29-1fde64afdab1",
    "session_ref": "S0001",
    "session_name": null,
    "capture_guid": "922eae2b-f2e3-4de1-9be5-36bbedf52217",
    "capture_ref": "S0001-C0002",
    "capture_name": "Test menu",
    "scenario": "Controlled menu",
    "mode": "freeze-on-hitch",
    "preset": "baseline",
    "capture_started_at": "2026-12-16T01:14:57.6694681+00:00",
    "elapsed_seconds": 0.0003226,
    "segment": 1,
    "frames": 0,
    "hitches": 0,
    "bookmarks": 0,
    "completion": null,
    "destination": null,
    "export_error": null,
    "owner": "external",
    "controller_guid": "36c9f333-3397-4971-b1d7-bd50929c1618",
    "controller_name": "Lab"
  }
}
```

### Successful Finish

```json
{
  "file_type": "sounding.external_control.response",
  "schema_version": "1.0",
  "command": "finish",
  "request_guid": "87270af0-c940-4283-8f22-84a9cf2aa923",
  "session_guid": "3ba1d895-35f2-4c1a-bf29-1fde64afdab1",
  "controller_guid": "36c9f333-3397-4971-b1d7-bd50929c1618",
  "sequence": 6,
  "capture_guid": "922eae2b-f2e3-4de1-9be5-36bbedf52217",
  "responded_at": "2026-12-16T01:14:58.0774242+00:00",
  "recorder_state": "idle",
  "state_revision": 10,
  "outcome": "succeeded",
  "reason_code": null,
  "message": "Recording released.",
  "guidance": null,
  "recovery_required": false,
  "warnings": [],
  "errors": [],
  "result": {
    "session_guid": "3ba1d895-35f2-4c1a-bf29-1fde64afdab1",
    "session_ref": "S0001",
    "session_name": null,
    "capture_guid": "922eae2b-f2e3-4de1-9be5-36bbedf52217",
    "capture_ref": "S0001-C0002",
    "capture_name": "Test menu"
  }
}
```

## Recover a mutation

The recorder distinguishes two ways to deal with a lost reply. First check for a matching response file. Preserve the complete submitted bytes, including the original deadline and revision.

- **Exact retry.** Resubmit the same bytes only under the [retry rules](../design/recording.md#13--automatic-retries-lost-acknowledgements-and-retention). A duplicate of an active command shares its eventual response. A retained duplicate returns the original result, including after expiry or after Finish, Cancel, or Discard released the capture. A new accepted mutation supersedes that replay entry. A refusal of a later retry tells you only what happened to the retry.
- **Read-only lookup.** Send `recover` with a fresh GUID, the next sequence, and its own deadline in the original live session and controller context. Keep the capture and revision null at the top level. Supply just the [five original fields](../design/external-control.md#65--external-control--recovery-query-fields). Read the lookup outcome and the original outcome separately. This operation never submits the original command.

An active request returns `active_request` with a nested `in_progress`. For an authoritative saved mutation with no competing submission, a lookup after its deadline can establish `expired` if the original sequence was still next immediately before the lookup. A higher counter alone cannot establish the outcome. Preserve unresolved evidence. See [persistent controller recovery](#recover-a-persistent-request) for storage, locking, and .NET examples.

The worker checks eligible files at startup and every 15 minutes. It keeps up to 256 abandoned replies for up to 24 hours and up to 32 quarantined requests for up to seven days. Recognized abandoned worker temporaries become eligible after an hour. Clients own their temporary files. The Windows player opens the exact file for quarantine or release. Use a closed temporary file and a no-replacement rename on both platforms. Do not write into the shared slot in place. Native Linux tools can operate outside Wine’s sharing rules.

### Unresolved Start

These two exchanges come from the same Ubuntu/Proton run on `0.2.5.1`. Mark superseded the Start replay entry. After consumption of the Start response, query 12 could establish neither success nor failure for Start 5.

Request

```json
{
  "file_type": "sounding.external_control.request",
  "schema_version": "1.0",
  "command": "recover",
  "request_guid": "3a25f8b9-fe15-4b79-8d76-6ca16e249048",
  "session_guid": "7b778207-fe7b-4646-9703-b89289719580",
  "controller_guid": "0ed438e1-4ac0-4064-b926-a3ba11aa3862",
  "sequence": 12,
  "capture_guid": null,
  "expected_state_revision": null,
  "created_at": "2026-12-16T01:58:34.8668454+00:00",
  "expires_at": "2026-12-16T01:58:44.8668454+00:00",
  "parameters": {},
  "original_request": {
    "request_guid": "a977028e-478e-4fa4-b42d-754326f33b85",
    "sequence": 5,
    "command": "start",
    "capture_guid": null,
    "expires_at": "2026-12-16T01:58:43.8556383+00:00"
  }
}
```

Response

```json
{
  "file_type": "sounding.external_control.response",
  "schema_version": "1.0",
  "command": "recover",
  "request_guid": "3a25f8b9-fe15-4b79-8d76-6ca16e249048",
  "session_guid": "7b778207-fe7b-4646-9703-b89289719580",
  "controller_guid": "0ed438e1-4ac0-4064-b926-a3ba11aa3862",
  "sequence": 12,
  "capture_guid": null,
  "responded_at": "2026-12-16T01:58:34.9520379+00:00",
  "recorder_state": "armed",
  "state_revision": 2,
  "outcome": "unconfirmed",
  "reason_code": "insufficient_evidence",
  "message": "The original outcome cannot be established.",
  "guidance": "Keep the pending request and check the original response.",
  "recovery_required": true,
  "warnings": [],
  "errors": [],
  "result": {},
  "original_request": {
    "request_guid": "a977028e-478e-4fa4-b42d-754326f33b85",
    "sequence": 5,
    "command": "start",
    "capture_guid": null,
    "expires_at": "2026-12-16T01:58:43.8556383+00:00"
  },
  "recovery_source": "none",
  "original_result": null
}
```

### Retained Stop failure

A file blocked the capture directory. Stop 13 failed and left the capture Frozen. The original response was consumed. Query 14 succeeded and returned the entire failure with its native error. Correcting the obstruction and replaying Stop 13 left the failure unchanged. Only a fresh Stop attempted publication again.

Request

```json
{
  "file_type": "sounding.external_control.request",
  "schema_version": "1.0",
  "command": "recover",
  "request_guid": "621967dc-058e-483e-8830-e8d7434eba8a",
  "session_guid": "7b778207-fe7b-4646-9703-b89289719580",
  "controller_guid": "0ed438e1-4ac0-4064-b926-a3ba11aa3862",
  "sequence": 14,
  "capture_guid": null,
  "expected_state_revision": null,
  "created_at": "2026-12-16T01:58:35.1770793+00:00",
  "expires_at": "2026-12-16T01:58:45.1770793+00:00",
  "parameters": {},
  "original_request": {
    "request_guid": "3ef9b34d-6097-43bb-b4c4-07383a6dafa0",
    "sequence": 13,
    "command": "stop",
    "capture_guid": "2fdb4ee3-1682-4d2c-9773-357678df531f",
    "expires_at": "2026-12-16T01:58:44.9992735+00:00"
  }
}
```

Response

```json
{
  "file_type": "sounding.external_control.response",
  "schema_version": "1.0",
  "command": "recover",
  "request_guid": "621967dc-058e-483e-8830-e8d7434eba8a",
  "session_guid": "7b778207-fe7b-4646-9703-b89289719580",
  "controller_guid": "0ed438e1-4ac0-4064-b926-a3ba11aa3862",
  "sequence": 14,
  "capture_guid": null,
  "responded_at": "2026-12-16T01:58:35.2351025+00:00",
  "recorder_state": "frozen",
  "state_revision": 4,
  "outcome": "succeeded",
  "reason_code": null,
  "message": "Original operation located.",
  "guidance": null,
  "recovery_required": false,
  "warnings": [],
  "errors": [],
  "result": {},
  "original_request": {
    "request_guid": "3ef9b34d-6097-43bb-b4c4-07383a6dafa0",
    "sequence": 13,
    "command": "stop",
    "capture_guid": "2fdb4ee3-1682-4d2c-9773-357678df531f",
    "expires_at": "2026-12-16T01:58:44.9992735+00:00"
  },
  "recovery_source": "retained_result",
  "original_result": {
    "file_type": "sounding.external_control.response",
    "schema_version": "1.0",
    "command": "stop",
    "request_guid": "3ef9b34d-6097-43bb-b4c4-07383a6dafa0",
    "session_guid": "7b778207-fe7b-4646-9703-b89289719580",
    "controller_guid": "0ed438e1-4ac0-4064-b926-a3ba11aa3862",
    "sequence": 13,
    "capture_guid": "2fdb4ee3-1682-4d2c-9773-357678df531f",
    "responded_at": "2026-12-16T01:58:35.0861622+00:00",
    "recorder_state": "frozen",
    "state_revision": 4,
    "outcome": "failed",
    "reason_code": "io_error",
    "message": "io error.",
    "guidance": "Check the current status before trying again.",
    "recovery_required": false,
    "warnings": [],
    "errors": [
      {
        "code": "io_error",
        "source": "recorder",
        "message": "io error.",
        "guidance": "Check the current status before trying again.",
        "details": {
          "native": {
            "hresult": -2147024713
          }
        }
      }
    ],
    "result": {
      "session_guid": "7b778207-fe7b-4646-9703-b89289719580",
      "session_ref": "S0001",
      "session_name": null,
      "capture_guid": "2fdb4ee3-1682-4d2c-9773-357678df531f",
      "capture_ref": "S0001-C0001",
      "capture_name": null,
      "scenario": null,
      "mode": "freeze-on-hitch",
      "preset": "baseline",
      "capture_started_at": "2026-12-16T01:58:33.9395174+00:00",
      "elapsed_seconds": 1.1124143,
      "segment": 1,
      "frames": 65,
      "hitches": 0,
      "bookmarks": 1,
      "completion": "Stopped",
      "destination": null,
      "export_error": "io_error",
      "owner": "external",
      "controller_guid": "0ed438e1-4ac0-4064-b926-a3ba11aa3862",
      "controller_name": null
    }
  }
}
```

## Read a session from .NET

Build [Sounding.Client](../building.md#build-and-test-the-independent-client) with `dotnet build src/Sounding.Client -c Release`. In an empty directory outside the checkout, create `Observer.csproj` as shown below. Copy `Sounding.Client.dll` from `src/Sounding.Client/bin/Release/net10.0/` beside it. Copy the matching XML file for editor documentation if desired. This library uses .NET 10 and needs no game assemblies, loader references, source checkout, or NuGet package in the consuming project.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Sounding.Client" HintPath="Sounding.Client.dll" />
  </ItemGroup>
</Project>
```

Save the next example as `Program.cs`. With [External Control enabled](user-guide.md#publish-recorder-state) and the player ready, run `dotnet run -c Release -- "<Steam root>" "<game directory>"`. Use native paths on each platform. Under Proton, the second argument is the Linux path in the player’s `STEAM_COMPAT_INSTALL_PATH`. A Wine drive letter alone cannot select an installation.

```csharp
using Sounding.Client;

var install = Installation.Discover(args[0], args[1]);
var client = new ControlClient(install, Guid.NewGuid());
var snapshot = await client.ReadSnapshotAsync();
Console.WriteLine($"Last known state: {snapshot.State}");

var live = await client.ObserveAsync(snapshot);
if (live.Verified && live.Outcome == "succeeded")
{
    var result = live.Response!.Value.GetProperty("result");
    Console.WriteLine(result.GetProperty("recorder_state").GetString());
}
else
{
    Console.WriteLine($"{live.Outcome} {live.ReasonCode}");
    Environment.ExitCode = 1;
}
```

On a settled idle player expect `Last known state: idle`, then `idle` from the fresh reply. The states can differ if the recorder changes between reads. Use `Installation.Open(gameDirectory)` for a known game root. `Installation.Discover()` checks the default Steam registration and registered libraries. If several installations qualify, supply the observed directory. When the Windows game path under Proton is also known, pass it as `protonGameDirectory` to check both generated path lengths independently. All file access still uses the native path.

Neither call creates controller state. Catch `ClientException` for discovery or snapshot failures. Use `Code` for reporting and keep path-bearing inner exceptions local.

This short-lived controller only observes. Reading a snapshot sends no request and proves no liveness. Set `includeCapabilities: true` on `ObserveAsync` to request Capabilities. A fresh reply must match all six request fields and the original session. Check the outcome separately from `Verified`. The complete response includes the result, warnings, and errors. The client tries to remove its validated reply after reading it. Check `LocalDiagnostic` for a cleanup error even when `Verified` is true.

The shared slot wait is five seconds. A new request expires after ten seconds if the recorder has yet to accept it. The default response wait is 30 seconds for observations and 120 seconds for commands that export. A shorter response wait changes neither admission nor execution. A timeout leaves the original request available on the exchange and cannot prove failure. Use a persistent controller for the [recording commands](#record-from-net).

## Record from .NET

Use the [public recording methods](../../src/Sounding.Client/RecordingActions.cs) on a controller opened for the selected installation. Check for unresolved requests before beginning a new workflow.

```csharp
using Sounding.Client;

var client = ControlClient.Open(Installation.Discover(), "benchmark");
if (client.PendingRequests().Count != 0)
    throw new InvalidOperationException("Recover the pending request first.");
var idle = await client.ReadSnapshotAsync();
var start = await client.StartAsync(idle, new StartOptions(Name: "Transit"));
if (!start.Verified || start.Outcome != "succeeded")
{
    Console.Error.WriteLine($"{start.Request.RequestId} {start.ReasonCode} {start.Guidance}");
    if (start.RecoveryRequired)
        Console.Error.WriteLine("Recover this request with the benchmark controller before retrying.");
    Environment.ExitCode = 1;
    return;
}
var capture = start.Response!.Value.GetProperty("result").GetProperty("capture_guid").GetGuid();
Console.WriteLine(capture);
```

On success, the example leaves the recording Armed. Keep `idle.SessionId` and `capture`. Before each call below, read a new snapshot and check both GUIDs and `client.ControllerId` against it. Await each exchange and check its outcome before continuing.

1. Open a phase with `client.MarkAsync(snapshot, new MarkOptions(Label: "Transit", Begin: true))`.
2. End it with `client.MarkAsync(snapshot, new MarkOptions(End: true))` after checking that Transit is still the innermost phase. Omitting both selectors pins the innermost phase from that snapshot. Supply its `PhaseId` to require an exact match.
3. Use `client.StopAsync(snapshot)` to stop and publish. Check the saved recording and any annotation errors before calling `client.FinishAsync(snapshot)` to release it.

A local `ClientException` can reject an invalid selection before submission. If the exchange reports `RecoveryRequired`, use its request ID for [recovery](#recover-a-persistent-request) before retrying. A timeout after publication leaves the operation free to complete.

## Recover a persistent request

Use one name per independent workflow. `ControlClient.Open(installation)` selects `default`. All OS users with access to the same installation and name share its identity and pending requests. Use one portable directory name with the stored casing and no leading or trailing whitespace. The name must fit in 255 UTF-8 bytes. The [240-unit limit](../design/storage.md#110--cross-platform-path-length-measurement) applies to the complete generated paths. Keep the entire `BepInEx/Sounding/` directory together when moving the installation. A different capture destination does not move client state.

```csharp
using Sounding.Client;

var installation = Installation.Open(args[0]);
var client = ControlClient.Open(installation, "benchmark");
foreach (var id in client.PendingRequests())
{
    var result = await client.RecoverAsync(id, TimeSpan.FromSeconds(30));
    if (result.NothingPending) continue;
    Console.WriteLine($"{id} {result.Outcome} {result.ReasonCode} {result.Source}");
    if (result.Guidance is string guidance) Console.WriteLine(guidance);
}
```

The list is a snapshot. Another invocation may finish before recovery takes the lock. An empty list or `NothingPending` says only that there is no matching record. If another client holds the lock, expect `unconfirmed` with `request_in_use`. Try recovery again after that client finishes. Independent requests and live observations remain available.

### Controller identity example

First use creates `Client/Controllers/benchmark/controller.json` relative to `BepInEx/Sounding/`. Concurrent creators adopt the same GUID. Keep a damaged file intact for investigation. Replacing it with a fresh GUID cannot recover ownership. The player can still use manual takeover, and a separate observer can use the GUID constructor above.

```json
{
  "file_type": "sounding.client.controller",
  "schema_version": "1.0",
  "controller_name": "benchmark",
  "controller_guid": "985b4732-9f21-4ce5-a213-37610c4fb637"
}
```

### Pending mutation example

Before publishing a mutation, the client saves the complete request under the same controller. This example shows `Pending/ea886c91-d3cd-4328-89d0-7e85d56a0a33.json` after publication and before acknowledgement. Whitespace is expanded here for readability. Leave the stored bytes untouched.

```json
{
  "file_type": "sounding.client.pending",
  "schema_version": "1.0",
  "publication": "published",
  "acknowledgement": "waiting",
  "completion": null,
  "request": {
    "file_type": "sounding.external_control.request",
    "schema_version": "1.0",
    "command": "mark",
    "request_guid": "ea886c91-d3cd-4328-89d0-7e85d56a0a33",
    "session_guid": "0921acd0-0ab1-4b0f-9043-014d609b0ffa",
    "controller_guid": "985b4732-9f21-4ce5-a213-37610c4fb637",
    "sequence": 42,
    "capture_guid": "73eb411c-bc91-4e3d-bc61-3b02f9e27190",
    "expected_state_revision": 7,
    "created_at": "2026-10-01T12:00:00-05:00",
    "expires_at": "2026-10-01T12:00:10-05:00",
    "parameters": { "label": "Start comparison" }
  }
}
```

The client can update the sequence of a `prepared` request while it knows publication has yet to occur. It records `uncertain` before the rename and `published` after success. A matching pending operation can advance `acknowledgement` to `accepted`. A matching completion summary can fill `completion` while the original acknowledgement is missing. The operating system releases the lock on process exit. The presence of a lock filename alone tells you nothing about ownership.

Recovery validates the original response file first, even after a restart. Otherwise it can send a [read-only lookup](#recover-a-mutation) in the original session. A successful lookup may report a failed command. Check `Outcome`, `OriginalResult`, and `Source` for the original operation. Use `Lookup` for the query itself. A confirmed terminal result retires the record. Keep an unresolved or active record and check again later. A timeout, missing reply, or changed session alone cannot establish expiration.

During submission only, a matching completed operation with a missing acknowledgement permits an exact retry. The client allows up to two additional attempts after 500 ms and then one second within the original wait. Recovery never sends the saved command. Snapshot reads, live queries, and recovery lookups create no pending mutations.

## Discover installed commands

[Build the CLI](../building.md#build-and-test-the-standalone-cli) and run `sounding-cli help --json` without Steam, a game installation, or a controller. Check the process status and parse stdout as a single UTF-8 document. In [schema 1.0](../design/wire-format.md#92--common-cli-json-structure), `result.version` is the product version and `result.commands` describes the registered commands. The development build lists 20 commands. The following Python example works with a published executable on PATH.

```python
import json
import subprocess

process = subprocess.run(["sounding-cli", "help", "--json"], capture_output=True, check=True)
report = json.loads(process.stdout.decode("utf-8"))
assert report["schema_version"] == "1.0"
assert report["exit_code"] == process.returncode
print([command["name"] for command in report["result"]["commands"]])
```

Use `sounding-cli help help --verbose --json` to request a single definition and the usage notation. Read `reason_code` and `guidance` on rejection. For example, `sounding-cli hepl --json` exits with 2 and suggests `help`. A suggestion never runs a command. Keep stderr separate from stdout.

Forced termination or a failed write can leave stdout empty or incomplete. Discard partial JSON. The CLI stops writing to a failed stream. If Help succeeds but reporting fails, the process exits with 16 and explains the failure on stderr when possible. An existing nonzero status survives a reporting failure, including 6 for work in progress and 7 for an unknown outcome. Follow the [recovery rules](../design/external-control.md#50--cli-exit-code-precedence) before repeating an action.

## Check the installed and running versions

Use `sounding-cli --version` for the CLI number alone. For a report, run the commands below. Add `--live` only when you need a fresh reply from a controlled test session.

```sh
sounding-cli version --verbose --json
sounding-cli doctor --verbose --json
```

Read `exit_code` and `reason_code` even when a report contains partial results. The `result.source` field describes the strongest evidence available.

| Source | Interpretation |
|---|---|
| `client_only` | Read `cli_version` and `client_version`. A plugin version could not be established. |
| `installed_package` | `installed` describes files in the selected installation. The game may be closed. |
| `session_snapshot` | `last_known` is a saved observation. Check its timestamp in `recorder`. |
| `live_response` | `running` comes from a matching Capabilities reply. Compare it with `installed` before scheduling a restart. |

Treat null versions and revisions as unverified. Compare protocols and schemas independently of product versions. Doctor reports the saved control preference separately from the observed setting and launch override. Review `checks` for status, explanation, and guidance. Keep protected handshakes, pending requests, and existing recordings intact. A numbering preview reserves nothing. Write access remains unverified.

## Inspect a saved recording

Use a native library path on the machine running the CLI. The library can contain session folders from different installations. Start with the original recording and use `--annotated` to apply saved edits. Check the reported view and warnings before relying on the edited labels.

```text
sounding-cli sessions --root Captures --since 2026-12-01 --all
sounding-cli captures --root Captures --session S1 --has-phases true --json
sounding-cli inspect --root Captures --capture S1-C1 --phase P1 --exclusive --verbose
sounding-cli inspect --root Captures --capture S1-C1 --checkpoint latest --json
sounding-cli validate --root Captures --strict --verbose --json
```

The [complete Validate response](examples/validate.json) comes from the last command with one saved final and its checkpoint. The process returned 0. The original final had more observed frames than retained rows. The coverage finding explains this difference. For a phase, read `timing.samples` and `timing.percentile_scope` before comparing percentiles. The scope can be `exact`, `retained_window`, or `unavailable`.

Sessions and Captures return `total`, `returned`, and `complete`. Search and date filters apply before the default limit of 20. Dates include both endpoints and use the recorded local offset when known. New manifests preserve `session_start_local` and `capture_start_local`. Older recordings can use terminal evidence or the original session folder. Without that evidence, the reader flags the missing offset and uses UTC. Keep the GUIDs when combining libraries. A reference may identify more than one recording across installations.

Inspect and Validate select the latest saved recording by default and prefer its final. Use `--session 1 --capture 1`, `--capture S1-C1`, a GUID, or a unique hexadecimal prefix of at least eight characters. `first`, `previous`, and `latest` use stored times for recordings and actual sequences for checkpoints. Only `current` needs External Control and a live reply. To check a transferred ZIP, final directory, or completed checkpoint directly, use `--path` by itself in place of identity and location options. Preserve a damaged final and request an available checkpoint explicitly. A later tail may be missing.

| Validation classification | Process result |
|---|---|
| Valid | 0, including documented rollover, gaps, and unavailable observations. |
| Valid with warnings | 0 normally. With `--strict`, 1 and `strict_validation_warnings`. Review the affected supplementary evidence. |
| Invalid | 1 and `recording_invalid`. Preserve the original and verify any other representation separately. |
| Incompatible | 1 and `recording_incompatible`. Use a reader for the recorded schema. |
| Unable to validate | The underlying error code, such as 16 for denied file access. |

Use `inspect --verbose --json` to compare a checkpoint with the final. Under `result.details`, the initial context, latest context, scenario override, and transition count describe the selected cutoff. Retained scenario events include the previous and new contexts, elapsed seconds, and segment. Check lost event counts before assuming that every transition is still present.

For an offline .NET lookup, `new Sounding.Client.RecordingSelection(capture: "latest").Resolve(root)` returns the chosen path, identities, and optional sequence. Pin that result for the operation. Confirm the manifest identities when opening the source. Selection alone provides no integrity guarantee.

## Verify a running session

Use the standalone executable from a terminal on Windows or natively on Linux for a Proton player. The CLI discovers the installation through Steam. Keep [External Control](user-guide.md#publish-recorder-state) restricted to controlled tests. Reading Status, Capabilities, or Wait requires no stored controller. A live query uses the shared slot and a transient identifier. It consumes a sequence without taking ownership.

The complete JSON examples below come from one Windows run of build `0.2.21.3`. Compare `result.recorder.source`, `observed_at`, and `state_revision`. Use the session and capture GUIDs for identity. Names and short references are display and selection aids.

1. [Snapshot Status](examples/status-snapshot.json) came from `sounding-cli status --json` before the first recording. Null references are expected. The command issued no request. A stale file can still be readable.
2. [Live Status](examples/status-live.json) came from `sounding-cli status --live --verbose --json` in the same Idle session. The command issued one matching request. Idle provider definitions alone leave the measurements unverified. A failed live check can include the last snapshot, with no claim of responsiveness.
3. [Recover](examples/recover.json) came from `sounding-cli recover --verbose --json` after an Export acknowledgement was withheld. The lookup used sequence 20 and retrieved the result of sequence 15. The original response observed Frozen. Its timestamp predates recovery. The separate Finish that followed released the capture. Reading a matching response file directly would require no lookup.

`capabilities --verbose --json` lists the CLI parameters separately from the in-game commands. A current observation supplies configuration, limits, and measurement evidence. Inspect each provider’s `state` and `reason`. A valid zero is available. Limited readings carry a restriction. Unavailable, unsupported, disabled, and unverified measurements differ as defined in [§30](../design/cli.md#30--inspection-command-2-of-5--capabilities). The active or frozen capture supplies the current samples. Without a session, a local StreamingAssets package can establish its assembly version. Matching metadata identifies known build support. A client-only report leaves plugin and measurement support unverified.

Use `wait --for checkpoint --session S1 --capture C1 --timeout 90 --json` for a published checkpoint. A staged write cannot satisfy the condition. Wait checks immediately, polls snapshots at 250 ms, and asks for a live observation when the condition matches. An unmet deadline returns 8. A handled Ctrl+C returns 9. Check the target again after any session or capture mismatch.

For pending mutations, use the same [persistent controller](#recover-a-persistent-request). With several pending requests, read `result.pending_requests` on exit 2 and select one with `--request`. The original operation determines the status, even if the lookup itself succeeded. Exit 6 indicates confirmed work in progress. Exit 7 leaves the outcome uncertain. Preserve the pending record in either case. A confirmed failed Export requires an explicit retry by its owner.

## Choose an interface

| Goal | Start with |
|---|---|
| Run a benchmark from a shell, Python, or CI agent | Use [Help](#discover-installed-commands) to discover support. Use [separate commands](#bracket-a-workload-yourself) for a workload you control. Use [Run](#one-timed-recording) for a fixed duration. |
| Build a .NET orchestrator | Use [Sounding.Client](#read-a-session-from-net) for discovery, snapshots, and live queries. Use a [persistent controller](#recover-a-persistent-request) to check an unresolved request without submitting the mutation again. [Library delivery](../design/client-tasks.md#153--task-222j--package-document-and-verify-the-client-library-and-cli) |
| Read data in a spreadsheet, dashboard, or trace viewer | Validate a saved item, then import the manifest and applicable CSVs. Reading offline requires no control of a running game. |
| Implement another transport client | Follow the [filesystem protocol](../design/external-control.md) and [file contracts](../design/wire-format.md). Preserve controller state across process restarts. |

The player continues to render. Automation controls recording. Arrange the game workload separately. Sea Power CLI integration remains an [open investigation](../design/later-milestones.md#164--task-34d--investigate-sea-power-cli-interoperability-and-integration). There is no dependency on it for this workflow.

## Prepare a machine

Start with the [complete development package](../building.md#build-stage-and-test).

1. Follow the [native execution, copying, and update instructions](user-guide.md#run-the-packaged-tools). Use the path of the exact executable under test. A copy on PATH can outlive its original package.
2. Use the actual installation in the Steam library. On Linux, run the native client against the installation used by Proton. Check exact path casing. A Wine drive letter cannot identify a shared directory.
3. Opt in at game launch with `--sounding-external-control`. See [persistent settings](user-guide.md#publish-recorder-state). Run `sounding-cli version`, `sounding-cli doctor --live`, and `sounding-cli capabilities`. Confirm version compatibility, required measurements, and a responsive recorder. Verify storage separately. Doctor leaves write access untested.
4. Give each independent workflow a persistent controller name. The example uses `benchmark`. Serialize mutations per controller. A second process using that name can encounter pending work from a previous invocation.

## One timed recording

Use `sounding-cli run --duration 300` for five minutes. Supply positive whole seconds, starting at one. Run uses continuous mode. Omit `--mode` even for continuous recording. For a hitch trigger, use `start --mode freeze-on-hitch`. Run shares the session name, capture name, scenario, preset, and checkpoint rules with Start. Checkpoints default to off. Choose an interval of at least 30 seconds and an optional limit of 1 to 480 (default 30). Use `--verbose` for progress on stderr and `--json` for one result on stdout.

The in-game monotonic clock starts when sampling succeeds. Simulation speed, mission rewinds, and acknowledgement delays leave the deadline unchanged. Pauses and loading count. A late update can extend the actual duration. Compare `result.actual_duration_seconds` and `overshoot_seconds` with `measurements.observed_ticks`, `gap_ticks`, and `frequency_hz`. A communication timeout applies per response, normally 30 seconds or 120 for publication. It never shortens the recording.

If the session snapshot disappears or becomes inaccessible after Start succeeds, Run can lose contact while the recorder is still sampling. When the outcome is unknown, expect `unconfirmed` (exit 7). A `path_not_found` or `permission_denied` entry in `errors` can describe the failed snapshot read. Check the original capture's live status and available checkpoints before retrying. Use Recover only if `recovery_required` is true.

This Python example assumes a repeatable workload is already active. The game schedules cutoff. The client verifies Frozen, publishes, validates the returned ZIP or directory and its SHA-256 checksums, and confirms release and Idle. Avoid an unconditional Finish in a cleanup block.

```python
import json
import subprocess

def invoke(*args):
    process = subprocess.run(
        ["sounding-cli", *args, "--json"],
        capture_output=True, text=True, encoding="utf-8", check=False,
    )
    try:
        response = json.loads(process.stdout)
    except json.JSONDecodeError as error:
        raise RuntimeError(
            f"Missing complete reply (status {process.returncode}). "
            "Inspect pending requests before resubmitting."
        ) from error
    if response["schema_version"].split(".")[0] != "1":
        raise RuntimeError("Unsupported CLI schema")
    if (process.returncode != 0 or response["exit_code"] != 0
            or response["outcome"] != "succeeded"):
        raise RuntimeError((process.returncode, response["reason_code"],
                            response["guidance"], response.get("result")))
    return response

invoke("wait", "--for", "ready", "--timeout", "90")
run = invoke("run", "--controller", "benchmark", "--duration", "60",
             "--name", "Camera pan", "--checkpoint-interval", "30")
capture = run["result"]["target"]["capture_guid"]
print(capture, run["warnings"])
report = invoke("inspect", "--capture", capture)
print(report["result"])
```

The [complete Armed snapshot](examples/session-timed.json) came from this script with the copied Linux executable and a Proton player at the main menu on 0.2.27.9. The session had already allocated 20 captures. The new Start used sequence 115, a null request target, and controller `benchmark`. The resulting capture was `S0001-C0021`. Its first snapshot has zero frames and unverified measurements. At 10,000,000 ticks per second, the next checkpoint is 300,000,000 ticks after Start. The saved checkpoint covered 30.0143484 seconds. The final covered 60.0150614 seconds. Both passed strict validation, and the recorder returned to Idle. Use the returned GUID to select the recording.

Compare the [successful Run](examples/run.json) and [interrupted Run](examples/run-interrupted.json) results. The original recording stays identified by `target` after `recorder` returns to Idle. Valid and Valid with warnings allow Finish when the same owner still holds the recording and there are no unsaved edits. Check the warnings and coverage even on success.

Both examples come from Sounding 0.2.26.2 on Windows with Red Sea Breakout paused. The first command recorded 35.008997 seconds and completed one checkpoint. The second received Ctrl+C after sampling began and saved 3.1837916 seconds. Both ZIPs passed validation. Only the first command completed its requested duration.

```console
sounding-cli run --duration 35 --name Transit --checkpoint-interval 30 --checkpoint-limit 1 --timeout 10 --verbose --json
sounding-cli run --duration 60 --name partial --verbose --json
```

- Ctrl+C during sampling requests Stop and an early save. Check publication, validation, checksums, and release separately. A partial success returns 9. Disk full takes precedence with 16. An unresolved operation returns 7, or 6 when confirmed active. Check `interrupted` and the original diagnostics in each case.
- Use `recover` with the same controller for a missing acknowledgement, including Finish. Recovery resolves one request. Check live state before continuing. Never launch a replacement Run to recover an earlier one.
- After a forced client exit, wait for the same owned capture to freeze. A timer cannot publish or release it. Use [explicit Export and validation](#freeze-and-export-separately), then Finish when eligible. Retry a confirmed failed publication explicitly. Preserve damaged files, unsaved edits, and Frozen ownership on failure. Leave manual control with the person who took over.
- A confirmed game exit during recording returns 17. Loss of contact alone leaves the result unknown (7). Inspect the reported checkpoints for that capture. A forcibly terminated client may leave only an operating system status.

Save the full responses, diagnostics, native status, and workload metadata with your run. Use the target GUID even after release clears the current recorder identity. If a client dies, a game-side cutoff can still occur. Recover the outcome before changing the recording. A handled interruption can leave a valid shorter recording and exit with code 9. Reject that run from fixed-duration comparisons.

## Bracket a workload yourself

Use the [packaged executable for your OS](#prepare-a-machine). Run each command separately. Check the process exit code, JSON `exit_code`, `outcome`, and target before continuing. Keep a finite process deadline that allows time for the command's own timeout. On a failure, incomplete output, or unexpected identity, stop and [preserve the evidence](#handle-failures-without-duplicating-work).

```text
sounding-cli wait --for ready --timeout 30 --json
sounding-cli version --live --verbose --json
```

Save `result.recorder.session_guid` from Wait as `SESSION_GUID`. Check that Version reports the same session and [compatible running components](#check-the-installed-and-running-versions). Ready confirms a responsive recorder. Check Start eligibility separately.

```text
sounding-cli wait --for startable --timeout 30 --session SESSION_GUID --json
sounding-cli status --live --json
sounding-cli start --mode continuous --preset baseline --name Transit --controller benchmark --session SESSION_GUID --json
```

Before Start, check the same session, Idle state, null owner, and `result.configuration.can_arm`. Once Start confirms Armed, use `result.target.capture_guid` for `CAPTURE_GUID`. Keep the assigned session reference and the controller GUID. Each recording action must use that controller. Live queries can use separate observer identities and consume numbers in the same `result.requests[].sequence` series.

```text
sounding-cli mark --begin --label "Camera pan" --controller benchmark --capture CAPTURE_GUID --session SESSION_GUID --json
sounding-cli mark --begin --label Zoom --note Entering --controller benchmark --capture CAPTURE_GUID --session SESSION_GUID --json
sounding-cli mark --label "Harbor visible" --category Air/Sea --controller benchmark --capture CAPTURE_GUID --session SESSION_GUID --json
sounding-cli mark --end --phase P0002 --note Done --controller benchmark --capture CAPTURE_GUID --session SESSION_GUID --json
sounding-cli mark --end --controller benchmark --capture CAPTURE_GUID --session SESSION_GUID --json
sounding-cli stop --controller benchmark --capture CAPTURE_GUID --session SESSION_GUID --json
```

Use the inner Begin's `result.phase_id` in place of `P0002` if it differs. End without a selector, with `--label`, or with `--phase` pins the innermost phase. A changed target fails without closing its replacement. Mark preserves request, receipt, and application times separately. Use the applied elapsed time on the recording timeline.

Stop leaves the published capture Frozen and owned. For the default storage layout, resolve its `result.destination` relative to the selected installation's `BepInEx` directory. Substitute the resulting native path for `PUBLICATION`. Check this exact file or directory even if another recording has become the latest.

```text
sounding-cli validate --path "PUBLICATION" --strict --json
sounding-cli validate --capture CAPTURE_GUID --json
sounding-cli inspect --path "PUBLICATION" --json
sounding-cli status --live --json
```

Require successful validation, including the checksums. Match both GUIDs and the cutoff across the two validations and Inspect. Review frame coverage, gaps, bookmarks, and completed phases. Check that live Status still shows the same Frozen target, controller, and destination without unsaved edits. Only then release it.

```text
sounding-cli finish --controller benchmark --capture CAPTURE_GUID --session SESSION_GUID --json
sounding-cli wait --for idle --timeout 30 --session SESSION_GUID --json
sounding-cli status --live --json
```

Finish identifies the released capture in `result.target`. Confirm that live Status reports `idle` in `result.recorder.recorder_state`, with a null capture GUID, owner, and controller. To record again in this process, repeat from `wait --for startable` with the same session and controller. Give the second capture its own name and marks, and use its new GUID and returned path. Inspect both paths again after release. The first publication should still have its original SHA-256.

Start defaults to continuous baseline recording with checkpoints disabled. Use `--session-name`, `--name`, and `--scenario` for descriptions. Choose `--mode freeze-on-hitch` to retain the trigger and tail. `--preset baseline` is the available preset. Use `--checkpoint-interval 30 --checkpoint-limit 1` for one checkpoint. The minimum interval is 30 whole seconds. The optional limit is 1–480 and defaults to 30. Sampling continues after the limit.

Stop waits up to 120 seconds by default. A confirmed publication failure permits an explicit new Stop. Repeating Stop after success checks the existing file without rewriting it. If the original path is missing, Sounding checks up to four similarly named siblings among the first 64 entries in that session folder. Only a verified matching recording establishes relocation. Otherwise the missing path remains the diagnosis. Resolve any discrepancy before release.

For performance comparisons, restart between runs to isolate retained game state.

## Freeze and export separately

After Start, substitute the returned GUID for `CAPTURE_GUID`. Check each result before continuing.

```text
sounding-cli freeze --controller benchmark --capture CAPTURE_GUID --json
sounding-cli export --controller benchmark --capture CAPTURE_GUID --verbose --json
sounding-cli validate --capture CAPTURE_GUID --strict --json
sounding-cli finish --controller benchmark --capture CAPTURE_GUID --json
```

Freeze keeps the original two-second deadline in either mode. A Tail acknowledgement frees the request slot. The CLI waits for a matching Frozen observation and checks ownership. Another invocation can mark, stop, or cancel in the meantime. Check `result.target`, `result.recorder`, and `result.requests`. A successful Freeze can report a publication if Stop intervened. Inspect `short_prehistory`, `tail_frame_drops`, and `truncated_phases` at cutoff.

The default response wait is 30 seconds for Freeze, Cancel, and Discard, and 120 seconds for Export. Override it with `--timeout` in seconds. On exit 7, use Recover if `recovery_required` is true. A recovered Freeze can establish initiation alone. If initiation was acknowledged and cutoff is unconfirmed, check the same owner and use `sounding-cli wait --for frozen --capture CAPTURE_GUID`. Stop automation if ownership changes or the target disappears.

Export requires the current owned Frozen recording. Check `destination`, `format`, `checksums_generated`, and `annotation_error` separately. A successful final publication can leave unsaved edits. Preserve the recording and resolve the edits before Finish. On a confirmed write failure, fix access and retry with Export or Stop. Both keep the original format and destination. Both verify existing output without rewriting it. Resolve missing, moved, or mismatched output before release.

Use `sounding-cli cancel --controller benchmark --capture CAPTURE_GUID --yes --json` to abandon live data before cutoff. A sealed checkpoint can finish first. Check `checkpoints_preserved`, `failed_checkpoints`, and `last_checkpoint_error`. Use `sounding-cli discard --controller benchmark --capture CAPTURE_GUID --yes --json` to release a Frozen recording even after a failed export. This abandons unsaved annotations. Check `annotations_discarded`, `publication`, and `ownership_released`. Saved files survive both commands.

Without `--yes`, JSON or redirected input returns `confirmation_required` (2). In a terminal, No or Enter returns `confirmation_declined` (3). Handled Ctrl+C during the prompt returns `user_interrupted` (9). These decisions submit no request. On a changed target or revision, inspect again and get fresh confirmation. Closing returns busy (4). Writing blocks Freeze and Export as busy and rejects Cancel and Discard (3).

In .NET, `await client.FreezeAsync(snapshot)` returns the initiation exchange. Check the selected GUIDs and controller on fresh observations until Frozen, then use `await client.ExportAsync(frozen)`. Pass the snapshot you presented before consent to `CancelAsync(snapshot, confirmed: true)` or `DiscardAsync(snapshot, confirmed: true)`. The recorder checks the original revision again at application.

Both methods reread the snapshot before submitting the confirmed action. Cancellation during that read can throw `OperationCanceledException` before this call publishes anything. Once submission begins, check the returned exchange for `user_interrupted` and `RecoveryRequired`. Stopping the wait cannot undo a release the recorder has accepted.

## Handle failures without duplicating work

Read one JSON document from stdout. Keep stderr separate. Check the native termination status as well as [exit codes](../design/external-control.md#49--cli-exit-codes-and-native-termination-reporting), [precedence](../design/external-control.md#50--cli-exit-code-precedence), and the [JSON envelope](../design/wire-format.md#92--common-cli-json-structure). Branch on reason codes. Display the message and guidance to an operator. Preserve warnings on success.

| Observation | Response |
|---|---|
| Busy, rejected, or expired | Check readiness, ownership, target, and the specific reason. Leave another client’s request alone. |
| In progress, unconfirmed, or no complete output | Inspect `status --live`. Use `recover --controller benchmark` for the original request. Select its request GUID if ambiguous. Check the original operation’s result even after the query returns. |
| Publication failed | Retain Frozen and fix access to the locked destination. After confirming failure, retry publication explicitly. Validate the exact result. |
| Recording interrupted | Use Captures and Inspect for the last completed checkpoint. Record its cutoff and missing tail. Use Recover for command outcomes only. |
| Manual takeover | End the automation path for that capture. The operator retains the recording. |

### For .NET and protocol implementers

Resolve the session and negotiate file versions before arming. Keep the library independent of Unity and the loader. Bind configuration, discovery, and a persistent controller to the installation. Pass structured results through to the host, including error source, observed state, and pending request IDs. The [client tasks](../design/client-tasks.md) own the concrete API, compilable examples, and cross-platform checks.

- Resolve `BepInEx/Sounding/Control/session.json`. Inspect its age and revision. A readable snapshot alone cannot establish liveness. Treat changes of session GUID as a new recorder.
- Keep the persistent controller and atomic pending records under `Sounding/Client/Controllers/`. Pin command, request GUID, session, controller, sequence, capture, and expected state. Persist recovery information before publishing a mutation.
- Respect the shared slot. Publish `Control/request.json` atomically on its destination volume. Validate the matching `Control/Responses/<request_guid>.json` before consuming a result. Follow [slot release](../design/external-control.md#52--external-control--shared-request-slot-release) and [request locking](../design/external-control.md#67--external-control--request-specific-locking) exactly.
- An exact retry keeps the original payload, identity, sequence, and deadline. Use the [bounded retry policy](../design/recording.md#13--automatic-retries-lost-acknowledgements-and-retention). Never generate a second Start or Mark merely because an acknowledgement is late. Read-only recovery cannot mutate the original recording.
- Check the [request](../design/wire-format.md#73--external-control--common-request-structure) and [response](../design/wire-format.md#74--external-control--common-response-structure) field sets separately from the CLI envelope. Preserve unknown additive fields where allowed. Reject unsupported major versions.

## Recording annotations

The development build writes one optional UTF-8 JSON file named `<capture_ref>.annotations.json` in the session directory. Omit the description from its name. A matching ZIP and extracted directory share it. Keep the recording checksums independent. Require the reference and **both** original GUIDs to match before applying edits. Never guess between conflicting copies.

The [1.0 writer](../../src/Sounding/AnnotationFile.cs) emits these fields in order. Match properties by name when reading.

| Fields | Meaning |
|---|---|
| `schema_version`, `session_guid`, `capture_guid`, `capture_ref` | Independent version string `"1.0"`, the two GUID strings, and a short reference such as `S0042-C0003`. |
| `created_utc`, `modified_utc` | ISO 8601 UTC timestamps. A replacement retains the creation time. |
| `overrides` | Array of `id`, `field`, and `value` strings sorted by ordinal ID, then field. Apply each pair at most once. A missing override restores the underlying value. Phases, recorded bookmarks, and added bookmarks accept `label`, `category`, and `note`. Only phases accept `closing`. |
| `note` | Investigation note for the recording. The empty string means no note. |
| `bookmarks` | Up to 512 entries in sequence from `A0001`. Each carries `id`, `ticks`, `frame`, `label`, `category`, and `note`. Use the original monotonic timebase. A retained frame uses its end tick. A marker without a frame has a null frame number. Apply overrides after reading these entries. |

The reader limits the file to 8 MiB. Labels, categories, entry notes, and investigation notes use the [recording text rules](../../src/Sounding/RecordingText.cs) with limits of 96, 32, 256, and 1,024 respectively. Ignore absent annotations. Report malformed, conflicting, or incompatible data separately and keep sound original measurements readable. Treat a compatible later 1.x file as read-only to preserve unknown fields.

Control reports `annotation_schema`, `unsaved_annotations`, and `annotation_error`. A failed annotation save may include `annotation_hresult`. Publication can succeed while edits remain unsaved. External Finish then rejects with `unsaved_annotations` and leaves the owner and recording intact. Confirmed Discard reports `annotations_discarded`. The CLI returns exit code 3 for this Finish rejection.

## Import a recording into another tool

1. Resolve the exact file with Captures. Validate with `sounding-cli validate --path "recording.zip" --json` using the real path. Keep input immutable. Read the one top-level directory inside the ZIP, or its uncompressed equivalent. Ignore incomplete staging data.
2. Use [manifest identity, kind, and coverage](../design/storage.md#96--shared-checkpoint-and-final-export-manifest). Distinguish schema 2.0 from the original numeric 1.0 and 1.1 fields. Retain the raw files and their per-file SHA-256 checksums. The supplementary capabilities report describes the historical environment.
3. Parse CSV by header with invariant numbers and proper quoting. Preserve missing reasons, units, dropped events, and segment boundaries. Join by recording identity and segment before frame or method keys. Use monotonic offsets for durations. Use UTC only to correlate clocks with verified alignment.
4. For a hitch dashboard, plot frame duration against elapsed time. Add bookmarks, phase boundaries, and gap indicators. Clip spans to the selected interval and keep worker lanes separate. Never sum nested inclusive times. Keep GPU arrival samples separate unless alignment is verified.
5. For an interrupted recording, show the latest completed checkpoint as a cumulative snapshot. Never add consecutive snapshots. Avoid subtracting maxima or percentiles. Label absent frame detail explicitly.
6. Load optional annotations only when their GUIDs match. Keep a way to view original values. Remove private labels, paths, logs, and free text from shared reports. Review the [third-party comparison guidance](../design/performance-analyzer-design.md#capture-format-and-external-tools) before combining external traces.

**Planned method detail.** [§167](../design/later-milestones.md#167--method-and-caller-analysis) requires versioned evidence in final exports. Check the declared format and coverage before using invocation records. Resolve a parent only within the same recording, generation, and thread. Use each endpoint's catalog revision. A missing relationship can reflect lost detail. Older recordings and summary-only checkpoints cannot establish that no calls occurred. Compare ordered method paths across runs, never invocation IDs.

[All 20 commands](user-guide.md#cli-reference) · [Failure and recovery scenarios](../design/qualification.md) · [Example verification](../design/wire-format.md#95--protocol-and-cli-example-assignments)
