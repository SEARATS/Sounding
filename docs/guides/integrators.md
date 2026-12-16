# Automate a capture and integrate the results

**Design preview for developers.** The CLI, Sounding.Client, and schema 2.0 are planned for Milestone 2. The examples below describe the intended interfaces. Verify them against the packaged version before using them in a rig. For today’s M1 exports, use the [baseline reader](../building.md#reopen-a-capture-offline).

## Initial session snapshot

With [publication enabled](user-guide.md#publish-recorder-state), read `Sounding/Control/session.json` relative to the running player’s BepInEx root. Open the file for reading with replacement allowed, read one complete UTF-8 document, and close it. Reopen the path for the next observation. The writer replaces the file when the recorder changes. The observation time can remain unchanged throughout a long idle interval.

This complete [#25](https://github.com/SEARATS/Sounding/issues/25) example comes from a Proton launch with the enable flag and a saved setting of false. It shows the state after Keel startup, before the first arm. The flag applies only to that process.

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

Use the GUIDs to identify the enabled session and its current capture. Returning to Idle clears the capture fields. The session reference remains assigned. A new enable gets a new session GUID and starts at sequence 1. A stale file can survive an interruption. Neither its presence nor a lock filename proves that the owner is running. The [protocol](../design/external-control.md#61--external-control--on-demand-live-verification) requires a matching response for live verification.

## Controlled command verification

Build `0.2.4.1` accepts six commands for controlled tests on a disposable installation. Keep External Control off for ordinary use until [#27](https://github.com/SEARATS/Sounding/issues/27) adds deterministic replay, recovery, and housekeeping. No client or CLI ships in this build.

1. [Opt in](user-guide.md#publish-recorder-state) before launching. Wait for a fresh session and a successful live `status` or `capabilities` reply. Both are read-only. Use null capture and revision fields, an observer GUID, and empty parameters. The returned snapshot includes provider evidence from the latest retained observations in the current capture.
2. Send one [request](../design/wire-format.md#73--external-control--common-request-structure) at a time. Keep a stable controller GUID for the recording. Take the current session GUID, sequence, and revision from the snapshot. Use a fresh request GUID, an offset timestamp, and an admission deadline ten seconds later. Close a unique temporary sibling, then rename it to `request.json` without replacement. Wait for the [response](../design/wire-format.md#74--external-control--common-response-structure) under `Responses/<request_guid>.json`. Check all six matching fields before consuming your reply. Stop the test on uncertainty and preserve the evidence.
3. For `start`, use a null capture GUID and explicit `"mode": "freeze-on-hitch"`. Omitting the mode requests continuous recording, which remains unavailable until #29. The preset defaults to `baseline`. Optional strings include `session_name`, `name`, `scenario`, and `controller_name`. Session naming locks on the first export attempt. The scenario override applies to one capture. The controller name is for display.
4. Target the allocated GUID for `mark`, `stop`, and `finish`. Mark accepts optional `label`, `category`, and `note`. The current baseline manifest includes bookmark metadata and separate request, receipt, and application timestamps. The CSV marker timeline retains its existing columns. Use empty parameters for Stop and Finish. Stop publishes to the existing GUID-based directory and retains ownership. After a confirmed failure, correct the problem and submit a new Stop. Finish requires success and returns the released identity while the recorder returns to Idle.

These complete examples come from one Ubuntu/Proton menu test. The Start request selected freeze-on-hitch and supplied a scenario override. Mark and Stop followed before Finish.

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

## Choose an interface

| Goal | Start with |
|---|---|
| Run a benchmark from a shell, Python, or CI agent | Invoke the native CLI as a child process and consume JSON. |
| Build a .NET orchestrator | Use Sounding.Client for installation discovery, typed requests and results, persistence, replay, and read-only recovery. [Library delivery](../design/client-tasks.md#153--task-222j--package-document-and-verify-the-client-library-and-cli) |
| Read data in a spreadsheet, dashboard, or trace viewer | Validate a saved item, then import the manifest and applicable CSVs. Reading offline requires no control of a running game. |
| Implement another transport client | Follow the [filesystem protocol](../design/external-control.md) and [file contracts](../design/wire-format.md). Preserve controller state across process restarts. |

The player continues to render. Automation controls recording. Arrange the game workload separately. Sea Power CLI integration remains an [open investigation](../design/later-milestones.md#164--task-34d--investigate-sea-power-cli-interoperability-and-integration). There is no dependency on it for this workflow.

## Prepare a machine

1. Take `CLI/Windows/sounding-cli.exe` or `CLI/Linux/sounding-cli` from the complete mod. Run it in place or copy the executable alone to a directory on PATH. Check execute permission on Linux. Replace that copy when updating. No separate game assemblies are needed beside the tool.
2. Use the actual installation in the Steam library. On Linux, run the native client against the installation used by Proton. Check exact path casing. A Wine drive letter cannot identify a shared directory.
3. Opt in at game launch with `--sounding-external-control`. See [persistent settings](user-guide.md#publish-recorder-state). Run `sounding-cli version`, `sounding-cli doctor --live`, and `sounding-cli capabilities`. Confirm version compatibility, writable storage, required measurements, and a responsive recorder.
4. Give each independent workflow a persistent controller name. The example uses `benchmark`. Serialize mutations per controller. A second process using that name can encounter pending work from a previous invocation.

## One timed recording

This Python example assumes a repeatable workload is already active. It records one minute with periodic checkpoints. Run owns the recorder-clock cutoff, publication, validation, and conditional release. The caller never issues an unconditional Finish in a cleanup block.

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

Save the full responses, diagnostics, native status, and workload metadata with your run. Use the target GUID even after release clears the current recorder identity. If a client dies, a game-side cutoff can still occur. Recover the outcome before changing the recording. A handled interruption can leave a valid shorter recording and exit with code 9. Reject that run from fixed-duration comparisons.

## Bracket a workload yourself

Use the following commands one at a time. Check success and the target identity after every operation. Start the workload only when Start confirms the recorder is ready. Substitute the returned GUID for `CAPTURE_GUID`.

```text
sounding-cli start --controller benchmark --name "Transit" --mode continuous --json
sounding-cli mark --controller benchmark --begin --label "Camera pan" --json
sounding-cli mark --controller benchmark --label "Harbor visible" --json
sounding-cli mark --controller benchmark --end --json
sounding-cli stop --controller benchmark --json
sounding-cli validate --capture CAPTURE_GUID --json
sounding-cli finish --controller benchmark --json
```

After Stop, confirm publication, validation, and the same owned Frozen recording before Finish. Check Idle before starting the next capture. A fresh capture in the same session has a new GUID. For a short tail, use Freeze, then Export. For performance comparisons, restart between runs to isolate retained game state.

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

## Import a recording into another tool

1. Resolve the exact file with Captures. Validate with `sounding-cli validate --path "recording.zip" --json` using the real path. Keep input immutable. Read the one top-level directory inside the ZIP, or its uncompressed equivalent. Ignore incomplete staging data.
2. Use [manifest identity, kind, and coverage](../design/storage.md#96--shared-checkpoint-and-final-export-manifest). Distinguish schema 2.0 from the original numeric 1.0 and 1.1 fields. Retain the raw files and their per-file SHA-256 checksums. The supplementary capabilities report describes the historical environment.
3. Parse CSV by header with invariant numbers and proper quoting. Preserve missing reasons, units, dropped events, and segment boundaries. Join by recording identity and segment before frame or method keys. Use monotonic offsets for durations. Use UTC only to correlate clocks with verified alignment.
4. For a hitch dashboard, plot frame duration against elapsed time. Add bookmarks, phase boundaries, and gap indicators. Clip spans to the selected interval and keep worker lanes separate. Never sum nested inclusive times. Keep GPU arrival samples separate unless alignment is verified.
5. For an interrupted recording, show the latest completed checkpoint as a cumulative snapshot. Never add consecutive snapshots. Avoid subtracting maxima or percentiles. Label absent frame detail explicitly.
6. Load optional annotations only when their GUIDs match. Keep a way to view original values. Remove private labels, paths, logs, and free text from shared reports. Review the [third-party comparison guidance](../design/performance-analyzer-design.md#capture-format-and-external-tools) before combining external traces.

[All 20 commands](user-guide.md#cli-reference) · [Failure and recovery scenarios](../design/qualification.md) · [Example verification](../design/wire-format.md#95--protocol-and-cli-example-assignments)
