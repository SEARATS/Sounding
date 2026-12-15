# External Control protocol and recovery

**Planned v1 behavior and acceptance criteria.** A new request, an exact retry, and a read-only recovery query serve different purposes. These rules keep them distinct when an acknowledgement disappears.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [48 · External Control — common command outcomes](#48--external-control--common-command-outcomes)
- [49 · CLI exit codes and native termination reporting](#49--cli-exit-codes-and-native-termination-reporting)
- [50 · CLI exit code precedence](#50--cli-exit-code-precedence)
- [51 · CLI output conventions](#51--cli-output-conventions)
- [52 · External Control — shared request slot release](#52--external-control--shared-request-slot-release)
- [53 · External Control — recorder state revision](#53--external-control--recorder-state-revision)
- [54 · External Control — shared request sequencing](#54--external-control--shared-request-sequencing)
- [55 · External Control — session publication recovery](#55--external-control--session-publication-recovery)
- [56 · External Control — stale and malformed requests](#56--external-control--stale-and-malformed-requests)
- [57 · External Control — persistent controller identity](#57--external-control--persistent-controller-identity)
- [58 · External Control — installation-wide client storage](#58--external-control--installation-wide-client-storage)
- [59 · External Control — pending request persistence](#59--external-control--pending-request-persistence)
- [60 · External Control — read-only recovery query](#60--external-control--read-only-recovery-query)
- [61 · External Control — on-demand live verification](#61--external-control--on-demand-live-verification)
- [62 · External Control — exclusive ownership per installation](#62--external-control--exclusive-ownership-per-installation)
- [63 · External Control — stale session handshake recovery](#63--external-control--stale-session-handshake-recovery)
- [64 · External Control — recovery evidence and reporting](#64--external-control--recovery-evidence-and-reporting)
- [65 · External Control — recovery query fields](#65--external-control--recovery-query-fields)
- [66 · External Control — recovery response fields and sources](#66--external-control--recovery-response-fields-and-sources)
- [67 · External Control — request-specific locking](#67--external-control--request-specific-locking)
- [68 · External Control — session and capture identity fields](#68--external-control--session-and-capture-identity-fields)
- [69 · Temporary manual recording identities](#69--temporary-manual-recording-identities)
- [70 · Partial session number allocation failures](#70--partial-session-number-allocation-failures)

## 48 · External Control — common command outcomes

Use the following seven outcomes consistently across the External Control protocol, Sounding.Client, and the CLI. Distinguish evidence supplied by Sounding from what the client can establish locally.

| Outcome | Meaning |
|---|---|
| `succeeded` | The requested operation completed successfully. |
| `failed` | Sounding accepted the operation and confirmed a failure. For a Wait timeout (§78) or an interrupted Wait or Run (§82), the failure applies to the command. Report recording availability separately. |
| `rejected` | Sounding refused the operation before execution. Local CLI confirmation refusals under §83 also use this outcome without submitting the mutation. |
| `busy` | An occupied resource prevented the request from proceeding. |
| `expired` | The request was confirmed to have expired before acceptance. |
| `in_progress` | Sounding accepted the operation and it is confirmed to be underway. |
| `unconfirmed` | The client cannot establish whether the operation was accepted or completed. |

1. **Reporting.** Include the command, common outcome, and a specific reason code and human-readable explanation where applicable. Expose the target, recorder state, retry guidance, and need for recovery where known. Use consistent JSON fields and preserve command-specific results, including §39 validation classifications. See §49 for CLI exit codes, §74 for common protocol response fields, §§75–89 for the complete v1 primary reason-code inventory and its use, and §90 for warning and error objects.
2. **Evidence and deadlines.** An occupied slot establishes no failure of the operation holding it. A response timeout alone proves neither failure nor expiration. Accepted work continues after the client stops waiting. With evidence that an export is still running, report `in_progress`. With no reliable evidence of acceptance or completion, report `unconfirmed`. Keep controller inactivity independent of individual command deadlines.
3. **Recovery.** Preserve the original request information for pending and uncertain operations. Direct users to `sounding-cli recover` under §37 before attempting a replacement action. A confirmed failure can instead provide specific corrective steps and guidance for an explicit retry where allowed, as in §§24 and 47.

## 49 · CLI exit codes and native termination reporting

The standalone CLI uses the following assignments across Windows and Linux. Keep the §48 command outcome, command-specific result, error source, and observed native status available separately. The plugin runs inside Sea Power and has no independent process exit code.

| Code | Meaning |
|---:|---|
| 0 | Success |
| 1 | Confirmed command failure |
| 2 | Invalid usage or arguments |
| 3 | Rejected |
| 4 | Busy |
| 5 | Expired before acceptance |
| 6 | In progress |
| 7 | Unconfirmed |
| 8 | Wait condition timed out |
| 9 | Handled user interruption, including a shortened Run saved successfully under §46 |
| 10 | Handled recoverable error with an unidentified source |
| 11 | Sounding plugin error |
| 12 | Sounding CLI or client library error |
| 13 | Modding dependency error, including Keel, BepInEx, or HarmonyX |
| 14 | Sea Power or Unity error |
| 15 | Runtime or compatibility layer error, including .NET, Mono, Wine, or Proton |
| 16 | Operating system error, including filesystem, permissions, or system resource failures |
| 17 | Confirmed external signal or system event interrupted the operation while the CLI survived |
| 18–98 | Reserved for future Sounding use |
| 99 | Final fallback for errors outside the defined categories |
| 100–125 | Unassigned |
| 126–127 | Reserved for shell execution errors |
| 128–255 | Reserved for signal-related and system-reported statuses |

1. **Handled errors.** Recoverable means the affected component handled the error without unexpectedly terminating. Establish retry safety independently. Preserve the error source and original native error when available. For example, an export prevented by a full disk can report `failed`, code 16, and the observed OS error. If a workaround allows success, return 0 with a warning identifying the affected category, subject to the approved strict validation rule in §39.
2. **Linux.** Preserve the distinction between an interruption handled by the CLI and termination by a signal. [Bash](https://man7.org/linux/man-pages/man1/bash.1.html) reports fatal signal termination as 128 plus the signal number. Examples on Linux x86-64 include SIGHUP (129), SIGINT (130), SIGQUIT (131), SIGABRT (134), SIGFPE (136), SIGKILL (137), SIGSEGV (139), SIGPIPE (141), and SIGTERM (143). [Signal handling limits](https://man7.org/linux/man-pages/man7/signal.7.html) prevent a process from catching SIGKILL. Forced termination can prevent cleanup and final output.
3. **Windows.** Preserve observed [console control events](https://learn.microsoft.com/en-us/windows/console/handlerroutine) and [native process termination codes](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getexitcodeprocess) when available. Keep their platform-specific meaning.
4. **Attribution.** Identify which process was affected where known. If the CLI survives a confirmed external termination of Sea Power that interrupted the operation, report code 17 with the observed event. A lost connection alone cannot establish a signal, a crash, or a particular cause. Report 7 when the outcome remains unconfirmed without such evidence.

## 50 · CLI exit code precedence

1. **Unresolved operations.** Prioritize the original operation's recovery needs over secondary errors. Use 6 when accepted work is confirmed to be in progress and 7 when its outcome cannot be established. For example, if an OS error prevents reading an export reply and the outcome remains unknown, return 7 and preserve the OS error and request identity.
2. **Confirmed results.** Use the most specific applicable code in §49. A wrong-state rejection returns 3. An export that fails because the disk is full returns 16. A caught Sounding plugin exception that prevents publication returns 11. A successful export with an unavailable optional measurement returns 0 with the limitation disclosed.
3. **Interrupted Run.** Return 9 when a handled Ctrl+C saves and releases the partial recording successfully. If subsequent work fails or its result is uncertain, return the applicable failure or recovery code instead. Preserve the interruption, cause, recording availability, and recorder state where known.
4. **Recover.** Return 0 when there is nothing pending. When recovery establishes the original result, return the code applicable to that result. Preserve the distinction between a confirmed original failure and an unresolved operation.
5. **Fallbacks.** Use 1 for an expected, confirmed command failure without a more specific applicable category, such as validation finding corrupted measurements. Use 10 for an unexpected but handled recoverable error whose source is unknown. Use 99 only when no defined classification applies. See §81 for the corresponding fallback reason codes.
6. **Secondary information.** Return one process exit code. Preserve the common outcome, specific cause, secondary errors, and relevant circumstances in structured results. See §92 for the common CLI JSON fields.

## 51 · CLI output conventions

1. **Streams.** Send requested data, reports, and command results to standard output (stdout). Send progress, diagnostics, warnings, and human-readable errors to standard error (stderr). Use the exit codes and precedence in §§49–50.
2. **JSON.** With `--json`, emit one complete JSON document on stdout for success and failure whenever the CLI can finish reporting. Use the common structure in §92, including warnings and errors under §§90–91 and relevant command-specific results. Keep progress, terminal colors, and decorative formatting out of that stream. Forced termination can prevent a final result.
3. **Representation.** Use UTF-8 without a byte-order mark, `snake_case` property names, stable machine-readable identifiers and reason codes, native JSON numbers, Booleans, and nulls, explicit measurement units, and ISO 8601 timestamps with applicable UTC offsets.
4. **Verbosity.** Allow `--verbose` and `--json` together. Provide additional result detail while reporting progress separately on stderr. Preserve privacy, sampling frequency, instrumentation coverage, and persistent logging limits under §31.
5. **Non-interactive use.** `--json` disables interactive prompts even in a terminal. Cancel and Discard require explicit `--yes` in this mode. Without it, immediately report `confirmation_required` (2) under §83 and preserve the recording. Apply all existing target, ownership, and state checks with `--yes`.
6. **Scope.** Support text and JSON in v1. See §11 for excluded CLI output formats.

## 52 · External Control — shared request slot release

1. **Acceptance.** Keep one shared `Control/request.json` slot and the five-second slot wait under §12. Register a proposed mutation internally with the original request GUID, sequence, session, controller, capture where applicable, and full request contents. Require successful pending publication in `session.json` under §55 before execution. Release the slot after acceptance. A long operation can continue while the slot receives other requests.
2. **One outstanding mutation.** Allow only one accepted mutating operation in progress at a time. Keep its record until completion. The recorder can continue sampling after Start completes, and §23 permits authorized intervention after Freeze acknowledges initiation. A client waiting on a recorder condition does not hold the request slot. Add no command queue, separate service, or database.
3. **Concurrent requests.** Service eligible read-only queries, including live Status and Capabilities during an export. Reject conflicting mutations promptly under the command's state and ownership rules. Never queue a rejected Finish for execution after Writing ends. A later release requires a new eligible request.
4. **Duplicates and completion.** Match exact pending duplicates to the original operation under §§09 and 13. They share its eventual outcome and cannot initiate another write. Preserve pending and replay information across observers and rejections. Releasing the slot does not report command success. When the operation completes, retain its result and publish its own matching `Control/Responses/<request_guid>.json` atomically, independent of any subsequent slot occupant. Preserve recovery if acknowledgement publication fails.

## 53 · External Control — recorder state revision

1. **Session counter.** Publish a session-specific, increasing 64-bit `state_revision` alongside recorder state in `session.json`. Keep it independent of request sequence numbers. Each new mutating request carries the `expected_state_revision` observed when the client selected its target, before a slot wait or confirmation prompt.
2. **Changes.** Advance the revision on meaningful changes to command eligibility, including recorder state transitions, capture allocation and release, ownership changes and manual takeover, final publication success or failure, and changes affecting a pending confirmation. Frames, individual measurements, elapsed time, read-only queries, polling, and unrelated display changes do not advance it. Add no recurring per-frame work.
3. **Application.** Immediately before applying a new mutation, compare the expected revision to the current revision alongside the existing identity, ownership, and state checks. Reject a mismatch without mutation, even if the recorder has returned to the same named state. For example, a request pinned to Frozen at revision 42 is stale after Writing at 43 and Frozen at 44.
4. **Reporting.** Return `rejected` with exit code 3, explain that recorder state changed, and report the expected and current revisions. Advise checking current status and issuing a new command if appropriate. Never silently refresh the expected revision and resubmit the mutation.
5. **Replay.** Preserve the original expected revision on an exact retry. Recognize exact pending and retained completed requests under §§13 and 52 before applying the new-mutation revision check. Return the original outcome without repeating the operation even if that operation changed the revision.

## 54 · External Control — shared request sequencing

1. **Session sequence.** Publish `next_sequence` in `Control/session.json`. Use one 64-bit counter starting at 1 for each new session and continuing across captures. Mutations and live read-only requests from all clients share it. Ordinary snapshot reads submit no request and consume no sequence.
2. **Before publication.** A client competing for the slot may refresh the sequence while it knows the new request has never been published. Respect the existing five-second slot wait. Preserve the original session, controller, request identity, capture target where applicable, expected state revision, command parameters, and expiration deadline. Refreshing the sequence never renews the request or authorizes a different action.
3. **Once published.** The request is immutable. An exact retry keeps the original sequence and contents. If publication is uncertain, resolve that uncertainty before assigning a different number. Never renumber a published request to bypass a conflict or rejection.
4. **Consumption.** Require the next expected sequence for each new request. Processing a well-formed, correctly sequenced request for the current session consumes that number once, including when the command is rejected. Exact duplicates consume no additional number. Recognize pending and retained duplicates before checking a new request's sequence. Reject conflicting or out-of-order requests without advancing the counter.
5. **Completion order.** Sequence numbers order submissions. Replies may arrive out of order. For example, live Status 43 and Capabilities 44 can complete while Export 42 remains pending. Its completion leaves the next sequence at 45. Observers cannot displace the pending mutation or its retained replay result, and sequence advancement alone never changes the recorder state revision.

## 55 · External Control — session publication recovery

1. **Before execution.** A new mutation requires successful publication of pending progress and the next sequence in `session.json`. Retry a transient publication failure within the existing deadlines. Recheck eligibility and the original expected revision before applying the mutation. If publication remains unsuccessful, reject the command without executing it. Preserve sequence accounting under §54 and suspend new external mutations while the session snapshot cannot be published.
2. **Existing work.** Preserve the authoritative recorder, ownership, sequence, and request state in memory. Allow accepted operations, recording, scheduled cutoffs, checkpoints, and final exports to continue under their existing rules. Preserve Manual Control and its ownership safeguards. Publication failure alone never cancels or discards data, transfers ownership, releases a Frozen capture, or repeats an operation.
3. **Completed work.** Retain the original result for recovery if an acknowledgement or completion update cannot be published. Apply §§37 and 48 when evidence is incomplete. A client without reliable confirmation reports `unconfirmed` even if Sounding internally knows a command was rejected or completed.
4. **Automatic recovery.** Only while session publication is unavailable, attempt to publish the current coherent snapshot every five seconds in the background. Use the latest state, including any progress made during the outage. Resume normal command acceptance only after successful publication. Stop recovery attempts on success or teardown. Never execute a previously rejected command on recovery. This interval is independent of the five-second client slot wait.
5. **Notification.** Warn in the existing interface when visible. Explain that External Control is temporarily unavailable, existing recording operations continue, and Sounding will retry automatically. Log the first failure, aggregate repeated failures, and record successful recovery under §31.

## 56 · External Control — stale and malformed requests

1. **Recognizable requests.** For supported Sounding requests, follow §§13 and 54 for exact pending or completed duplicates. Reject prior-session requests, incorrect sequences, wrong controllers or captures, and invalid commands or parameters. Report expiration only for a confirmed expired, unaccepted request. Publish the appropriate response where trustworthy identifiers permit it. Safely release the slot after handling the request without changing the recording or removing a replacement request.
2. **Quarantine.** Only when Sounding can reliably identify a malformed request under §71 and meet all seven safeguards in §72, preserve the file in `Control/Quarantine/` and free the slot. Create the directory only when needed. Preserve diagnostic evidence without overwriting existing entries.
3. **Protected files.** Leave unsupported newer versions, unrecognized files, active or partial writes, files temporarily inaccessible due to sharing violations, and unrelated data untouched. Age alone never establishes ownership or safety. If a protected file blocks the slot, explain the problem and corrective steps in the existing UI, aggregated logging, and `sounding-cli doctor`.
4. **Retention.** Retain quarantined requests for seven days with a maximum of 32 files. Apply these internal v1 defaults through the existing bounded housekeeping at External Control initialization and every 15 minutes. Only recognized files quarantined by Sounding are eligible for automatic cleanup. Keep these limits separate from abandoned response and temporary file retention in §13.

## 57 · External Control — persistent controller identity

1. **Selection.** Commands that use a logical controller share an optional `--controller <name>` parameter. Omitting it selects the persistent `default` controller. For example, `sounding-cli start --controller agi-benchmark` and `sounding-cli stop --controller agi-benchmark` use the same controller across separate invocations.
2. **Identity.** Sounding.Client automatically creates and retains one controller GUID per game installation and controller name under §58. Coordinate simultaneous first use so clients obtain one consistent GUID. Reuse it across terminal sessions, CLI restarts, and game launches. Continue to pin each request to the correct live session and capture as applicable.
3. **Workflow isolation.** Separate pending requests by controller, including for Recover. Independent automation jobs must choose distinct names. Invocations that omit the option intentionally share the installation's default identity. The name selects a stored identity and provides a descriptive label. Only the GUID establishes controller identity for recorder ownership.
4. **Observers and recovery.** Keep read-only observer access independent of recording ownership. Preserve the manual takeover path if a controller identity is lost. Keep coordination local under §§08 and 11, with no accounts, passwords, authentication, or external services.

## 58 · External Control — installation-wide client storage

1. **Location.** Store Sounding.Client data under the active installation's `BepInEx/Sounding/Client/`. Use `Client/Controllers/` for the default and named controllers and keep each controller's recovery data with it. Both the Windows and native Linux clients resolve this location from the actual game installation. Use no per-user application data directory, installation path hash, or separate state directory beside the CLI executable.
2. **Scope.** Retain §57's default and optional named controllers. OS users with access to the same installation and controller name share its stored GUID and pending requests. Distinct names separate independent workflows. Keep session, capture, ownership, revision, sequence, and replay checks intact.
3. **Portability.** Keep controller identities with the Sounding data directory when the game installation moves. Preserve the existing BepInEx configuration location and planned M4 option to change the capture destination. Selecting another capture library does not redirect client state or live control.

## 59 · External Control — pending request persistence

1. **Controller files.** Create `BepInEx/Sounding/Client/Controllers/<name>/controller.json` automatically on first use, including for `default`. Use the versioning and atomic replacement conventions in §§03 and 06. Preserve the stored identity across CLI updates, game restarts, and installation moves.
2. **Mutations only.** Before publishing a mutating request, Sounding.Client atomically saves an individual `Pending/<request_guid>.json` under the selected controller. Coordinate access to each record under §67. Create `Pending/` only when needed. Read-only requests, including live Status and Capabilities, create no pending recovery files. Live queries still use the shared protocol and sequence under §54.
3. **Contents.** Preserve the request GUID and sequence, session and controller GUIDs, capture GUID where applicable, expected recorder state revision, original command and parameters, creation and expiration timestamps, and publication and acknowledgement progress. If §54 permits refreshing a sequence before first publication, ensure the persisted request matches the exact request about to be submitted.
4. **Lifecycle.** Retain the record during preparation, publication, acceptance, and execution. Validate and process the matching response before removing the completed request's record. Keep unresolved records across timeouts and client crashes for `recover` under §37. A saved record alone never establishes that the request reached Sounding or authorizes first execution after a crash.
5. **Persistence failure.** If the client cannot safely establish its controller identity or persist the pending mutation, refuse submission, report the applicable error, preserve existing records, and keep eligible read-only operations available.

## 60 · External Control — read-only recovery query

1. **Mechanism.** Implement a dedicated read-only operation inside the existing External Control protocol for `sounding-cli recover`. Keep the 20-command CLI inventory. After loading the selected controller's pending mutation, first check for a validated matching response file. Query Sounding only if needed and only in the original live session.
2. **Separate identities.** The query has its own request GUID and uses the next shared sequence under §54. It references the original mutation through the five fields in §65 within the original session and controller context. Preserve the pending mutation, recorder state, ownership, and retained replay evidence. The query creates no pending mutation file.
3. **Results.** Return the original success, failure, or rejection when established. If still executing, wait within the recovery deadline. Apply §64 to establish nonacceptance and report the outcome. Use §66 to distinguish the query result from the original outcome and identify the recovery source. If the original session ended, check retained replies and report the session change where relevant. Retain unresolved records when evidence is insufficient. Apply §§37, 48, and 50.
4. **No execution.** Recover can retrieve a result while the original admission window is open or after it expires. It never dispatches the original command, even if the client crashed between saving and publishing it. Exact replay under §13 remains a separate automatic communication retry mechanism.

## 61 · External Control — on-demand live verification

1. **Mechanism.** Use the existing request and response mechanism for fresh live verification, including when attaching after game launch. Read the candidate session GUID and next sequence from `Control/session.json`. Use a fresh request GUID and the shared sequence under §54. Reuse the requested live operation where possible. Add no heartbeat, separate CLI command, or recurring filesystem activity for verification.
2. **Matching.** Validate the reply against the intended session GUID, request GUID, controller GUID, sequence, and operation. Ignore unrelated replies. Confirm the session has not changed during verification. A matching reply establishes responsiveness at the time of observation. Snapshot presence, age, and unrelated activity cannot establish liveness.
3. **Read-only operations.** Status, Capabilities, Version, and Doctor request live verification only with `--live`. Historical inspection requires it for `current`. Wait verifies a live condition before reporting success. When a retained reply cannot establish the outcome, Recover may use its own read-only query against the original live session under §60. Preserve ownership and mutation replay information.
4. **Recording operations.** Target the intended live session and require a matching acknowledgement. Use the operation's own request and response for verification where possible. Preserve all identity, eligibility, revision, sequencing, deadline, and recovery safeguards.
5. **Outcomes.** Distinguish a verified response, known startup still in progress, confirmed disabled control, an unconfirmed stale snapshot, timeout, and a session change. Apply §89 to live availability before submission. Report a re-enable or restart that changes the targeted session during verification. Never silently redirect the request to the replacement session.

## 62 · External Control — exclusive ownership per installation

1. **Acquisition.** The first enabled Sounding instance to acquire the exclusive operating-system lock on `BepInEx/Sounding/Control/session.lock` owns External Control for that installation. Acquire it before publishing readiness or handling shared protocol files. The presence of the file proves neither ownership nor liveness. Separate installations are independent. Disabled External Control does not attempt to acquire the lock.
2. **Other instances.** If another instance holds the lock, keep Manual Control available and explain in the existing interface and log that another Sea Power instance is using External Control for this installation. Distinguish contention from an access or filesystem error. Only the owner may publish or retire the handshake, poll and process requests, issue responses, or perform protocol housekeeping. Keep one shared control directory without a CLI process selector.
3. **Release and restart.** On orderly disable, destroy, or quit, stop servicing requests, retire only the instance's own matching handshake while holding the lock, and release the lock last. A process crash releases the operating-system lock even if files remain. A new launch or plugin re-enable must acquire the lock and use a fresh session GUID before offering External Control.
4. **No automatic takeover.** An instance that lost contention stays manual-only even if the owner exits or crashes. It may try again on restart or plugin re-enable. No background lock polling or automatic promotion. The owner's five-second publication retry under §55 never transfers ownership.
5. **Recording independence.** Preserve coordinated session numbering across instances under §04. The installation lock grants no rights over a recording. Per-capture controller ownership and confirmed Take Manual Control under §08 remain unchanged.

## 63 · External Control — stale session handshake recovery

1. **Replacement.** After acquiring the installation lock under §62, publish a new `Control/session.json` if absent. If a previous session left a recognizable, valid Sounding handshake that is safe to replace under §06, atomically replace it without an age threshold or archive. A lock file or old timestamp alone never authorizes replacement.
2. **Fresh session.** Use a fresh session GUID and `next_sequence` of 1. Preserve persistent session numbering under §04. Never inherit the earlier session's recorder ownership, pending operations, or sequence.
3. **Protected files.** Leave damaged, unrecognized, incompatible, and otherwise unsafe handshakes untouched. Preserve §06 protections for newer formats. Keep Manual Control available, withhold External Control readiness, and explain the problem and corrective steps in the existing interface, logs, and `sounding-cli doctor`. The request quarantine under §56 does not apply to handshakes.
4. **Transient failures.** For a temporary publication failure, the lock owner follows §55's five-second recovery interval. Preserve the same new session identity across retries. A retry never permits overwriting a protected file.
5. **Other records.** Preserve response retention under §13 and client pending records under §59. Handle stale requests under §56. Never redirect old commands to a new session. A new handshake alone cannot settle a previous operation's outcome.

## 64 · External Control — recovery evidence and reporting

1. **Evidence.** Confirm nonacceptance from a validated rejection or expiration of the original mutation, or from conclusive sequence evidence in the original live session. Distinguish the original result from a refusal of a later retry or recovery query. Use the existing records and read-only query under §§37, 59, and 60. Add no separate persistent request history.
2. **Sequence evidence.** After the original admission deadline, Sounding may confirm expiration if the saved request is authoritative, there is no competing submission of that mutation, and the original live session still expects the saved sequence immediately before consuming the recovery query's sequence under §54. Acceptance would already have consumed that number. For example, if both the saved mutation and the fresh lookup use 42, the lookup can establish that 42 was unused before advancing the counter to 43. The two requests have distinct GUIDs.
3. **Uncertainty.** If the session now expects 45, the counter alone cannot identify which request consumed 42. A missing reply, elapsed deadline, empty slot, or session change alone proves neither rejection nor expiration. Where evidence is insufficient or contradictory, retain the pending record. Never dispatch the original mutation during recovery.
4. **Reporting.** Apply §§48–51 to the original mutation. Preserve the reason and applicable guidance in text and JSON.

| Evidence | Outcome | CLI exit code |
|---|---|---:|
| Confirmed original rejection | `rejected` | 3 |
| Confirmed expiration before acceptance | `expired` | 5 |
| Confirmed operation still executing when recovery stops waiting | `in_progress` | 6 |
| Insufficient or contradictory evidence | `unconfirmed` | 7 |
| Confirmed original completion | Original result | Applicable code |

## 65 · External Control — recovery query fields

1. **Query identity.** The read-only query under §60 uses the original session and controller GUIDs in its standard request fields. Give the query its own request GUID, next shared sequence under §54, and expiration. Keep the original mutation's sequence and deadline unchanged.
2. **Original request.** Include the following five fields in `original_request`, taken from the selected pending record under §59. Use the original target even if the recorder has since changed state.

| Field | Meaning |
|---|---|
| `request_guid` | GUID of the original mutation. |
| `sequence` | Original request sequence used for matching and §64 evidence. |
| `command` | Original command name. |
| `capture_guid` | Original target capture GUID, or JSON `null` when the command did not target an existing capture. |
| `expires_at` | Original admission deadline as an ISO 8601 timestamp with its UTC offset. |

3. **Read-only scope.** Keep the complete original request in the client's pending record. Omit the mutation's recording parameters, confirmation flags, and other executable instructions from the lookup. Receiving the reference never authorizes execution or extends the original deadline.

Example fragment for a `start` lookup

```json
{
  "original_request": {
    "request_guid": "4f397f82-6895-4876-8393-8cdf219aa412",
    "sequence": 42,
    "command": "start",
    "capture_guid": null,
    "expires_at": "2026-12-14T15:30:10-06:00"
  }
}
```

## 66 · External Control — recovery response fields and sources

The standard response fields describe the read-only recovery query. A successful lookup can establish that the original command failed. Include three additional fields.

| Field | Meaning |
|---|---|
| `original_request` | Echo the five identifying fields from §65 so the client can match the reply to the selected pending mutation. |
| `original_result` | Nest the original command's outcome, reason, guidance, and command-specific results where known. |
| `recovery_source` | Identify the evidence supporting the original outcome. |

| Recovery source | Meaning |
|---|---|
| `active_request` | Sounding confirms the original operation is underway. |
| `retained_result` | Sounding retains the original completed result. |
| `sequence_evidence` | The conditions in §64 establish expiration before acceptance. |
| `none` | The available evidence cannot establish the original outcome. |
| `response_file` | The client recovered a validated matching reply directly without sending a live query. Only the client reports this source. |

Apply §§50 and 64 to the original operation when choosing the CLI exit code. For example, a lookup can return `succeeded` with `recovery_source` set to `retained_result` and an original Export outcome of `failed` because the disk was full. The CLI returns 16 for that operating system error. If recovery cannot establish the original outcome, report `unconfirmed`, return 7, and preserve the pending record.

## 67 · External Control — request-specific locking

1. **Scope.** Sounding.Client uses an exclusive operating-system lock for each pending mutation under its controller. Acquire it before creating or recovering that request's record. The lock applies to the original request GUID, including when a lookup uses its own GUID. Unrelated requests and read-only inspections remain available under the existing protocol rules.
2. **Lifetime.** Hold the lock throughout submission, communication retries, response processing, and pending record cleanup. Keep the same protection across atomic record replacements and any allowed sequence refresh under §54. Release it when the invocation finishes, times out, or exits. A client crash releases the operating-system lock. Preserve unresolved records under §59. Add no background monitoring, lock expiration timer, or persistent request history.
3. **Recovery.** After acquiring the lock, reread and validate the selected pending record before relying on it, consuming a reply, or issuing a lookup. Use the current saved request for §64 sequence evidence. The lock excludes a competing client submission of that mutation. Acquisition alone establishes no outcome.
4. **Contention.** If another client holds the lock, immediately explain that it is handling this request and advise retrying recovery after it finishes. Leave the pending record and response untouched. When the original outcome remains unknown, report `unconfirmed` and return 7 under §50. Contention alone proves neither acceptance nor execution.

## 68 · External Control — session and capture identity fields

Always include the following six fields in `Control/session.json` and `status --json`. Use JSON `null` for unassigned values and unspecified names. In human-readable output, display **Unassigned** for an unassigned reference and **Unnamed** for an unspecified name where applicable. GUIDs remain authoritative for automation and ownership.

The example assumes both optional names were supplied before recording and remain unchanged during the recording.

| Field | Before the first recording | During the first recording | Back in Idle after Finish, Cancel, or Discard |
|---|---|---|---|
| `session_guid` | Assigned on enable | Same GUID | Same GUID |
| `session_ref` | `null` | `"S0042"` | `"S0042"` |
| `session_name` | `"AGI Testing"` | `"AGI Testing"` | `"AGI Testing"` |
| `capture_guid` | `null` | Assigned on arm | `null` |
| `capture_ref` | `null` | `"S0042-C0001"` | `null` |
| `capture_name` | `"Baseline"` | `"Baseline"` | `null` |

Names may be present before their references exist. Entering a name or reading Status allocates no number. Apply §§04–05 to allocation and naming. Returning to Idle clears the three current capture fields and preserves the three session fields. Keep any retained command result separate from the current capture.

## 69 · Temporary manual recording identities

1. **Fallback.** When Sounding cannot safely allocate a persistent session number for a manual recording under §04, warn the user and allow manual recording with a temporary identity. Automated recording still returns an explicit persistence error. Clearly identify temporary sessions in the interface, CLI, and inspection results.
2. **Format.** Use `TMP-` followed by the first 12 hexadecimal characters of the session GUID, skipping hyphens and displaying the characters in uppercase. Populate `session_ref` with a value such as `TMP-7F3A91C24B80`. Keep normal sequential capture numbering within that session, giving `capture_ref` values such as `TMP-7F3A91C24B80-C0001`. Apply the field lifecycle in §68 and the naming and path rules in §§03–05.
3. **Identity and collisions.** Preserve full session and capture GUIDs in metadata. Use them to distinguish collisions, apply §33 to ambiguous selections, and protect existing output from being overwritten. Exclude temporary references from persistent numbering reconciliation.
4. **Lifetime.** Keep the same temporary session reference for the remainder of the enabled session, even if persistence recovers. Never automatically renumber existing recordings. Temporary status applies only to numbering. Successfully saved recordings follow the usual retention and inspection rules.

Example storage layout

```text
Captures/
└── TMP-7F3A91C24B80_20261214-153045_AGI_Testing/
    ├── TMP-7F3A91C24B80-C0001_Baseline.zip
    └── TMP-7F3A91C24B80-C0002_Pop-Out.zip
```

## 70 · Partial session number allocation failures

1. **Reservation.** Complete all practical validation before reserving a session number for the first recording. Once successfully persisted, a reservation permanently consumes the number. Never roll back the counter or hold that number for a later arm.
2. **Failed first arm.** If initialization fails after reservation but before recording begins, leave `session_ref` as `null` under §68. Preserve the gap. For example, if Sounding persists 42 and the first arm fails, the next reservation is at least 43, even in the same enabled session.
3. **Uncertain persistence.** If the write outcome is uncertain, reconcile available allocation evidence under §04 before attempting another allocation. Preserve the highest credible reservation. Apply §69 when a persistent number cannot be safely assigned to a new manual session.
4. **Successful first arm.** Once recording begins, retain the assigned reference for the entire enabled session. A later storage, checkpoint, handshake, export, or acknowledgement failure never replaces it with a temporary reference or another number. A lost CLI acknowledgement leaves the recording's identity intact. Resolve the command outcome through the existing recovery rules.
