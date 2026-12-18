# Version policy and recording task acceptance

**Planned v1 behavior and acceptance criteria.** These requirements govern the compatibility and identity prerequisites, External Control, continuous capture, checkpoint recovery, and final publication.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [118 · Product versions and stable releases](#118--product-versions-and-stable-releases)
- [119 · Pre-1.0 development numbering](#119--pre-10-development-numbering)
- [120 · Versioning requirements for the Keel prerequisite](#120--versioning-requirements-for-the-keel-prerequisite) · [#90](https://github.com/SEARATS/sp-sounding/issues/90)
- [121 · Session and capture identity prerequisite](#121--session-and-capture-identity-prerequisite) · [#91](https://github.com/SEARATS/sp-sounding/issues/91)
- [122 · Task 2.1a — External Control directory and session handshake](#122--task-21a--external-control-directory-and-session-handshake) · [#25](https://github.com/SEARATS/sp-sounding/issues/25)
- [123 · Phase 2.1 recording command task split](#123--phase-21-recording-command-task-split)
- [124 · Task 2.1b — Shared command execution and recording ownership](#124--task-21b--shared-command-execution-and-recording-ownership) · [#26](https://github.com/SEARATS/sp-sounding/issues/26)
- [125 · Task 2.1c — Deterministic replay, rejection, recovery, and request housekeeping](#125--task-21c--deterministic-replay-rejection-recovery-and-request-housekeeping) · [#27](https://github.com/SEARATS/sp-sounding/issues/27)
- [126 · Task 2.1d — Freeze, Cancel, and Discard](#126--task-21d--freeze-cancel-and-discard) · [#95](https://github.com/SEARATS/sp-sounding/issues/95)
- [127 · Task 2.2a — Continuous recording](#127--task-22a--continuous-recording) · [#29](https://github.com/SEARATS/sp-sounding/issues/29)
- [128 · Task 2.2b — Publish bounded periodic checkpoints](#128--task-22b--publish-bounded-periodic-checkpoints) · [#30](https://github.com/SEARATS/sp-sounding/issues/30)
- [129 · Task 2.2c — Recover interrupted recordings and preserve publication evidence](#129--task-22c--recover-interrupted-recordings-and-preserve-publication-evidence) · [#31](https://github.com/SEARATS/sp-sounding/issues/31)
- [130 · Final export task split and order](#130--final-export-task-split-and-order)
- [131 · Task 2.2d — Uncompressed final capture verification](#131--task-22d--uncompressed-final-capture-verification) · [#96](https://github.com/SEARATS/sp-sounding/issues/96)
- [132 · Task 2.2e — Compressed capture verification](#132--task-22e--compressed-capture-verification) · [#97](https://github.com/SEARATS/sp-sounding/issues/97)
- [133 · Milestone 2 phase names, numbering, and implementation order](#133--milestone-2-phase-names-numbering-and-implementation-order) · [#24](https://github.com/SEARATS/sp-sounding/issues/24) · [#28](https://github.com/SEARATS/sp-sounding/issues/28) · [#92](https://github.com/SEARATS/sp-sounding/issues/92) · [#93](https://github.com/SEARATS/sp-sounding/issues/93) · [#32](https://github.com/SEARATS/sp-sounding/issues/32)

## 118 · Product versions and stable releases

Use the development numbering rules in §119 before 1.0. Apply the stable release numbering policy below from 1.0 onward.

- **Shared product version.** The Sounding plugin, Sounding.Client, and Sounding CLI share one product version for each coordinated release. Report each component's actual version under §42.
- **First stable release.** Reserve `1.0.0` for the qualified v1 release at the end of Milestone 4.
- **Stable numbering.** Use `Major.Minor.Patch` for deliberate releases from 1.0 onward. Increment patch for fixes only, minor for backward-compatible features or settings, and major for breaking changes affecting players or mod authors. Reset lower components to zero when increasing minor or major.
- **Build identification.** Distinguish development builds using build identifiers, source revisions, and artifact checksums where available. Preserve verbose version reporting under §42.
- **Compatibility.** Version the External Control protocol, capture schemas, and other file schemas independently of product versions. Set the minimum Keel requirement separately. A product version difference alone is insufficient grounds to reject a compatible CLI and plugin pairing.
- **Release tags.** Use `vMajor.Minor.Patch` for stable releases, such as `v1.0.0`, with matching product versions across coordinated release artifacts.

## 119 · Pre-1.0 development numbering

Use `0.<milestone>.<task>.<build>` everywhere Sounding publishes or displays a new pre-1.0 product version. Preserve all four numeric components in assembly and plugin metadata, capture manifests, client and CLI reports, machine-readable output, human-readable displays, and verification evidence. Use ordinary decimal numbers without zero padding or a hyphenated build suffix. Compare components numerically in order. The protocol, schema, and Keel compatibility rules remain independent under §§06 and 118.

1. **Milestone.** Use the milestone number from the implementation roadmap.
2. **Task.** Start at 1 within each milestone and increment as new implementation tasks begin. Keep the existing roadmap task identifiers and GitHub issue numbers. The third component records the task's sequence within the milestone.
3. **Build.** Start at 1 for each task and increment for each distinct build produced for verification or distribution. Routine local compilation consumes no build number.
4. **Retesting.** Reuse the version when retesting the identical artifact. Assign the next build number to a corrected build of the same task.
5. **Additional tasks.** Assign the next available task number to new work without renumbering tasks that already have a number.
6. **Traceability.** Record the task identifier, GitHub issue, source revision, and artifact checksum alongside the version in verification evidence.
7. **History.** Preserve Milestone 1's existing `0.1.0` version and evidence as tested.
8. **Stable transition.** Retire four-component development numbering at the qualified `1.0.0` release and use the three-component policy in §118 thereafter.

Under §01 the first verification build of the Milestone 2 Keel prerequisite is `0.2.1.1`. Retesting that artifact on the other rig retains `0.2.1.1`. A corrected candidate is `0.2.1.2`. The next implementation task to begin starts at `0.2.2.1`.

## 120 · Versioning requirements for the Keel prerequisite

Include the following five acceptance requirements in the first Milestone 2 task under phase #24, alongside the Keel 0.9.0 minimum compatibility work in §§01–02. Keep this work in the same issue and PR.

1. **Version source.** Establish one authoritative source for Sounding's product version.
2. **Consistency.** Apply the four-component version under §119 consistently to assembly metadata, BepInEx plugin metadata, and capture manifests.
3. **Offline verification.** Update the existing package and export verification fixtures to check the full development version, including the fourth component.
4. **Retail verification.** Verify that Keel recognizes and displays all four components correctly for the same packaged DLL on Windows and Ubuntu with Proton.
5. **Documentation.** Document the development numbering procedure, including when to increment the build number, how to identify an identical retest, and how to trace a build to its task, issue, source revision, and artifact checksum.

Sounding.Client and the standalone CLI adopt the same version source in their respective implementation tasks. Their version reporting and compatibility checks remain under §§42 and 118–119.

## 121 · Session and capture identity prerequisite

Implement **Establish session and capture identities** in [#91](https://github.com/SEARATS/sp-sounding/issues/91) under phase 2.1 (#24). Start each dependent task from its merged prerequisite. Preserve existing task identifiers.

| Order | Implementation task | First verification build |
|---|---|---|
| 1 | Keel 0.9.0 minimum compatibility and product versioning (§§02 and 120) | `0.2.1.1` |
| 2 | Establish session and capture identities | `0.2.2.1` |
| 3 | External Control directory and session handshake (2.1a, #25) | `0.2.3.1` |

The identity task owns seven responsibilities.

1. **Identity lifecycle.** Manage the session and capture GUIDs and sequential references under §§04 and 68. Generate a fresh session GUID on enable. Leave the session reference unassigned until the first successful recording.
2. **Persistence.** Maintain installation-specific numbering in `state.json` and `state.json.bak` under §§03–04 and 06.
3. **Safe allocation.** Coordinate competing allocators, reserve numbers atomically, preserve persisted reservations across partial failures, and handle counter exhaustion without wrapping under §§04, 70, and 109.
4. **Reconciliation.** Reconcile historical and imported recordings, conflicting evidence, and damaged state under §§107–109. Preserve recorded files and existing identities.
5. **Allocation failure.** Warn the user and allow a temporary identity for manual recording when persistent allocation is unsafe. Return an explicit error for automated recording under §§69 and 109. Preserve an identity already assigned to the enabled session.
6. **Recorder integration.** Use the shared recorder for identity allocation, including manual recording with External Control disabled. A launch or handshake alone consumes no session number.
7. **Offline verification.** Exercise allocation, persistence, recovery, and failure conditions, including competing reservations and interrupted writes.

Task #25 consumes the recorder's identities when publishing the handshake. Capture packaging, command processing, and CLI implementation remain with their respective tasks. Later command and client checks verify that automation receives and reports the allocation failure defined here.

## 122 · Task 2.1a — External Control directory and session handshake

Retain [#25](https://github.com/SEARATS/sp-sounding/issues/25) as one task under phase 2.1 (#24), following the merged identity prerequisite in §121. Its first verification build is `0.2.3.1`.

1. **Directory and path resolution.** Establish the External Control directory under the active BepInEx installation. Apply §03 exact casing, relative path rules, and support for custom Steam libraries.
2. **Configuration and activation.** Implement the disabled default, both launch overrides, their precedence and conflict behavior, and the distinction between saved and effective settings under §07.
3. **Installation ownership.** Enforce exclusive ownership through `session.lock` under §62. Distinguish contention from access failure, preserve Manual Control, release the lock last on orderly teardown, and prevent automatic takeover.
4. **Session publication.** Atomically publish a coherent `Control/session.json` under §§06–07, 09, 53–54, 68, and 71. Include the schema and file identifier, six identity fields from the shared recorder, recorder state, readiness, essential capability information under §§30–31 and 159, and initial protocol progress. Preserve unassigned references before the first recording. Never advertise command readiness before Sounding can service commands.
5. **Handshake recovery.** Replace recognized, safe stale handshakes only after acquiring the lock. Protect damaged, unrecognized, and incompatible files. On transient publication failure, retry the current snapshot every five seconds with the same session identity under §§55 and 63.
6. **Lifecycle.** Cover startup, disable, re-enable, shutdown, and cleanup. Retire only the matching owned handshake. Preserve Manual Control when External Control is disabled or unavailable.
7. **Documentation and examples.** Document setup and behavior and supply the complete initial Idle `session.json` example assigned in §95, before any sequential session or capture reference is assigned.

| Verification | Acceptance coverage |
|---|---|
| Offline fixtures | Configuration precedence, path handling, atomic publication, lock contention, recovery, and cleanup. |
| Windows retail | Activation, session publication, installation ownership, and lifecycle. |
| Ubuntu with Proton | Equivalent retail checks, including a genuine custom Steam library. |
| Disabled performance | Count 10,000 settled frames with External Control disabled and verify zero recurring control filesystem work. |
| Failure handling | Exercise inaccessible storage, simultaneous instances, stale and protected handshakes, and uninterrupted Manual Control. |

Keep request polling, command execution, and the matched 100 ms versus 200 ms polling comparison in #26. Keep deterministic replay, rejection, and request housekeeping in #27. The #25 evidence establishes session publication independently of live command handling.

## 123 · Phase 2.1 recording command task split

Keep all seven recording actions in phase 2.1 (#24). Follow #27 with **2.1d · Implement Freeze, Cancel, and Discard**, with its own issue and PR. Continue the order in §121, starting each dependent task from its merged prerequisite.

| Task | Scope | First verification build |
|---|---|---|
| 2.1a · #25 | External Control directory and session handshake under §122 | `0.2.3.1` |
| 2.1b · #26 | Request polling, shared execution of Start, Mark, Stop, and Finish, and live Status and Capabilities | `0.2.4.1` |
| 2.1c · #27 | Deterministic replay, rejection, recovery, and request housekeeping | `0.2.5.1` |
| 2.1d · [#95](https://github.com/SEARATS/sp-sounding/issues/95) | Freeze, Cancel, Discard, and Frozen-only Export | `0.2.6.1` |

1. **Shared execution.** Task #26 establishes the common execution path, ownership enforcement, confirmed manual takeover, acknowledgements, recorder state transitions, and polling performance verification. Use the revised Finish rules in §25 and the acceptance scope in §124.
2. **Replay and recovery.** Restrict the developing protocol to controlled verification until the protections in #27 are operational. Complete those protections under §125 before adding further recording actions.
3. **Additional actions.** Task 2.1d extends the shared execution path with Freeze, Cancel, and Discard under §§23 and 26–28. Add the Frozen-only Export operation under §§47 and 159. Apply the acceptance requirements and later verification assignments in §126.
4. **Later integration.** Integrate checkpoint behavior, investigation phases, annotations, and client functionality in their respective tasks as those capabilities become available. Carry the corresponding verification forward with each dependency.

## 124 · Task 2.1b — Shared command execution and recording ownership

Implement [#26](https://github.com/SEARATS/sp-sounding/issues/26) after #25 merges. The first verification build is `0.2.4.1`. Keep the developing protocol restricted to controlled verification until #27's protections are operational under §123.

Explicitly select `freeze-on-hitch` for #26 verification. Preserve `continuous` as the External Control default under §15 and qualify it in #29 when continuous recording is implemented. Never silently substitute another mode.

1. **Request processing.** Implement background polling, request intake, validation, main-thread command application, and atomic response publication under §§07, 09, 52–55, and 73–74. Keep filesystem work outside measured callbacks.
2. **Recording ownership.** Enforce exclusive controller ownership, preserve read-only inspection, restrict conflicting manual controls, and support confirmed one-way manual takeover with the evidence in §§08 and 117.
3. **Command execution.** Route Start, ordinary Mark, Stop, and Finish through the shared recorder. Accept and preserve a Start scenario override for that capture under §160. Implement live read-only Status and Capabilities under §§29–30, 61, and 159. Apply the acknowledgement and state rules below.
4. **State publication.** Update the session snapshot, recorder state revision, ownership, pending operation, and completion information on the applicable transitions under §§09 and 53–55.
5. **Failure handling.** Preserve recordings and ownership on publication failure. Prevent ineligible mutations and retain existing writer protections. Allow an explicit retry of a failed export without releasing the frozen capture.
6. **Manual Control parity.** Apply §25's revised Finish rules to the panel. Preserve manual Stop now, which opens frozen review without automatically exporting. Controller silence alone leaves recording and ownership intact.
7. **Protocol examples.** Supply a complete active recording snapshot, successful Start response, and successful Finish response under §95.

| Action | Required outcome |
|---|---|
| Start (§15) | Acknowledge success only after initialization completes and the recording is active. |
| Mark (§16) | Insert an ordinary bookmark into the intended recording. |
| Stop (§24) | Stop sampling and request final publication. Report the publication outcome and retain the owned Frozen capture on success or failure. |
| Finish (§25) | Release only the intended, successfully published Frozen capture when eligible. Acknowledge Idle after cleanup completes. |

| Verification | Acceptance coverage |
|---|---|
| Offline fixtures | Exercise the four-command lifecycle, ownership, targeting, transitions, acknowledgements, and failures. |
| Windows and Ubuntu with Proton | Complete the four-command lifecycle on each rig using controlled requests with explicit `freeze-on-hitch` selection. |
| Manual Control | Check ownership restrictions, takeover, controller silence, and continued inspection. |
| Background operation | Verify operation with the panel closed, game unfocused, and simulation paused. |
| Performance | Compare disabled control, 100 ms polling, and 200 ms polling under matched workloads. Record latency and pacing separately. |
| Export recovery | Force a failed export, confirm Finish cannot release the capture, and verify an explicit retry can publish the retained recording. |

Task #27 owns duplicate handling, deterministic replay, and uncertain outcome recovery. Task 2.1d adds the remaining three recording actions and Frozen-only Export under §159. Checkpoints, investigation phases, annotations, and CLI-specific behavior remain with the later tasks that deliver them.

## 125 · Task 2.1c — Deterministic replay, rejection, recovery, and request housekeeping

Keep [#27](https://github.com/SEARATS/sp-sounding/issues/27) as one task after #26 merges and before 2.1d. The first verification build is `0.2.5.1`. Apply the following seven responsibilities to the shared External Control protocol and verify them with Start, Mark, Stop, and Finish.

1. **Request sequencing.** Enforce session-wide sequence numbers, request identities, expected recorder state revisions, and admission deadlines under §§09, 12, and 52–55. Recognize exact pending and retained duplicates before checking a new mutation's eligibility.
2. **Deterministic replay.** A pending duplicate shares the original operation's eventual outcome. A retained duplicate returns the original result, including a failure or a Finish that already released the capture. Never repeat the operation. Apply §13 after admission expiry and after replay evidence is lost.
3. **Deterministic rejection.** Reject conflicting requests, stale sessions, incorrect capture targets, ownership violations, expired first attempts, and ineligible recorder states without unintended mutation. Apply §54 sequence accounting. Never queue an ineligible Finish for later execution.
4. **Outcome recovery.** Implement the read-only query under §§60 and 64–66. Match the original request, distinguish lookup success from the original outcome, and report what retained results or conclusive sequence evidence establish. Report uncertainty when evidence is insufficient. Recovery never dispatches the original command.
5. **Response retention.** Preserve active work through completion and retain the last completed mutation result under §§13 and 52. Read-only observations, rejections, and reply consumption leave replay evidence intact. Apply the approved supersession and session teardown rules.
6. **Request housekeeping.** Handle stale requests, quarantine only eligible malformed requests under all seven §72 safeguards, and enforce the bounded cleanup schedule and retention limits in §§13 and 56. Protect active writes, replacement requests, unrecognized or incompatible files, and unrelated data.
7. **Protocol examples.** Supply the complete recovery query and response, a retained failure, and an unresolved operation under §95.

| Verification | Acceptance coverage |
|---|---|
| Duplicate execution | Count one Start, one bookmark, one publication, and one release despite repeated delivery of each request. |
| Lost acknowledgements | Retrieve each original outcome without repeating its operation. Distinguish replay of a failed Stop from a new, explicit publication attempt. |
| Concurrency | Use Stop to initiate a long publication while live Status and Capabilities complete under §159. Exercise competing publishers, pending duplicates, delayed readers, and replies completing out of submission order. |
| Rejection | Cover stale identities, incorrect ownership, conflicting sequences, expired requests, and changed recorder state. Verify a Finish rejected during Writing remains rejected afterward. |
| Recovery | Distinguish confirmed success, failure, rejection, expiration, pending execution, and insufficient evidence. |
| Housekeeping | Exercise the approved retention intervals, capacity limits, quarantine safeguards, and protected-file rules. |
| Platform compatibility | Verify filesystem coordination, atomic operations, and quarantine behavior on Windows and Ubuntu with Proton. |

Task 2.1d extends replay and rejection checks to Freeze, Cancel, Discard, and explicit Export. Sounding.Client owns automatic retries, persistent pending requests, controller identities, and request-specific client locking. The CLI owns recovery commands, user-facing diagnostics, JSON reporting, and exit codes. Task #34 qualifies command failures, interference, and client recovery end to end under §154.

## 126 · Task 2.1d — Freeze, Cancel, and Discard

Complete the seven recording actions in phase 2.1 (#24) with this task after #27 merges. The first verification build is `0.2.6.1`. Explicitly select `freeze-on-hitch` for this task under the same verification arrangement as §124. Include the Frozen-only Export operation under §§47 and 159 using the same publication path as Stop.

1. **Freeze.** Under §23, start the two-second tail from Armed, acknowledge initiation, and release the request slot. Repeated requests preserve the original cutoff. Retain the owned Frozen capture for review without automatically exporting it.
2. **Cancel.** Under §26, abandon a confirmed active recording in Armed or before the Tail deadline. At or after the deadline preserve the completed capture even if no heartbeat has run. Preserve published files, release resources, and acknowledge Idle after cleanup. Create no final export.
3. **Discard.** Under §27, release a confirmed Frozen capture whether publication is absent, failed, or successful. Preserve every saved file. Reject Discard during recording or Writing and never queue a later release.
4. **Manual controls.** Apply §§26–28 confirmation safeguards. Arm only arms the recorder. Remove implicit cancellation on a repeated Arm press. Use the same confirmation dialog for the panel's Discard button and Ctrl+Shift+D, including when the panel starts closed. Leave Freeze and Cancel unbound by default.
5. **Target protection.** Immediately before applying each action, revalidate session and capture identity, ownership, recorder state, and any required confirmation. A stale confirmation cannot act on a replacement capture.
6. **Replay and recovery.** Extend §125 to all three recording actions and explicit Export, including lost acknowledgements, exact duplicates, stale requests, and recovery after release.
7. **Lifecycle consistency.** Retain session identity and consumed capture numbers. Clear capture-specific state on release and publish accurate state transitions. Freeze retains the capture and its owner.

| Verification | Acceptance coverage |
|---|---|
| Offline fixtures | Exercise every recorder state, valid transitions, rejection, cleanup, and replay. |
| Freeze | Verify the two-second tail, additional hitches, repeated Freeze, early Stop, cancellation, and no automatic final export from Freeze. |
| Cancel | Exercise Armed and the instants immediately before, exactly at, and after the Tail cutoff. |
| Discard | Exercise unpublished recordings, successful publication, and failed export. Verify saved files remain unchanged. |
| Explicit Export | Verify only the owned Frozen capture can be published. Reject an active recording without stopping it. Preserve Frozen ownership and prevent duplicate publication on exact replay. |
| Manual controls | Check confirmation acceptance and refusal, repeated Arm, held shortcuts, a closed panel, and ownership restrictions. |
| Recovery | Lose acknowledgements, replay duplicates, re-arm rapidly, and prove older operations cannot affect the next capture. |
| Retail | Verify Manual Control and External Control on Windows and Ubuntu with Proton. |

| Later owner | Integration and verification |
|---|---|
| #29 | Repeat applicable checks with continuous recording under §127. |
| #30–31 | Verify checkpoint preservation and in-flight writes in #30 under §128. Verify interruption recovery and cancellation outcome reporting in #31 under §129. |
| Investigation phase tasks | Verify phase termination, retention, and annotation behavior. |
| Client and CLI tasks | Verify confirmation prompts, `--yes`, unattended execution, and waiting for the intended capture to reach Frozen. |
| Milestone 4 | Verify configurable key bindings under §28. |

## 127 · Task 2.2a — Continuous recording

Keep [#29](https://github.com/SEARATS/sp-sounding/issues/29) as one task under [phase 2.2](https://github.com/SEARATS/sp-sounding/issues/28) after phase 2.1 completes. Its first verification build is `0.2.7.1`.

1. **Recording modes.** Support `continuous` and `freeze-on-hitch` through the shared recorder.
2. **Mode selection.** Default External Control to `continuous` and Manual Control to `freeze-on-hitch`. Allow explicit selection under §15. Never silently substitute a different mode.
3. **Hitch handling.** Preserve the default threshold of a frame interval of at least 50 ms. In continuous mode, mark each qualifying hitch and keep sampling without triggering an automatic tail.
4. **Hitch evidence.** Preserve timing, frame-boundary source, measurement coverage, and available context for each retained hitch. Keep unexplained hitches visible even when no measured contributor accounts for them.
5. **Bounded retention.** Retain cumulative statistics through raw history rollover, account for overwritten records, and keep automatic events and user bookmarks in independent bounded storage under §16.
6. **Lifecycle integration.** Extend all seven recording actions, ownership protections, manual takeover, replay behavior, and recorder state reporting to continuous mode. Carry forward the applicable checks from §§124–126. Implement automatic scenario detection, fallback, and transition tracking in both modes under §§115–116 and 160.
7. **Manual interface.** Display the effective mode and keep graphs updating through continuous-mode hitches. Preserve explicit Freeze and immediate Stop behavior.

| Verification | Acceptance coverage |
|---|---|
| Offline fixtures | Check both defaults, explicit selection, intervals below, at, and above the hitch threshold, repeated hitches, and uninterrupted continuous sampling. |
| Recording lifecycle | Exercise Start, Mark, Freeze, Stop, Finish, Cancel, and Discard in both modes. Verify ownership, takeover, replay, and reported state. |
| Retention | Run through raw history rollover and marker saturation. Verify cumulative accounting, separate loss counts, and preservation of bookmarks during a flood of automatic events. |
| Continuity | Exercise scene changes, mission clock resets, pauses, and measurement gaps. |
| Scenario tracking | Verify the five-transition example and additional cases under §160. Document reliable game signals and limitations on Windows and Ubuntu/Proton. |
| Export and reopen | Confirm the effective mode, hitch evidence, coverage, and cumulative statistics survive export and reopening. |
| Performance | Measure bounded memory use, recurring work, allocations, and recording overhead under matched workloads. |
| Retail | Verify continuous sampling through hitches on Windows and Ubuntu with Proton, including panel-open, panel-closed, and unfocused operation. |

Tasks #30–31 own checkpoint publication, interrupted-write recovery, and associated storage behavior. The investigation phase tasks own phase-specific measurements, retention, and analysis. Run implementation owns scheduled duration and automatic cutoff. Milestone 3 owns detailed mod and method attribution for measured hitches.

## 128 · Task 2.2b — Publish bounded periodic checkpoints

Keep [#30](https://github.com/SEARATS/sp-sounding/issues/30) as one task under phase 2.2 (#28) after #29 merges. Its first verification build is `0.2.8.1`.

1. **Configuration and validation.** Apply §§99–101 before arming. Omit the interval to disable checkpoints. Require an interval of at least 30 whole seconds when enabled. Default to 30 completed checkpoints and accept limits from 1 through 480. Reject an explicit limit without an interval.
2. **Fixed scheduling.** Schedule from the monotonic recording start under §102. Preserve the original deadlines across pauses, stalls, hitches, and simulation speed changes. Count missed intervals and busy-writer skips without queuing catch-up writes. Recording termination takes precedence at a coincident deadline.
3. **Snapshot consistency.** Seal cumulative data at one recording cutoff, preserving the scheduled time, actual cutoff, and delay. Include the scenario evidence at that cutoff under §160. Continue sampling while a background worker serializes and publishes the snapshot.
4. **Checkpoint contents.** Publish the four files under §§96–97. Use the shared schema 2.0 `manifest.json` with compact capability information, `markers.csv`, `phases.csv`, and `checksums.sha256` covering the other three files. Write the required header-only `phases.csv` until the investigation phase tasks supply phase records.
5. **Atomic publication.** Apply §98. Preserve numeric sequences and gaps in the capture's checkpoint directory. Stage each checkpoint in a unique sibling directory, close all files, and publish by atomic rename without overwriting completed output.
6. **Naming and destination locking.** Apply §103 when sealing the first checkpoint attempt. Skipped intervals leave existing locks unchanged. Preserve established names and destinations through failures, subsequent checkpoints, and final export retries.
7. **Resource and failure management.** Enforce the aggregate I/O budgets under §31. Count successful, skipped, and failed checkpoints separately. Continue recording after a failed write and attempt later scheduled checkpoints under §113. At the completed-checkpoint limit, stop scheduling and preserve all output while sampling continues.

| Verification | Acceptance coverage |
|---|---|
| Configuration | Check disabled defaults, interval boundaries, count limits, and invalid combinations. |
| Scheduling | Exercise fixed deadlines, delayed updates, busy writers, skips, and cutoff precedence. |
| Snapshot integrity | Verify consistent cutoffs across segment changes, cumulative statistics, retained markers, coverage, and checksums. |
| Publication | Check atomic visibility, sequence gaps, destination locks, and overwrite protection. |
| Lifecycle | Exercise Freeze, Stop, Cancel, and Discard, including the handling of in-flight checkpoint writes under §§23–27. |
| Storage failures | Deny access, make storage unavailable, fail writes, restore access, and confirm later scheduled attempts can succeed. |
| Performance | Measure memory bounds, background work, write throughput, frame pacing, and uninterrupted sampling. |
| Retail | Verify equivalent publication and filesystem behavior on Windows and Ubuntu with Proton. |

Task #31 owns interrupted-write recovery, missing-tail reporting, final export retry, and terminal outcome files under §§104–106 and 129. Investigation phase tasks populate and verify actual phase data. Client and CLI tasks own checkpoint parameters, reporting, inspection, validation, and user-facing diagnostics. Task 2.3d qualifies checkpoint and storage failures end to end under §154.

## 129 · Task 2.2c — Recover interrupted recordings and preserve publication evidence

Keep [#31](https://github.com/SEARATS/sp-sounding/issues/31) as one task under phase 2.2 (#28) after #30 merges. Its first verification build is `0.2.9.1`.

1. **Checkpoint discovery.** Identify published checkpoints by their actual numeric sequences, preserve gaps, and exclude incomplete staging directories under §§33 and 98.
2. **Independent recovery.** Reopen the latest completed checkpoint without requiring earlier checkpoints or a final export. Verify identity, schema, checksums, cumulative statistics, retained markers, and coverage under §§39–40 and 96–98. Recover the stored scenario evidence independently of current game context under §160. Never sum cumulative snapshots.
3. **Missing-tail reporting.** Distinguish the last recoverable measurement cutoff from any known recording end. Report an unknown tail when duration cannot be established. If evidence shows a recording was attempted but no checkpoint completed, report that no checkpoint data is recoverable under §19.
4. **Recording outcome.** Apply §34 independently of data availability. Distinguish completed, interrupted, cancelled, discarded, and unknown outcomes. Require reliable evidence of interruption. A missing final export alone cannot establish it.
5. **Terminal outcome files.** Apply §§104–106 to `<capture_ref>.outcome.json`. Validate both GUIDs, publish atomically only when required, and apply the approved evidence and supersession rules. Report `outcome_write_failed` as a supplementary warning while preserving the command result and any previously published evidence.
6. **Final export retry.** After publication failure, preserve the owned Frozen capture, its identity, destination, format, and existing output. A new eligible request may explicitly retry while that capture remains in memory. Exact replay returns the original result under §§13, 24, and 47.
7. **Evidence preservation.** Keep checkpoint recovery and offline inspection read-only. Preserve original recordings, checkpoints, annotations, checksums, and outcome evidence. Recovery provides saved measurements through the checkpoint cutoff. It cannot recreate missing raw frames, resume an interrupted recording, or regenerate a lost final export.

| Verification | Acceptance coverage |
|---|---|
| Interrupted writes | Interrupt before the first checkpoint, during staging, during publication, and after several completed checkpoints. |
| Independent recovery | Reopen an isolated completed checkpoint with earlier checkpoints and the final export unavailable. |
| Damaged evidence | Exercise missing files, checksum mismatches, incompatible schemas, and conflicting identities. |
| Missing tail | Distinguish known and unknown termination times, including completion after the last recoverable cutoff. |
| Terminal outcomes | Exercise every publication condition in §105 and check later superseding evidence. |
| Publication failure | Deny writes, lose and restore storage access, retry explicitly, and verify duplicate prevention. |
| Outcome write failure | Preserve the original command result and previous evidence, and issue the supplementary warning. |
| Retail | Verify equivalent recovery and publication behavior on Windows and Ubuntu with Proton. |

Investigation phase tasks own recovery of recorded hierarchies, statistics, and interrupted phase states. Client and CLI tasks own user-facing recovery, inspection, validation, and reporting. Under §154, #34 qualifies missing acknowledgements, 2.3d qualifies recording publication and recovery, and #35 qualifies process and guest interruptions.

## 130 · Final export task split and order

These two tasks belong under [phase 2.2](https://github.com/SEARATS/sp-sounding/issues/28), each with its own issue and PR. Preserve the existing task identifiers and start each task from its merged prerequisite.

| Task | Prerequisite | First verification build |
|---|---|---|
| 2.2d · Implement the final capture schema and integrity checks | 2.2c · #31 | `0.2.10.1` |
| 2.2e · Implement compressed capture packaging | 2.2d | `0.2.11.1` |

### 2.2d · Final capture schema and integrity checks

1. Implement the final capture `manifest.json` using schema 2.0 and the shared definitions in §96. Preserve and validate the §160 scenario metadata in both final formats.
2. Consolidate the single-row `summary.csv` into the manifest for new recordings under §35.
3. Produce the complete supplementary `capabilities.json` report under §31.
4. Generate SHA-256 checksums incrementally under §40.
5. Update the offline reader and validation logic for the new format.
6. Preserve read compatibility with Milestone 1 schemas 1.0 and 1.1 under §06.
7. Verify uncompressed export, reopening, integrity, and recovery under §131 before adding compression.

### 2.2e · Compressed capture packaging

1. Implement the default compressed ZIP format under §35.
2. Retain the optional uncompressed directory format established in 2.2d.
3. Implement the BepInEx `[Storage]` setting `CaptureFormat` with `Compressed` and `Uncompressed` choices.
4. Stream directly into staged archives, close them, and publish atomically.
5. Read ZIP contents directly without temporary extraction.
6. Verify equivalent measurements, checksums, and metadata across both formats.
7. Repeat applicable publication failure, retry, path compatibility, and performance checks under §132.

The investigation phase tasks subsequently add their measurement tables and annotation functionality to this export infrastructure. The separate checkpoint layout and publication rules under §§97–98 and 128 remain unchanged.

## 131 · Task 2.2d — Uncompressed final capture verification

Apply these seven verification requirements to the uncompressed final capture writer, offline reader, and validation logic in §130. Task 2.2d follows #31 and starts with verification build `0.2.10.1`.

| Area | Acceptance coverage |
|---|---|
| 1. Schema correctness | Verify schema 2.0, shared manifest definitions under §96, identities, timestamps, consolidated statistics, coverage, and recording outcomes. Confirm new captures carry the summary in `manifest.json`. |
| 2. Historical compatibility | Reopen unchanged Milestone 1 schema 1.0 and 1.1 captures under their original rules. Accept compatible additive minor versions and reject unsupported major versions under §06. |
| 3. Measurement consistency | Compare reopened measurements and statistics with the original frozen recording. Include rollover, gaps, missing measurements, and Unicode metadata. |
| 4. Capability reports | Verify essential manifest information, the complete supplementary `capabilities.json` report, historical provider availability, and the §31 target of 64 KiB or less for a typical report. |
| 5. Integrity checks | Calculate independent SHA-256 digests and compare them with `checksums.sha256`. Exercise missing, malformed, incomplete, and mismatched checksums under §40. |
| 6. Publication and recovery | Repeat applicable #31 checks under §129 with the new directory format. Cover interrupted writes, failed publication, explicit retry, and evidence preservation. |
| 7. Performance and portability | Verify bounded memory, incremental hashing, aggregate I/O budgets, path compatibility, and equivalent results on Windows and Ubuntu with Proton. |

Use disposable fixture copies for every corruption check. Preserve the original verification evidence. Compare observed results with the following expectations under §§06 and 39–40.

| Integrity case | Expected classification or handling |
|---|---|
| Valid, unchanged schema 2.0 recording | Valid |
| Plausible measurement altered in a CSV | Invalid |
| Cumulative statistic altered in the manifest | Invalid |
| Missing required checksum file | Invalid |
| Damage confined to the supplementary capability report | Valid with warnings |
| Historical Milestone 1 recording without checksums | Apply its original schema and validation rules. |
| Unsupported future major schema | Incompatible |

Task 2.2e owns ZIP-specific checks. Investigation phase tasks own phase measurements and annotation integration. Client and CLI tasks own CLI-specific validation output and exit codes.

## 132 · Task 2.2e — Compressed capture verification

Task 2.2e follows the merged 2.2d prerequisite under §130 and starts with verification build `0.2.11.1`. Carry forward the applicable §131 integrity cases using disposable fixture copies. Preserve the original evidence.

| Area | Acceptance coverage |
|---|---|
| 1. Format selection | Verify the compressed default, explicit uncompressed selection, configuration persistence, and preservation of the original format and destination across retries. |
| 2. Archive structure | Check compatibility with standard ZIP tools, one named top-level directory, required files, relative paths, and direct streaming without an intermediate loose-file export. |
| 3. Format equivalence | Package the same frozen data in both representations. Compare measurements, metadata, and per-file SHA-256 digests over the uncompressed contents under §40. |
| 4. Direct offline reading | Reopen, inspect, and validate ZIP entries directly without temporary extraction or changes to the archive. |
| 5. Mixed capture libraries | Exercise ZIPs, extracted copies, plain directories, historical Milestone 1 captures, matching identities, and conflicting copies under §35. |
| 6. Publication and recovery | Interrupt compression, fail writes, and verify atomic publication, explicit retry, and preservation of existing output under §§35 and 129. |
| 7. Performance and portability | Measure compression cost, bounded memory use, and aggregate I/O under §31. Verify path budgets, native limits, Unicode, and equivalent behavior on Windows and Ubuntu with Proton. |

| Additional integrity or compatibility case | Expected result |
|---|---|
| Valid standalone ZIP without accompanying files | Independently readable and verifiable. |
| ZIP extracted with an ordinary archive utility | Identical per-file checksums and measurements. |
| Matching ZIP and extracted directory | One logical recording with the ZIP preferred. |
| Damaged ZIP with a valid extracted copy | Report the damage and offer explicit recovery from the directory. |
| Readable ZIP with an altered measurement and unchanged checksums | Invalid. |
| Truncated or incomplete ZIP | Report damage or incomplete publication as applicable. |
| Format preference changed after a failed export | Retry with the original format and destination. |

Investigation phase tasks verify shared annotations across compressed and extracted representations. Client and CLI tasks verify command-specific selection, reporting, and validation. Milestone 4 adds the graphical format preference under Options → Storage. Checkpoint directories remain uncompressed and independently recoverable under §§97–98 and 128.

## 133 · Milestone 2 phase names, numbering, and implementation order

Investigation and client delivery are separate phases between 2.2 and 2.3. Preserve all existing phase numbers, task identifiers, and issue references.

| Order | Phase | Approved name | Parent issue |
|---|---|---|---|
| 1 | 2.1 | Implement the External Control protocol | #24 |
| 2 | 2.2 | Record continuously and publish checkpoints | #28 |
| 3 | 2.2.1 | Implement investigation phases and recording annotations | [#92](https://github.com/SEARATS/sp-sounding/issues/92) |
| 4 | 2.2.2 | Deliver Sounding.Client and Sounding CLI | [#93](https://github.com/SEARATS/sp-sounding/issues/93) |
| 5 | 2.3 | Prove unattended operation | #32 |

1. **Dependencies.** Phase 2.2.1 builds on the recording, checkpoint, export, and offline reading work through 2.2e. Phase 2.2.2 follows 2.2.1 so the client can exercise the completed investigation and annotation behavior. Phase 2.3 uses the official client for unattended qualification in the order #33, #34, 2.3d, and #35 under §154.
2. **Tracking.** Use each parent issue to collect task PRs and phase completion evidence. Use the existing lettering convention starting with `2.2.1a` and `2.2.2a`.
3. **Product numbering.** Continue the independent four-component development numbering under §119. Adding a phase does not reset the task sequence within Milestone 2.
