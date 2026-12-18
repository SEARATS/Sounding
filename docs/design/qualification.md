# Unattended qualification and milestone exit

**Planned v1 behavior and acceptance criteria.** Use the packaged tools for integrated checks. Reuse accepted evidence where it covers the same behavior. Run command recovery, storage recovery, and interruption scenarios separately.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [154 · Phase 2.3 task split and implementation order](#154--phase-23-task-split-and-implementation-order) · [#32](https://github.com/SEARATS/sp-sounding/issues/32)
- [155 · Task 2.3a — Repeatable unattended runner](#155--task-23a--repeatable-unattended-runner) · [#33](https://github.com/SEARATS/sp-sounding/issues/33)
- [156 · Task 2.3b — Command failures, interference, and client recovery](#156--task-23b--command-failures-interference-and-client-recovery) · [#34](https://github.com/SEARATS/sp-sounding/issues/34)
- [157 · Task 2.3d — Storage failures, publication, and recording recovery](#157--task-23d--storage-failures-publication-and-recording-recovery) · [#114](https://github.com/SEARATS/sp-sounding/issues/114)
- [158 · Task 2.3c — Final cross-platform and interruption qualification](#158--task-23c--final-cross-platform-and-interruption-qualification) · [#35](https://github.com/SEARATS/sp-sounding/issues/35)
- [159 · Recorder-side protocol prerequisites and verification order](#159--recorder-side-protocol-prerequisites-and-verification-order)
- [160 · Scenario detection and transition tracking assignments](#160--scenario-detection-and-transition-tracking-assignments)

## 154 · Phase 2.3 task split and implementation order

Under #32, **Prove unattended operation**, complete 2.3d before 2.3c. Follow §133 after 2.2.2j merges. Each task follows its merged predecessor. The order below governs dependencies and first verification builds under §119.

| Order | Task | Issue | Responsibility | First verification build |
|---|---|---|---|---|
| 1 | 2.3a | #33 | Build and verify the repeatable unattended runner | `0.2.28.1` |
| 2 | 2.3b | #34 | Qualify command failures, interference, and client recovery | `0.2.29.1` |
| 3 | 2.3d | [#114](https://github.com/SEARATS/sp-sounding/issues/114) | Qualify storage failures, publication, and recording recovery | `0.2.30.1` |
| 4 | 2.3c | #35 | Complete cross-platform and interruption qualification | `0.2.31.1` |

### Division of responsibilities

1. **2.3a.** Use the official packaged CLI and client for readiness and session discovery. Run two independent recordings in one game process with the panel closed. Exercise an unfocused game, check session-wide sequencing across recordings, validate each recording independently, and return to Idle.
2. **2.3b.** Cover controller identity, contention, ownership, sequencing, rejection, expiration, replay, lost acknowledgements, and persistent pending requests. Exercise client interruption, restart, recovery, competing controllers, and manual takeover. Verify protocol compatibility, diagnostics, JSON output, and exit codes.
3. **2.3d.** Cover unavailable, inaccessible, and exhausted storage. Exercise delayed, skipped, failed, and interrupted checkpoints, failed final publication, explicit retries, integrity checks, checksum failures, and validation. Verify destination locking, identity persistence failures, terminal outcome publication, and preservation of existing recordings.
4. **2.3c.** Complete unattended workflows on Windows and Ubuntu/Proton with the identical packaged plugin. Verify a genuine custom Steam library. Distinguish a game-process interruption during checkpoint publication from a separate disposable guest OS interruption. Verify recovery, identify the missing tail, establish stale-session isolation, and consolidate Milestone 2 acceptance evidence.

### Qualification boundaries

Task #34 retains the case where publication succeeds but the acknowledgement fails. Verify recovery of the original result, one published recording, and isolation of the next capture from a stale Finish. Task 2.3d owns failure of the recording write itself and explicit retry at the locked destination. Task #35 owns the separate process and guest interruption checks.

Reuse accepted evidence wherever it satisfies the requirement. Concentrate on integrated behavior, failures across components, and end-to-end recovery. Limit user-facing changes during qualification to defect corrections and approved design omissions.

## 155 · Task 2.3a — Repeatable unattended runner

Start [#33](https://github.com/SEARATS/sp-sounding/issues/33) after 2.2.2j merges under §154. The first verification build is `0.2.28.1`. Establish the successful workflow for the remaining phase 2.3 tasks.

1. **Runner implementation.** Use an automation script with the packaged Sounding CLI, JSON responses, process exit codes, and finite deadlines. Leave protocol handling to the official client.
2. **Installation and readiness.** Discover the intended installation, establish live responsiveness, check compatibility, distinguish readiness from Start eligibility, and pin the session identity.
3. **Recording lifecycle.** Complete two consecutive continuous recordings with the baseline preset in one game process. Give each a distinct name, its own bookmarks, and an investigation phase.
4. **Controller and sequence continuity.** Preserve the controller identity across separate CLI invocations. Verify increasing session-wide request sequences, distinct capture identities, and ownership release between recordings.
5. **Unattended operation.** Keep the Sounding panel closed throughout. Exercise commands while the game is unfocused and while simulation is paused, provided the game loop continues operating.
6. **Publication and validation.** Before releasing each capture, verify its returned path, identity, measurement coverage, bookmarks, investigation phase, checksums, and independent readability.
7. **Evidence and repeatability.** Record the workload, environment, commands, timestamps, responses, exit codes, recording identities, validation results, and final recorder state so failures can be reproduced and runs compared.

### Reference workflow

Use the relevant targeting arguments and `--json` throughout. Follow the same explicit lifecycle for both recordings. The timed `run` command retains its separate verification assignments.

| Step | Operation | Expected result |
|---|---|---|
| 1 | `wait --for ready` | Establish live External Control responsiveness. |
| 2 | `version --live` | Identify compatible running components. |
| 3 | `wait --for startable` | Verify the recorder is ready, Idle, unowned, and able to accept Start. |
| 4 | `start` | Initialize the recording and identify its target. |
| 5 | `mark --begin` | Open an investigation phase. |
| 6 | `mark` | Record the workload bookmark. |
| 7 | `mark --end` | Complete the investigation phase. |
| 8 | `stop` | Publish the final recording and retain Frozen ownership. |
| 9 | `validate` | Validate the exact publication returned by Stop. |
| 10 | `finish` | Release the validated recording. |
| 11 | `wait --for idle` | Confirm unowned Idle in the same session. |
| 12 | Repeat steps 3–11 | Complete the second independent recording. |
| 13 | `inspect` each publication | Confirm independent historical readability after both releases. |

### Verification coverage

| Area | Acceptance requirement |
|---|---|
| Recording isolation | No samples, bookmarks, phases, or ownership carry into the second recording. |
| Frame accounting | Verify exactly one sample per eligible active frame in both recordings and identify any coverage gaps. |
| Session continuity | Preserve the same session GUID and assigned session reference across both recordings. |
| Capture numbering | Verify consecutive capture numbers and distinct capture GUIDs. |
| Request sequencing | Check continuity across both recordings, including intervening live queries under §54. |
| Output preservation | Completing the second recording leaves the first publication unchanged. |
| Runner safety | Halt dependent operations on unexpected results and preserve available evidence. |
| Platforms | Exercise Windows automation and native Linux automation against Sea Power under Proton. |

### Task boundaries

Keep the runner a development and verification utility. Add no user-facing automation framework or CLI commands. Task #34 introduces command failures, interference, client interruptions, and recovery. Task 2.3d introduces storage failures, publication failures, and integrity problems. Task #35 performs final cross-platform qualification and separate game-process and guest OS interruption checks.

## 156 · Task 2.3b — Command failures, interference, and client recovery

Start [#34](https://github.com/SEARATS/sp-sounding/issues/34) after #33 merges under §154. The first verification build is `0.2.29.1`. Extend the §155 runner with controlled failures and interference.

1. **Controller identity and contention.** Exercise default and named controllers, concurrent submissions, request-specific locking, persistent identities, competing owners, and independent observers.
2. **Request admission and sequencing.** Verify the shared sequence, stale recorder revisions, expired requests, conflicting duplicates, occupied slots, and rejection without unintended execution.
3. **Lost acknowledgements and replay.** Interrupt response publication and consumption. Verify that automatic retries under §13 preserve the exact request and produce only one action.
4. **Client interruption and recovery.** Terminate and restart the CLI at different stages of submission and execution. Verify persistent pending records, all five §66 recovery sources, read-only recovery, and cleanup after confirmed resolution. Keep unresolved records. Under §§37 and 60, `recover` must never submit the original mutation.
5. **Ownership and manual takeover.** Exercise competing controllers, manual intervention, one-way ownership transfer, takeover evidence under §117, and continued read-only inspection.
6. **Concurrent operations and timeouts.** Cover live queries during publication, overlapping requests, delayed responses, and client deadlines. Distinguish expiration before acceptance, ongoing work, and unconfirmed outcomes.
7. **Protocol and reporting qualification.** Verify compatibility handling, malformed requests, stale handshakes, quarantine, housekeeping, structured diagnostics, JSON responses, exit codes, and representative §95 documentation examples.

### Lost-acknowledgement scenario

| Step | Operation | Expected result |
|---|---|---|
| 1 | Start recording A. | Initialize A. |
| 2 | Mark A. | Insert exactly one bookmark. |
| 3 | Stop A. | Successfully publish the recording. |
| 4 | Prevent publication of the Stop acknowledgement. | Preserve the published output and owned Frozen recording. |
| 5 | Retry the exact Stop request. | Return the original result, capture identity, and publication path without another write. |
| 6 | Validate A. | Find exactly one valid final publication. |
| 7 | Finish A and lose the acknowledgement. | Release A and return to Idle. |
| 8 | Recover the Finish outcome. | Confirm the original release without repeating it. |
| 9 | Start recording B. | Allocate a new capture identity. |
| 10 | Deliver A’s old Finish again. | B remains active. Preserve its ownership, samples, and files. |
| 11 | Complete and validate B. | Both recordings remain independently readable. |

### Additional verification coverage

| Scenario | Acceptance requirement |
|---|---|
| Client exits before request publication | Recovery never causes first execution. |
| Client exits during publication | Preserve uncertainty until reliable evidence establishes the outcome. |
| Client exits after acceptance | Continue the accepted operation without duplicate execution. |
| Client exits during export | Recover progress or the completed result. |
| Client exits after reply publication | Recover directly from the matching response file. |
| Concurrent recovery attempts | Only one client processes the pending request. |
| Admission expires before acceptance | Reject late first execution. |
| Response deadline expires | Preserve accepted work and available recovery evidence. |
| Finish submitted during Writing | Reject immediately without deferred release. |
| Manual takeover during recording | Preserve samples, add takeover evidence, and reject subsequent external mutations of that capture. |
| Manual takeover after sampling | Preserve sealed measurements and existing checksums. |
| Observer activity | Preserve ownership, mutation results, and replay availability. |

### Verification approach and boundaries

- Use deterministic offline fixtures for precise timing, races, malformed messages, and failures that are difficult to reproduce.
- Exercise the integrated client and recorder for persistence, retries, sequencing, recovery, and reporting.
- Verify representative interference, lost acknowledgements, client termination, and manual takeover on Windows and Ubuntu/Proton. Reuse applicable accepted evidence under §154 without repeating every low-level failure permutation on both rigs.

Keep failure injection in verification tooling. Add no production commands, persistent services, or user-facing fault-injection settings. Task #34 owns communication failures and recovery of command outcomes, including acknowledgement failure after successful publication. Task 2.3d owns actual recording storage failures, failed publication, explicit publication retries, and integrity failures. Task #35 owns game-process interruption, guest OS interruption, and final cross-platform qualification.

## 157 · Task 2.3d — Storage failures, publication, and recording recovery

Start after #34 merges under §154 and before #35. The first verification build is `0.2.30.1`.

1. **Storage availability.** Exercise missing, inaccessible, read-only, and exhausted storage before recording, during sampling, and during publication. Verify the applicable warnings, rejections, diagnostics, and recovery guidance under §113.
2. **Checkpoint resilience.** Exercise delayed, skipped, failed, and interrupted writes. Verify continued sampling, separate counts, fixed scheduling, and preservation of completed checkpoints under §§97–103.
3. **Final publication recovery.** Exercise failed ZIP and directory exports, interrupted staging, restored access, explicit retries, and duplicate prevention under §§24, 35, 47, and 129.
4. **Recording integrity.** Verify SHA-256 checksums, damaged manifests, altered measurements, incomplete archives, missing files, incompatible schemas, and all five validation classifications under §§39–40 and 88.
5. **Identity and destination preservation.** Exercise session allocation failures, temporary manual identities, partial reservations, destination locking, and filename shortening. Preserve the recording identity, format, and destination throughout recovery.
6. **Recovery and outcome evidence.** Verify independent checkpoint recovery, missing-tail reporting, investigation phase recovery, terminal outcome publication, supplementary write failures, and later superseding evidence under §§104–106, 129, and 138.
7. **Evidence preservation and performance.** Preserve existing recordings, checkpoints, annotations, and checksums. Verify bounded background work, continued sampling, and compliance with the §31 I/O requirements.

### Deterministic storage failure scenario

Use a continuous baseline recording, a 30-second checkpoint interval, and a limit of two completed checkpoints. Measure elapsed time from successful sampling start. Keep the recorder operational throughout.

| Elapsed time | Event | Expected result |
|---|---|---|
| 0 s | Start recording. | Sampling begins. |
| 30 s | Seal checkpoint `0001` and hold its writer. | Sampling continues. |
| 60 s | Checkpoint `0002` becomes due. | Count one skip because the writer is busy. |
| 65 s | Release the writer. | Publish `0001` with the original 30-second cutoff. |
| 90 s | Inject a write failure for `0003`. | Count one failed checkpoint. |
| 120 s | Restore checkpoint writing for the scheduled attempt. | Publish `0004` successfully. |
| 150 s | Reach the next interval. | The completed checkpoint limit prevents further scheduling. |
| 155 s | Stop and inject a disk-full failure during final export. | Keep the recording Frozen and owned. |

Expect two completions, one skip, and one failure. Before the successful retry, the latest completed checkpoint is `0004` at 120 seconds. The known recording cutoff is 155 seconds. The 35 seconds beyond checkpoint coverage remain in memory with the rest of the Frozen recording.

### Recovery sequence

1. Verify that Stop reports `disk_full` and exit code 16.
2. Verify that Finish is rejected with `publication_required`.
3. Restore storage availability.
4. Replay the exact original Stop request. Verify the same failure is returned without another publication attempt.
5. Submit a new explicit Export request.
6. Verify successful publication with the original recording identity, destination, and format.
7. Validate the complete recording through the 155-second cutoff.
8. Verify that both published checkpoints are unchanged.
9. Finish and verify unowned Idle.

### Additional verification coverage

| Scenario | Acceptance requirement |
|---|---|
| Storage known to be unavailable before Start or Run | Reject before arming. |
| Storage unavailable before manual recording | Permit recording with a prominent warning. |
| First sealed checkpoint write fails | Preserve the established name and destination locks. |
| Checkpoint staging interrupted | Ignore incomplete output and preserve completed checkpoints. |
| ZIP compression interrupted | Prevent publication of an incomplete final archive. |
| Format preference changed after failure | Retry using the original format. |
| Required measurement checksum mismatch | Report Invalid. |
| Supplementary capability checksum mismatch alone | Report Valid with warnings and apply strict-mode rules under §88. |
| Terminal outcome write fails | Preserve the primary result and report `outcome_write_failed`. |
| Annotation save fails after publication | Preserve the final recording and unsaved edits, and block automatic release. |
| Published recording moved or replaced | Report the specific condition without automatically recreating or overwriting output. |

### Verification approach and boundaries

Combine deterministic offline fixtures, integrated verification, and representative retail checks on Windows and Ubuntu/Proton. Use disposable copies for corruption checks and isolated storage for exhaustion scenarios. Keep failure injection in verification tooling.

Task #34 retains communication failures, acknowledgement recovery, and client interruption. Task 2.3d covers storage and publication failures with an operational recorder, including controlled interruption of individual writes. Task #35 owns actual game-process and guest OS interruption qualification. Milestone 4 retains configurable storage location and cross-volume qualification.

## 158 · Task 2.3c — Final cross-platform and interruption qualification

Start [#35](https://github.com/SEARATS/sp-sounding/issues/35) after 2.3d merges under §154. The first verification build is `0.2.31.1`. This is the final implementation task of Milestone 2.

1. **Package qualification.** Verify the identical packaged Sounding plugin DLL on both retail rigs with the appropriate bundled CLI executable. Record product versions, SHA-256 checksums, game builds, loader versions, operating systems, and runtime environments.
2. **Unattended operation.** Exercise the complete §155 workflow on both platforms. Complete two independently marked recordings in one process on each rig, including investigation phases, validation, ownership release, and return to Idle.
3. **Cross-platform compatibility.** Verify installation discovery, filesystem interoperability, native Linux CLI operation, Proton communication, and a genuine custom Steam library. Confirm that each platform can read the other platform’s recordings.
4. **Game-process interruption.** On each platform, forcibly terminate a dedicated Sea Power process during checkpoint publication in a separate recording. Recover the last completed checkpoint.
5. **Guest OS interruption.** Separately interrupt a disposable guest OS during checkpoint publication on isolated scratch storage. Reboot and inspect the surviving evidence on the same filesystem.
6. **Restart and session isolation.** Verify fresh session identities, replacement of recognized stale handshakes under §63, rejection of previous-session requests, preservation of published recordings, and safe completion of a subsequent recording.
7. **Milestone evidence.** Consolidate applicable results from all five phases. Reconcile planned verification coverage with the evidence, record outstanding limitations, and document each exit criterion.

### Game-process interruption scenario

Use a separate continuous baseline recording with a 30-second checkpoint interval. Confirm publication of `0002` and observe `0003` in progress before terminating the game. Elapsed time alone cannot establish the write stage.

| Elapsed time | Operation | Expected result |
|---|---|---|
| 0 s | Start recording. | Sampling begins. |
| 10 s | Begin investigation phase A. | Phase A opens. |
| 20 s | End phase A. | Phase A completes. |
| 30 s | Publish checkpoint `0001`. | First independent recovery point. |
| 40 s | Begin investigation phase B. | Phase B opens. |
| 50 s | Insert the workload bookmark. | Retain the bookmark. |
| 60 s | Publish checkpoint `0002`. | Second independent recovery point. |
| 90 s | Begin writing checkpoint `0003`. | Publication is in progress. |
| During the write | Terminate Sea Power before atomic publication. | The recording is interrupted. |

### Recovery acceptance

| Area | Acceptance requirement |
|---|---|
| Selection and integrity | Reopen `0002` independently, validate its files and checksums, ignore unfinished `0003`, and leave published checkpoints unchanged. |
| Measurements | Recover cumulative summaries through the 60-second checkpoint cutoff. Use actual timing evidence to identify the missing tail under §129. Report an unknown duration if the evidence is insufficient. |
| Investigation phases | Preserve Completed for A. With reliable interruption evidence, report B as Interrupted through the last recoverable cutoff under §138. Preserve the 50-second bookmark. |
| Restart | Establish a fresh session GUID and prevent prior-session requests and replays from changing the new recording. |
| Subsequent recording | Complete, validate, and release successfully. |

Record the termination method. If a reproducible Sea Power crash becomes available, repeat the applicable scenario and document its game build, last completed checkpoint, and results separately from the forced exit.

### Disposable guest OS interruption

Use the same general checkpoint sequence on an authorized disposable guest with isolated scratch storage. Interrupt the guest OS during a checkpoint write after an earlier checkpoint has completed. Reboot without restoring the capture volume. Record which files survived, identify the latest independently valid checkpoint if any, exclude incomplete output, and document missing coverage. Verify a fresh session after restart.

Record the guest configuration, filesystem, storage configuration, and interruption method. Limit durability claims to the configurations and evidence actually verified. Atomic publication alone cannot establish survival across an abrupt OS interruption. Obtain specific authorization during implementation before abruptly interrupting a guest OS. The existing rig permissions do not cover this operation.

### Milestone 2 exit criteria

| Requirement | Acceptance condition |
|---|---|
| Windows | Complete unattended workflow passes. |
| Ubuntu/Proton | Complete unattended workflow passes. |
| Package consistency | Identical packaged plugin DLL on both platforms. |
| Recording isolation | Two independently readable recordings from one process on each rig. |
| External Control | Verify ownership, sequencing, replay, interference handling, and recovery. |
| Recording persistence | Verify ZIPs, directories, checkpoints, annotations, and integrity checks. |
| Interruption recovery | Document and evaluate both game-process and guest OS interruption scenarios against their respective criteria. |
| Performance | Verify applicable approved performance budgets and explicitly identify outstanding limitations. |
| Documentation | Record implemented behavior, verification evidence, known limitations, and remaining work accurately. |
| Final state | Successful workflows return to unowned Idle with published evidence preserved. |

### Task boundaries

Reuse accepted evidence that satisfies the requirements. Avoid repeating every offline fixture and failure permutation. Introduce no new user-facing functionality during final qualification. Leave advanced instrumentation, configurable capture storage, graphical storage options, and release publication in their assigned later milestones. Require evidence review before recommending Milestone 2 closure.

## 159 · Recorder-side protocol prerequisites and verification order

Keep the existing 31 build tasks and the §142 CLI command assignments. Assign the in-game operations needed for early protocol verification to phase 2.1. Use controlled requests before the official client and CLI are available.

| Task | Approved responsibility and verification |
|---|---|
| 2.1a · #25 | Publish the initial snapshot with essential capability information. Keep readiness accurate before request handling exists. |
| 2.1b · #26 | Implement live, read-only Status and Capabilities alongside shared command execution. Verify fresh matching replies, including during Stop-initiated publication. |
| 2.1c · #27 | Use a prolonged publication initiated by Stop for the initial §§52 and 54 checks. Exercise concurrent observers, sequencing, rejection, exact replay, and recovery. |
| 2.1d | Add the §47 Frozen-only Export operation alongside Freeze, Cancel, and Discard. Reuse the publication path from #26. Verify Export eligibility and extend the duplicate, rejection, replay, and recovery checks to this operation. |
| 2.2.2a–b | Exercise the completed operations through Sounding.Client. Cover overlapping live queries, explicit Export replay, and recovery after a lost acknowledgement. Apply the controlled-verification restriction in §§143–144. |
| 2.2.2d and 2.2.2h | Deliver the user-facing Status and Capabilities commands in 2.2.2d and Export in 2.2.2h under §§146 and 150. |

Report only capabilities supported by the build and measurement evidence available at that stage. Extend reporting as subsequent tasks deliver features. Export remains a convenience command under §14. Only Stop can end sampling as part of publication.

## 160 · Scenario detection and transition tracking assignments

Assign core scenario detection and transition tracking to **2.2a (#29)** under §127. Apply §§05 and 115–116 in both recording modes. Keep the existing task count, dependencies, command assignments, and verification build numbers.

| Task | Responsibility |
|---|---|
| 2.1b · #26 | Accept an explicit scenario override through Start. Preserve it for the recording and clear it between captures. |
| 2.2a · #29 | Investigate game signals on Windows and Ubuntu/Proton. Implement automatic detection at capture start, the fallback hierarchy, confirmed context transitions, and automatic transition markers in the shared recorder. Document which contexts and titles are reliable and any limitations. |
| 2.2b · #30 | Seal the original and latest confirmed contexts, cumulative transition count, override, and retained markers at each checkpoint cutoff. Verify that later transitions leave earlier checkpoints unchanged. |
| 2.2c · #31 | Recover that evidence from completed checkpoints independently of the current game context. |
| 2.2d–e | Preserve and validate scenario metadata on export and reopening in both directory and ZIP formats. |
| 2.2.1a–c | Verify phase continuity and statistical accounting across scenario transitions, including persistence and recovery. |
| 2.2.1d | Display scenario information, support manual overrides, and expose the persistent automatic detection preference. |
| 2.2.2d, 2.2.2f, 2.2.2g, and 2.2.2i | Integrate live reporting, historical inspection, Start overrides, and Run overrides, respectively. |

### Verification for #29

Use the §116 reference sequence. Start at Main menu with count zero. The five confirmed transitions are Loading, Scenario A, Main menu, Loading, and Scenario B. At 13 minutes and 22 seconds, verify that the initial context is Main menu, the latest confirmed context is Scenario B, and the count is five.

1. A temporary detection failure creates no transition and never prevents recording.
2. A newly available title for the same context improves the metadata without incrementing the count.
3. An explicit override takes display precedence while preserving the original detected information.
4. The latest context and cumulative count survive automatic marker rollover.
5. A scene change and a mission clock reset caused by the same event produce one segment boundary.
6. Disabled detection performs no additional detection work. Keep detection outside measured callbacks.
7. Preserve the approved behavior of both continuous and freeze-on-hitch recording, including cutoff and freeze rules.

Apply the §115 fallbacks for unavailable information. Never guess from paths, save filenames, or unrelated window titles. Later tasks verify their own integration as each dependent feature becomes available.
