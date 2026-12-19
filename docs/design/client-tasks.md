# Client and CLI task acceptance

**Planned v1 behavior and acceptance criteria.** Each CLI command has one implementation owner. The command tasks deliver their own help, examples, and library functionality. The last task qualifies the complete package.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [142 · Phase 2.2.2 task split, command assignments, and order](#142--phase-222-task-split-command-assignments-and-order) · [#93](https://github.com/SEARATS/sp-sounding/issues/93)
- [143 · Task 2.2.2a — Sounding.Client foundations and protocol communication](#143--task-222a--soundingclient-foundations-and-protocol-communication) · [#104](https://github.com/SEARATS/sp-sounding/issues/104)
- [144 · Task 2.2.2b — Controller persistence, request tracking, and recovery](#144--task-222b--controller-persistence-request-tracking-and-recovery) · [#105](https://github.com/SEARATS/sp-sounding/issues/105)
- [145 · Task 2.2.2c — CLI foundations, output conventions, and help](#145--task-222c--cli-foundations-output-conventions-and-help) · [#106](https://github.com/SEARATS/sp-sounding/issues/106)
- [146 · Task 2.2.2d — Live inspection, waiting, and request recovery](#146--task-222d--live-inspection-waiting-and-request-recovery) · [#107](https://github.com/SEARATS/sp-sounding/issues/107)
- [147 · Task 2.2.2e — Installation diagnostics and version reporting](#147--task-222e--installation-diagnostics-and-version-reporting) · [#108](https://github.com/SEARATS/sp-sounding/issues/108)
- [148 · Task 2.2.2f — Capture discovery, offline inspection, and validation](#148--task-222f--capture-discovery-offline-inspection-and-validation) · [#109](https://github.com/SEARATS/sp-sounding/issues/109)
- [149 · Task 2.2.2g — Primary recording commands](#149--task-222g--primary-recording-commands) · [#110](https://github.com/SEARATS/sp-sounding/issues/110)
- [150 · Task 2.2.2h — Remaining recording commands and explicit export](#150--task-222h--remaining-recording-commands-and-explicit-export) · [#111](https://github.com/SEARATS/sp-sounding/issues/111)
- [151 · Task 2.2.2i — Timed recording and automated completion](#151--task-222i--timed-recording-and-automated-completion) · [#112](https://github.com/SEARATS/sp-sounding/issues/112)
- [152 · Combined Sounding distribution](#152--combined-sounding-distribution) · [#113](https://github.com/SEARATS/sp-sounding/issues/113)
- [153 · Task 2.2.2j — Package, document, and verify the client library and CLI](#153--task-222j--package-document-and-verify-the-client-library-and-cli) · [#113](https://github.com/SEARATS/sp-sounding/issues/113)

## 142 · Phase 2.2.2 task split, command assignments, and order

Divide **Deliver Sounding.Client and Sounding CLI** into ten tasks. Start after 2.2.1f merges and follow the order below. Give each task its own issue, PR, and verification evidence under §133. Continue the milestone-wide product numbering under §119.

| Task | Approved responsibility | Commands owned under §14 | First verification build |
|---|---|---|---|
| 2.2.2a [#104](https://github.com/SEARATS/sp-sounding/issues/104) | Implement Sounding.Client foundations and protocol communication | — | `0.2.18.1` |
| 2.2.2b [#105](https://github.com/SEARATS/sp-sounding/issues/105) | Implement controller persistence, request tracking, and recovery | — | `0.2.19.1` |
| 2.2.2c [#106](https://github.com/SEARATS/sp-sounding/issues/106) | Implement CLI foundations, output conventions, and help | `help` | `0.2.20.1` |
| 2.2.2d [#107](https://github.com/SEARATS/sp-sounding/issues/107) | Implement live inspection, waiting, and request recovery commands | `status`, `capabilities`, `wait`, `recover` | `0.2.21.1` |
| 2.2.2e [#108](https://github.com/SEARATS/sp-sounding/issues/108) | Implement installation diagnostics and version reporting | `doctor`, `version` | `0.2.22.1` |
| 2.2.2f [#109](https://github.com/SEARATS/sp-sounding/issues/109) | Implement capture discovery, offline inspection, and validation | `sessions`, `captures`, `inspect`, `validate` | `0.2.23.1` |
| 2.2.2g [#110](https://github.com/SEARATS/sp-sounding/issues/110) | Implement primary recording commands | `start`, `mark`, `stop`, `finish` | `0.2.24.1` |
| 2.2.2h [#111](https://github.com/SEARATS/sp-sounding/issues/111) | Implement remaining recording commands and explicit export | `freeze`, `cancel`, `discard`, `export` | `0.2.25.1` |
| 2.2.2i [#112](https://github.com/SEARATS/sp-sounding/issues/112) | Implement timed recording and automated completion | `run` | `0.2.26.1` |
| 2.2.2j [#113](https://github.com/SEARATS/sp-sounding/issues/113) | Package, document, and verify the client library and CLI | — | `0.2.27.1` |

### Division of responsibilities

1. **2.2.2a.** Create the independent .NET library without game assembly dependencies. Cover installation discovery, protocol compatibility, session identification, request serialization, atomic publication, sequencing, response validation, and communication deadlines.
2. **2.2.2b.** Manage persistent default and named controllers, pending mutations, request-specific locking, exact retries, lost acknowledgements, recovery queries, and uncertain outcomes across separate invocations.
3. **2.2.2c.** Establish the executable, argument parsing, shared options, command registration, text and JSON output, verbosity, diagnostics, exit codes, and interactive and non-interactive behavior. Generate help from command definitions.
4. **2.2.2d.** Provide snapshot and live inspection, capability discovery and reporting, condition-based waiting, and recovery of uncertain command outcomes.
5. **2.2.2e.** Diagnose installation, configuration, storage, compatibility, and communication. Distinguish installed and running versions. Verify discovery and reporting on Windows and under Proton.
6. **2.2.2f.** Implement shared recording selection and library discovery. Cover historical recordings, checkpoints, ZIPs, directories, phase statistics, annotations, integrity validation, and compatibility reporting.
7. **2.2.2g.** Cover recording preparation, naming, scenarios, presets, checkpoints, ordinary bookmarks, nested investigation phases, publication, and successful release.
8. **2.2.2h.** Cover Freeze and tail completion, Cancel and Discard confirmations, explicit export of Frozen captures, annotation safeguards, and publication retries.
9. **2.2.2i.** Implement the in-game monotonic schedule and automatic cutoff for continuous recording only. Coordinate publication, validation, and release in the client. Handle interruption, premature client exit, and recovery.
10. **2.2.2j.** Stage the complete Sounding package with both CLI executables under §152 and deliver the reusable library. Consolidate protocol documentation, installation instructions, command reference, and scripting examples. Verify cross-platform packaging and all 20 commands together before phase 2.3.

Each command task implements its applicable reusable library functionality alongside the CLI interface and verification. Each task supplies its relevant documentation and examples under §95. Task 2.2.2j consolidates and verifies them. Ordinary in-game use remains independent of the CLI.

Phase 2.3 retains full unattended qualification under #32 in the order set in §154. Milestone 3 retains the required Sea Power CLI integration feasibility investigation under §10. Milestone 4 retains any subsequently approved integration and release qualification.

## 143 · Task 2.2.2a — Sounding.Client foundations and protocol communication

Start after 2.2.1f merges under §142. The first verification build is `0.2.18.1`. Restrict mutating requests through the developing library to controlled verification until 2.2.2b passes acceptance and merges under §144.

1. **Library foundation.** Establish Sounding.Client as a reusable .NET library independent of Sea Power, Unity, BepInEx, and Keel assemblies. Consume the shared product version and expose structured results for the CLI and future integrations.
2. **Installation and path discovery.** Resolve the actual Sea Power installation and Sounding control directory on Windows and native Linux. Support custom Steam libraries, Proton installation mapping, exact casing, and the path protections in §§03, 58, and 110.
3. **Session discovery and compatibility.** Validate `Control/session.json`, including file identification, schema compatibility, session identity, recorder state, ownership, state revision, and protocol progress. Distinguish last-known state from verified responsiveness under §§61 and 89.
4. **Request construction and targeting.** Implement all 12 common fields under §73. Pin the intended session, controller, capture, operation, and expected revision as applicable. Preserve command parameters and admission deadlines.
5. **Atomic publication and sequencing.** Implement temporary file handling, atomic publication to the shared request slot, and session-wide sequencing under §§09 and 52–54. Refresh the sequence only for a request known to be unpublished. Preserve the original target, revision, and deadline.
6. **Response validation and consumption.** Implement all 19 common fields under §74. Check all six matching fields, interpret outcomes, preserve structured diagnostics, and remove only the client's own validated response after consumption.
7. **Deadlines and failure reporting.** Apply §12 independently to each stage. Distinguish confirmed failures from uncertain outcomes and preserve the request information needed for recovery in 2.2.2b.

| Communication stage | Default |
|---|---:|
| Shared request slot wait | 5 seconds |
| Admission expiry for an unaccepted request | 10 seconds |
| Ordinary response wait | 30 seconds |
| Export response wait | 120 seconds |

A response timeout never cancels accepted work, establishes failure, or authorizes another execution.

| Verification | Acceptance coverage |
|---|---|
| Library independence | Build and exercise the library without installed game or loader assemblies. |
| Installation discovery | Check default and custom libraries, incorrect paths, casing conflicts, inaccessible installations, and ambiguous discovery. |
| Compatibility | Exercise valid, malformed, incomplete, incompatible, and compatible newer minor-version files. |
| Request construction | Verify all 12 fields, GUIDs, nulls, timestamps, parameters, and revision requirements. |
| Response validation | Verify all 19 fields, mismatched identities, unrelated replies, structured diagnostics, and out-of-order completion. |
| Atomic publication | Exercise occupied slots, competing clients, interrupted publication, temporary files, and preservation of unrelated requests. |
| Sequencing | Race submissions, refresh a known unpublished sequence, preserve published requests, and verify continuity across captures. |
| Session protection | Exercise stale handshakes, game restart, re-enabling Sounding, and session replacement during communication. |
| Deadlines | Exercise slot timeout, admission expiry, ordinary response timeout, and prolonged accepted exports independently. |
| Cross-platform operation | Verify controlled communication on Windows and native Linux against Sea Power under Proton, including a genuine custom Steam library. |
| Protocol sequencing | Exercise live Status and Capabilities during an explicit Export under §§52, 54, and 159 using controlled requests. |

Task 2.2.2b owns persistent controller identities, pending requests, request locking, automatic retries, and recovery. Task 2.2.2c owns CLI arguments, presentation, JSON output, and exit codes. Task 2.2.2d owns user-facing live inspection, waiting, and recovery commands. Task 2.2.2e owns installation diagnostics and version reporting. Tasks 2.2.2f–i own their command-specific library operations and CLI integration. Task 2.2.2j owns final packaging, consolidated documentation, and integrated verification.

## 144 · Task 2.2.2b — Controller persistence, request tracking, and recovery

Start after 2.2.2a merges under §142. The first verification build is `0.2.19.1`. Lift the §143 restriction limiting mutating requests through the developing library to controlled verification only after 2.2.2b passes its acceptance requirements and merges.

1. **Persistent controller identities.** Manage the default and named controller GUIDs under the active installation's `BepInEx/Sounding/Client/Controllers/` directory. Preserve identities across invocations, updates, restarts, and installation moves under §§57–59.
2. **Pending requests.** Before publishing a mutation, atomically save its identity, target, sequence, parameters, revision, deadlines, and progress under §59. Keep the saved request accurate during any permitted sequence refresh. Read-only operations create no pending recovery records.
3. **Request-specific locking.** Under §67, hold an exclusive operating-system lock per original request through submission or recovery, sequence refresh, retries, response processing, and cleanup. Preserve independent access for unrelated operations.
4. **Automatic communication retries.** For eligible transient failures under §13, allow at most two additional attempts after 500 ms and then one second within the original deadline. Preserve the exact request and prevent duplicate execution.
5. **Read-only recovery.** Check for a validated matching response first. If needed, issue a separate read-only query in the original live session with its own request GUID and sequence under §§60 and 65–66. Never execute or republish the original mutation during recovery.
6. **Evidence and cleanup.** Distinguish success, failure, rejection, expiration, work in progress, and unresolved outcomes under §§64–66. Remove a resolved pending record only after validating and processing the result. Preserve unresolved records across crashes and timeouts.
7. **Failure handling and documentation.** Refuse mutation submission if identity or pending request storage cannot be established safely. Preserve existing files and eligible reads. Supply complete controller identity and pending mutation JSON examples under §95.

| Verification | Acceptance coverage |
|---|---|
| Controller identity | Exercise default and named controllers, simultaneous first use, separate workflows, restarts, and installation relocation. |
| Pending records | Verify atomic creation, permitted sequence refresh, accurate contents, and cleanup after confirmed resolution. |
| Read-only operation | Count zero pending records for snapshot reads, live queries, and recovery lookups. |
| Locking | Race submission against recovery and two recovery attempts against each other. Verify immediate contention reporting and automatic lock release after process termination. |
| Retries | Check timing, attempt limits, original deadlines, identical requests, and exactly one mutation. |
| Lost acknowledgements | Recover Start, Mark, Stop, Export, and Finish outcomes without repeating their effects. Include explicit Export replay and read-only recovery under §159. |
| Recovery evidence | Exercise all five §66 sources and cases with contradictory or insufficient evidence. |
| Storage failures | Deny controller and pending record writes. Verify existing files remain intact and unsafe submissions are refused. |
| Cross-platform operation | Verify equivalent locking, persistence, and recovery on Windows and native Linux with Proton. Include client activity in §31 aggregate I/O measurements. |

### Interruption cases

| Interruption point | Expected recovery behavior |
|---|---|
| After saving but before publication | Recovery never causes first execution. |
| During publication | Preserve uncertainty until reliable evidence establishes the outcome. |
| After acceptance | Recover the existing operation or its eventual result. |
| During export | Preserve the operation and report its progress or confirmed outcome. |
| After reply publication but before consumption | Recover directly from the matching response file. |
| After game restart | Check retained replies and never redirect the original mutation to the new session. |

Task 2.2.2a owns protocol communication and response validation. Task 2.2.2c owns CLI output, structured reporting, and exit codes. Task 2.2.2d owns the user-facing `recover` command, pending request selection, and reporting. Tasks 2.2.2g–i own command-specific recovery integration. Phase 2.3 owns end-to-end unattended failure and recovery qualification. Keep background recovery services, persistent request history, databases, and additional monitoring processes outside this task.

## 145 · Task 2.2.2c — CLI foundations, output conventions, and help

Start after 2.2.2b merges under §142. The first verification build is `0.2.20.1`. This task owns `help`.

1. **CLI foundation.** Establish the standalone Sounding.Cli project and `sounding-cli` executable using Sounding.Client. Consume the shared product version and remain independent of game assemblies.
2. **Command registration and parsing.** Establish shared command definitions, option handling, argument validation, discovery, and useful suggestions for invalid commands and parameters. Choose the parsing library during implementation based on compatibility, maintenance burden, and the approved behavior.
3. **Human-readable output.** Provide consistent summaries, verbose reports, progress, warnings, errors, and actionable guidance under §51. Send requested output to stdout and progress and diagnostics to stderr.
4. **Machine-readable output.** Implement independent CLI JSON schema `"1.0"` with all 11 common fields, the four optional result groups where applicable, structured diagnostics, native error details, and recorder observations under §§90–94.
5. **Exit codes and interruption.** Apply §§48–50 to exit codes, precedence, recoverable error classifications, and native termination reporting. Distinguish confirmed failures, uncertain outcomes, and interrupted operations.
6. **Interaction and confirmation.** Provide shared handling for default No, redirected input, `--yes`, `--json`, and handled Ctrl+C under §§51 and 83. Preserve all ownership, targeting, and eligibility checks.
7. **Help and discovery.** Generate general and command-specific help from registered definitions under §43. Support offline text and JSON discovery without contacting the game or executing the described operation. Advertise only functionality implemented in the installed build.

### Help behavior

| Scope | Equivalent invocation forms |
|---|---|
| General | `sounding-cli`, `sounding-cli help`, `sounding-cli --help`, and `sounding-cli -h` |
| Command | `sounding-cli help <command>`, `sounding-cli <command> --help`, and `sounding-cli <command> -h` |

Describe purpose, syntax, parameters, defaults, units, limits, applicable recorder states, ownership requirements, examples, warnings, and related commands. Each subsequent command task adds its own definitions, documentation, and examples. Keep `-h` exclusive to the standalone CLI.

### Verification coverage

Use controlled command definitions and representative results to verify shared behavior before later commands arrive. Keep placeholders out of the public CLI.

| Area | Acceptance coverage |
|---|---|
| Standalone operation | Launch and display help without Sea Power, BepInEx, Keel, or an active game installation. |
| Argument parsing | Exercise missing, invalid, conflicting, and unsupported parameters, including typo suggestions. |
| Help equivalence | Compare all four general and three command-specific forms within their respective groups. |
| Help safety | Verify help never executes an action, prompts for confirmation, contacts the game, or creates a pending mutation, even with action parameters. |
| Streams | Capture stdout, stderr, and the process exit code independently. |
| JSON | Check one complete UTF-8 document without a BOM, correct field types, nulls, arrays, timestamps, units, and structured diagnostics. |
| Exit codes | Exercise classifications, precedence, fallback codes, and unresolved operations with controlled results. |
| Confirmations | Check default No, explicit assent, missing `--yes`, redirected input, JSON mode, and interrupted confirmation. |
| Platforms | Verify Windows and native Linux operation, Unicode, handled interruptions, and observable native termination details. |
| Privacy | Check ordinary and verbose reports for sensitive and machine-specific information under the approved reporting rules. |

Tasks 2.2.2d–i register and verify their actual arguments, output, diagnostics, exit codes, and help. Task 2.2.2h exercises real Cancel and Discard confirmations. Task 2.2.2i covers Run interruption and recovery. Task 2.2.2j verifies all 20 commands together, consolidates examples, and qualifies packaged executables. Keep interactive tutorials, shell autocompletion, and extensive embedded documentation beyond v1 under §11.

## 146 · Task 2.2.2d — Live inspection, waiting, and request recovery

Start after 2.2.2c merges under §142. The first verification build is `0.2.21.1`. This task owns `status`, `capabilities`, `wait`, and `recover`.

1. **Status.** Implement snapshot and live inspection under §29. Report recorder state, ownership, identities, active phases, checkpoint progress, publication status, available actions, observation time, and information source.
2. **Capabilities.** Implement offline, snapshot, and live discovery under §30. Report the six measurement states, supported functionality, configuration, limits, provider evidence, and known restrictions.
3. **Live verification.** Require fresh matching responses for on-demand verification under §§61 and 89. Distinguish disabled, unavailable, initializing, incompatible, unconfirmed, and responsive states.
4. **Wait.** Implement all seven §38 conditions. Check immediately, then start with a 250 ms client-side snapshot interval subject to verification. Use a 30-second real-time default and accept finite timeout overrides. Confirm live conditions before reporting success. Preserve pinned session and capture identities.
5. **Recover.** Expose the §144 library protections under §§37 and 60–67. Support default and named controllers. Select a sole pending request automatically and require an explicit request GUID when several are outstanding. Distinguish all approved outcomes and recovery sources.
6. **Observer protections.** Preserve ownership, pending mutations, replay evidence, and recorder state. Avoid unnecessary queries, filesystem activity, hooks, and counter reads.
7. **CLI integration and documentation.** Supply command arguments, help, human-readable and JSON output, diagnostics, exit codes, and examples. Include complete JSON examples for snapshot Status, live Status, and Recover under §95.

### Wait conditions

| Condition | Success criterion |
|---|---|
| `ready` (default) | External Control is initialized and responding. |
| `idle` | The recorder is Idle and unowned. |
| `startable` | The recorder is ready, Idle, and able to accept Start. |
| `recording` | Sampling is active in Armed or Tail. |
| `frozen` | The targeted capture reached Frozen. |
| `exported` | The targeted capture published its final export. |
| `checkpoint` | The targeted capture published at least one completed checkpoint. |

### Verification coverage

| Area | Acceptance coverage |
|---|---|
| Status | Exercise all combinations of `--live`, `--verbose`, and `--json`, including stale snapshots and unavailable sessions. |
| Capabilities | Verify Available, Limited, Unavailable, Unsupported, Disabled, and Unverified, including valid zero measurements and provider failures. |
| Live verification | Exercise startup, prolonged inactivity, stale replies, restart, re-enabling Sounding, and incompatible protocol versions. |
| Wait | Check all seven conditions, immediate success, timeouts, Ctrl+C, cancellation, rapid re-arming, and session replacement. |
| Recover | Exercise zero, one, and multiple pending requests, controller isolation, all five §66 sources, and unresolved outcomes. |
| Concurrency | Inspect during recording, Tail, Frozen review, and Writing without interfering with ownership or pending operations. |
| Output | Verify text, JSON, diagnostics, observation timestamps, reason codes, and exit code precedence. |
| Performance | Measure polling frequency, filesystem activity, and response latency. Check that inspection introduces no additional recording or instrumentation work. |
| Platforms | Exercise Windows and native Linux clients against Sea Power on Windows and under Proton. |

### Recovery reporting cases

Apply the original operation's outcome and exit code whenever recovery establishes them under §§50 and 64–66.

| Situation | Expected CLI result | Exit code |
|---|---|---:|
| Nothing pending | Success | 0 |
| Recovered successful operation | Success | 0 |
| Recovered original rejection | Rejected | 3 |
| Confirmed expiration before acceptance | Expired | 5 |
| Original operation still executing when the recovery wait ends | In progress | 6 |
| Insufficient or contradictory evidence | Unconfirmed | 7 |
| Successful lookup of an Export that failed because the disk was full | Operating system error | 16 |

Tasks 2.2.2a–b own protocol communication, persistent request handling, and recovery mechanisms. Task 2.2.2e owns installation diagnostics and version reporting. Task 2.2.2f owns historical recording discovery, inspection, and validation. Tasks 2.2.2g–i repeat applicable checks against the completed recording and convenience commands. Task 2.2.2j verifies all 20 commands together. Phase 2.3 qualifies unattended operation. Keep continuous terminal monitoring, compound Wait conditions, bulk recovery, and interactive recovery management beyond v1 under §11.

## 147 · Task 2.2.2e — Installation diagnostics and version reporting

Start after 2.2.2d merges under §142. The first verification build is `0.2.22.1`. This task owns `doctor` and `version`.

1. **Installation diagnostics.** Verify Sea Power discovery, recognized files, BepInEx components, the Keel 0.9.0 minimum and required API where verifiable, Sounding installation, and duplicate plugin copies under §§02 and 41.
2. **Configuration diagnostics.** Identify invalid settings, conflicts, External Control configuration, and known launch overrides. Distinguish saved preferences from effective runtime settings.
3. **Storage and identity diagnostics.** Check directory accessibility, available space, path limits, exact casing, known permission problems, contradictory identity records, and unsafe session allocation. Explain corrective steps while preserving evidence under §§108–113.
4. **Communication diagnostics.** Identify unavailable sessions, incompatible protocols, malformed or protected handshakes, blocked request slots, and unresolved communication problems. Perform fresh live verification only with `--live`. Preserve ownership, pending requests, and replay evidence.
5. **Version reporting.** Report actual CLI, Sounding.Client, installed plugin, Keel, protocol, and schema versions where reliably available under §§42 and 118–120. Compare installed and running versions with `--live`. The `sounding-cli --version` shortcut returns only the CLI version.
6. **Extended environment reporting.** Include relevant build identifiers, source revisions, game scripts SHA-256, dependency versions, operating system, architecture, and Proton information in verbose output where available.
7. **Reporting and guidance.** Apply the §41 classifications, explain each skipped check, and provide actionable guidance. Supply command help, text and JSON output, diagnostics, exit codes, and privacy protections under §145.

### Doctor classifications

| Result | Meaning | Example |
|---|---|---|
| PASS | Successful check | Compatible Keel installation verified. |
| WARN | Potential problem or limitation | Installed and running Sounding versions differ. |
| FAIL | Confirmed problem | Installed Keel version is below 0.9.0. |
| INFO | Informational finding | External Control deliberately disabled during an offline check. |
| SKIP | Inapplicable or unperformed check | Runtime verification was not requested. |

### Verification coverage

| Area | Acceptance coverage |
|---|---|
| Installation | Exercise missing, incomplete, duplicate, outdated, and incompatible installations. |
| Configuration | Check invalid values, conflicting settings, launch overrides, and deliberately disabled External Control. |
| Storage | Check inaccessible directories, insufficient space, path restrictions, casing conflicts, and unverified write access. |
| Identity | Check contradictory reservations, recoverable discrepancies, and unsafe session allocation. |
| Communication | Exercise a closed game, startup, stale snapshots, blocked slots, protected files, and failed live verification. |
| Version reporting | Exercise client-only operation, matching and differing versions, installed updates, and subsequent game restart. |
| Compatibility | Check different product versions with compatible protocols and matching product versions with incompatible protocols. |
| Privacy | Exclude usernames, absolute paths, and unrelated system information from ordinary, verbose, and JSON reports. |
| Platforms | Exercise Windows and native Linux with Proton, including genuine custom Steam libraries. |
| Operational safety | Preserve ownership, pending requests, replay evidence, configuration, and recorded files. |

### Scope and task boundaries

Keep diagnostics focused on Sounding. Exclude automatic repairs, dependency installation, configuration changes, automatic quarantine actions by Doctor, game launches, recording activation, instrumentation, internet access, update checks, and general system diagnostics. Avoid filesystem write probes by default and disclose unverified write access.

Tasks 2.2.2a–b own discovery, communication, persistence, and recovery mechanisms. Task 2.2.2d owns recorder status and measurement capability reporting. Task 2.2.2f owns comprehensive recording integrity and schema validation. Task 2.2.2j owns packaged diagnostic tools and consolidated documentation. Milestone 4 retains stable release numbering and coordinated release verification.

## 148 · Task 2.2.2f — Capture discovery, offline inspection, and validation

Start after 2.2.2e merges under §142. The first verification build is `0.2.23.1`. This task owns `sessions`, `captures`, `inspect`, and `validate`.

1. **Recording discovery.** Discover recordings on demand across recognized capture locations under §114, including historical Milestone 1 data. Group matching copies by authoritative GUIDs, preserve conflicting identities, and support explicit library selection.
2. **Shared selection.** Apply the session, capture, checkpoint, phase, GUID, relative selection, and path rules in §§33, 36, 39, and 87 where applicable. Resolve and pin a target once per operation. Verify `current` live.
3. **Listings.** Implement chronological ordering, filters, search, default limits, distinct counts, and annotation and phase indicators under §§32 and 34. Report recording outcome and data availability independently.
4. **Inspection.** Provide summary and verbose reports under §36. Cover inclusive and exclusive phases, all three frame budgets, coverage, retained history, bookmarks, and Original and Annotated views.
5. **Validation.** Integrate comprehensive schema, package, checksum, identity, measurement, timeline, hierarchy, and statistical consistency checks under §§39–40. Recalculate statistics where sufficient original observations remain.
6. **Compatibility and evidence.** Read ZIPs directly, extracted and uncompressed directories, independent checkpoints, and historical schemas. Preserve original files and distinguish damage from documented measurement limitations.
7. **CLI integration and documentation.** Supply arguments, help, text and JSON output, diagnostics, reason codes, exit codes, and examples. Include the complete §95 offline Validate JSON example.

### Command processing boundaries

| Command | Scope |
|---|---|
| `sessions` | Lightweight session discovery and recording counts. |
| `captures` | Recording metadata, availability, outcomes, and compact summaries. |
| `inspect` | Requested measurements, statistics, phases, annotations, and supporting information. |
| `validate` | Comprehensive integrity and consistency verification, including applicable SHA-256 checksums. |

### Verification coverage

| Area | Acceptance coverage |
|---|---|
| Discovery | Exercise default and legacy locations, explicit roots, missing directories, inaccessible locations, and conflicting copies. |
| Listings | Check the default 20 results, filters, date boundaries, Unicode, numeric ordering beyond 9999, and empty results. |
| Selection | Exercise canonical and abbreviated references, GUID prefixes, ambiguous identities, relative selectors, renamed recordings, and concurrent publication. |
| Packaging | Compare ZIPs, extracted copies, uncompressed directories, isolated checkpoints, and historical Milestone 1 recordings. |
| Inspection | Compare text and JSON against known measurements, nested phases, annotation overrides, and retained-history limitations. |
| Integrity | Alter manifest statistics and measurement files separately in fixture copies. Check missing checksums, malformed tables, and inconsistent relationships. |
| Compatibility | Check supported historical schemas, compatible minor additions, and unsupported major versions. |
| Recovery | Exercise checkpoint-only recordings, missing tails, interrupted captures, and damaged finals with surviving checkpoints. |
| Performance | Measure discovery and inspection costs. Avoid unnecessary hashing, extraction, background scanning, and persistent indexing. |
| Platforms | Verify Windows and native Linux clients against recordings from both supported retail platforms. |

Apply §88. Valid returns 0 in both modes. Valid with warnings returns 0 normally and 1 under `--strict`, retaining its classification. Invalid and Incompatible each return 1. Unable to validate returns the applicable underlying error code. Documented rollover, measurement gaps, unavailable providers, truncated phases, and unknown recording tails remain informational in both modes.

### Selection and recovery cases

| Situation | Expected behavior |
|---|---|
| No matching sessions or captures | Return a successful empty listing. |
| No recording for default inspection | Report `target_not_found`. |
| Ambiguous reference | Report `ambiguous_target` and identify the candidates. |
| No final export, completed checkpoints available | Select the latest completed checkpoint by default and disclose its cutoff. |
| Damaged final export, valid checkpoint available | Report the damage and offer explicit checkpoint selection. |
| Matching ZIP and extracted copy | Show one logical recording and prefer the ZIP. |
| Damaged supplementary annotations | Preserve access to the original recording and report the warning. |

Tasks 2.2.1b–c own accounting, serialization, underlying readers, and phase recovery. Task 2.2.1f owns annotation storage and editing. Task 2.2.2d owns live recorder inspection and request outcome recovery. Task 2.2.2i owns automatic validation and release during Run. Task 2.2.2j owns integrated verification and packaging. Milestone 4 retains configurable storage regression testing and advanced graphical analysis. Defer bulk validation, automatic repair, arbitrary statistical queries, custom report templates, and persistent library management beyond v1 under §11.

## 149 · Task 2.2.2g — Primary recording commands

Start after 2.2.2f merges under §142. The first verification build is `0.2.24.1`. This task owns `start`, `mark`, `stop`, and `finish`.

1. **Recording preparation.** Implement all seven Start options under §15 for session name, capture name, scenario override, mode, preset, checkpoint interval, and checkpoint limit. Check readiness, configuration, and persistent allocation before arming.
2. **Initialization.** Establish controller ownership, return assigned identities, and report effective settings and measurement limitations. Acknowledge success only once recording initialization completes.
3. **Ordinary bookmarks.** Implement Mark under §16 with optional labels, categories, and notes. Preserve numbered defaults, External origin, recording context, and separate request, receipt, and application timestamps.
4. **Investigation phases.** Implement Begin and End through Mark under §§17–19. Support nesting, all three End forms, pinned phase identities, separate opening and closing notes, capacity limits, and phase-specific reasons.
5. **Stop and publication.** Apply §24 to immediate cutoff, phase truncation, final export, reporting, explicit retries, and verification of existing output. Retain the Frozen recording and ownership after successful or failed publication.
6. **Finish and release.** Require successful final publication and resolution of unsaved annotations under §§25 and 141. Release only the targeted capture, preserve published evidence, and acknowledge Idle after cleanup.
7. **CLI integration and recovery.** Use persistent controllers, pending request records, sequencing, state revisions, exact retries, and lost acknowledgement recovery across all four commands. Provide structured results, diagnostics, exit codes, help, and examples.

### Successful lifecycle

| Command | Result | Recorder state |
|---|---|---|
| `start` | Initialized and ready for the workload | Armed |
| `mark` | One bookmark inserted | Armed or Tail |
| `mark --begin` | One investigation phase opened | Armed or Tail |
| `mark --end` | Innermost phase completed | Armed or Tail |
| `stop` | Final recording published | Frozen |
| `finish` | Resources and ownership released | Idle |

### Verification coverage

Verify at least two consecutive, independently marked recordings within the same game process. Check numbering continuity, ownership release, and recording isolation before phase 2.3.

| Area | Acceptance coverage |
|---|---|
| Start | Exercise defaults, explicit options, both modes, unavailable presets, naming restrictions, allocation failures, and optional measurement warnings. |
| Checkpoints | Verify disabled by default, valid and invalid intervals, count limits, and continued sampling at capacity. |
| Bookmarks | Verify generated labels, Unicode, categories, text limits, timing, and one insertion on replay. |
| Phases | Exercise nested and repeated names, delayed End requests, capacity limits, mismatched targets, and unchanged identifiers after rejection. |
| Stop | Exercise immediate cutoff from Armed and Tail, active checkpoint writes, phase truncation, publication failure, retry, and repeated Stop. |
| Finish | Exercise premature release, unpublished captures, busy writers, unsaved annotations, cleanup, and replay after release. |
| Ownership | Exercise default and named controllers, separate invocations, conflicting controllers, confirmed takeover, and stale targets. |
| Recovery | Lose acknowledgements for all four commands, restart the client, observe accepted work in progress, and verify no duplicate mutations. |
| Output | Verify command-specific results, text, JSON, verbose diagnostics, reason codes, and exit codes. |
| Retail operation | Exercise complete workflows on Windows and Ubuntu with Proton, including panel-closed operation, a paused simulation, and an unfocused game. |

### Publication and recovery cases

| Situation | Expected behavior |
|---|---|
| Successful Stop with a lost acknowledgement | Recover the original publication without exporting again. |
| Confirmed export failure | Preserve Frozen ownership and permit an explicit retry. |
| New Stop after successful publication | Return the verified existing destination without rewriting files. |
| Published output moved, deleted, or replaced | Report the discrepancy and preserve existing evidence. |
| Finish with unsaved annotations | Reject release and preserve the recording and edits. |
| Successful Finish with a lost acknowledgement | Recover the original release result without affecting a subsequent recording. |

Task 2.2.2h owns Freeze, Cancel, Discard, and explicit Export. Task 2.2.2i owns scheduled cutoff and automatic publication, validation, and release through Run. Task 2.2.2j owns packaged CLI verification and consolidated documentation. Phase 2.3 retains full unattended runner qualification, interference testing, and interruption recovery.

## 150 · Task 2.2.2h — Remaining recording commands and explicit export

Start after 2.2.2g merges under §142. The first verification build is `0.2.25.1`. This task owns `freeze`, `cancel`, `discard`, and `export`.

1. **Freeze.** Apply §23 in both modes. Sounding acknowledges initiation and frees the request slot. The CLI waits for the targeted capture to reach Frozen before reporting success. Preserve the original two-second tail deadline across repeated requests and additional hitches. Freeze retains ownership without initiating final export.
2. **Cancel.** Under §26, cancel confirmed active recordings in Armed or strictly before the Tail deadline. Stop sampling and scheduling checkpoints, let sealed writes finish, report failures, preserve completed checkpoints, and release ownership after cleanup.
3. **Discard.** Under §27, release a confirmed Frozen capture regardless of publication status. Abandon unsaved changes and preserve all saved recordings, checkpoints, and annotation files.
4. **Explicit Export.** Publish only the current owned Frozen capture under §47. Support optional capture identity verification, atomic publication, explicit retries, and existing-output verification. Preserve the established destination and format. Keep the capture Frozen and owned after success or failure. Standalone validation and release remain separate operations.
5. **Confirmation.** Apply default No, `--yes`, redirected input handling, JSON mode, and handled Ctrl+C under §§51 and 83. Pin the target before prompting. Revalidate identity, ownership, state revision, eligibility, and relevant unsaved changes immediately before execution.
6. **Recovery and evidence.** Preserve exact replay, lost acknowledgement recovery, timeout handling, and separate annotation failure reporting. Protect later captures from stale requests.
7. **CLI integration.** Supply arguments, help, text and JSON output, diagnostics, reason codes, exit codes, and examples for all four commands.

### Recorder state matrix

Apply this matrix to new requests under §§23, 26–27, 47, and 77. Exact retries follow the original operation and retain its outcome.

| State | Freeze | Cancel | Discard | Export |
|---|---|---|---|---|
| Idle | Reject | Reject | Reject | Reject |
| Armed | Begin Tail | Confirm and cancel | Reject | Reject |
| Tail | Preserve deadline | Cancel only if confirmed and applied before the deadline | Reject | Reject |
| Closing | Busy | Busy | Busy | Busy |
| Frozen | Acknowledge existing state | Reject | Confirm and discard | Publish or verify existing output |
| Writing | Busy | Reject | Reject | Busy |

### Cancel and Discard confirmations

| Situation | Expected result | Exit code |
|---|---|---|
| Interactive Yes | Proceed after revalidation | Action-dependent |
| Explicit `--yes` | Proceed after revalidation | Action-dependent |
| Interactive No or default No | `confirmation_declined` | 3 |
| Non-interactive without `--yes` | `confirmation_required` | 2 |
| JSON mode without `--yes` | `confirmation_required` | 2 |
| Handled Ctrl+C during confirmation | `user_interrupted` | 9 |

Declined, missing, and interrupted confirmations create no pending mutation record or recorder request. Invalidate an interactive Discard confirmation if pending annotation edits change before execution.

### Verification coverage

| Area | Acceptance coverage |
|---|---|
| Freeze | Exercise both modes, repeated requests, additional hitches, early Stop, short prehistory, dropped measurements, and active phase truncation. |
| Tail deadline | Attempt Cancel immediately before, exactly at, and after the deadline, including without a subsequent heartbeat. Preserve the completed capture at or after the deadline. |
| Cancel | Check completed checkpoints, active and failed checkpoint writes, consumed capture numbers, and absence of final export. |
| Discard | Exercise unpublished, failed, and successfully published recordings with saved and unsaved annotations. |
| Export | Verify ZIP and directory output, checksums, explicit retry, repeated requests, and unchanged existing exports. |
| Confirmation | Change ownership, replace captures, edit annotations, and exercise stale recorder revisions during confirmation. |
| Recovery | Lose acknowledgements, interrupt the client, delay responses, replay exact requests, and recover after release. |
| Concurrency | Exercise authorized intervention during Freeze, busy writers, conflicting controllers, and rapid re-arming. |
| Retail operation | Exercise complete workflows on Windows and Ubuntu with Proton, including panel-closed and unattended operation. |

Task 2.2.2g owns primary recording workflows, Stop publication, and Finish release. Task 2.2.2i owns timed recording, automatic publication, validation, release, and Run interruption handling. Task 2.2.2j verifies all 20 commands together and packages the distribution. Phase 2.3 retains comprehensive unattended qualification and interference testing.

## 151 · Task 2.2.2i — Timed recording and automated completion

Start after 2.2.2h merges under §142. The first verification build is `0.2.26.1`. This task owns `run`.

1. **Run preparation.** Require a positive whole-second duration. Reuse Start's naming, scenario, preset, and checkpoint options under §§15, 45, and 99–101. Use continuous recording exclusively in v1 and reject any `--mode` argument before arming.
2. **In-game scheduling.** Anchor the deadline to successful sampling start on the recorder's monotonic clock under §44. Pauses, hitches, and loading delays count toward elapsed time. Client communication, mission clock changes, and simulation speed never shift the deadline.
3. **Automatic cutoff.** Stop sampling on the first applicable recorder update at or after the deadline, independently of the client. Preserve requested and actual durations, overshoot, measurement gaps, and coverage. Retain the owned Frozen recording. The timer alone never publishes or releases it.
4. **Automated publication.** Have the client confirm that the targeted recording reached Frozen and publish through the shared Export functionality under §47. Preserve identity, destination, format, and checkpoint evidence.
5. **Validation and release.** Comprehensively validate the exact publication under §§39–40 and 88, including SHA-256 verification. Keep the recording Frozen and owned during validation. Apply normal validation and annotation safeguards before Finish. Confirm release and Idle before reporting normal completion.
6. **Interruption and recovery.** Apply §§46, 50, and 82 to Ctrl+C, unexpected client exit, takeover, game interruption, publication failure, validation failure, and lost acknowledgements. Preserve recoverable evidence and prevent duplicate operations.
7. **Reporting and documentation.** Supply progress, final measurement summaries, requested and actual timing, recording and publication outcomes, validation and checksum results, coverage limitations, diagnostics, and exit codes under §§46 and 51. Provide human-readable and JSON results, help, and the successful and interrupted Run JSON examples under §95.

### Interruption and failure behavior

| Situation | Expected behavior |
|---|---|
| Normal completion | Publish, validate, release, and confirm Idle. |
| Handled Ctrl+C while recording | Use Stop for early cutoff and publication, then validate and release when eligible. Even if the partial recording is saved, validated, and released, report Run as `failed` with `user_interrupted` (9). Report each stage separately. |
| Unexpected client exit while recording | Continue to the scheduled cutoff and retain the owned Frozen recording for recovery. |
| Manual takeover | Stop automation and preserve manual ownership. |
| Confirmed game interruption | Report the interruption and identify available checkpoints. |
| Publication failure | Retain the Frozen recording for explicit retry. |
| Invalid, Incompatible, or Unable to validate | Preserve published evidence and retain the Frozen recording. |
| Valid with warnings | Report warnings and proceed to eligible release. |
| Unsaved annotations | Block automatic release and preserve edits. |
| Lost acknowledgement | Preserve the pending request and recover the original outcome safely. |

Never automatically Cancel or Discard a failed Run. Apply §50 precedence when subsequent work fails or remains uncertain, retaining the interruption details.

### Deterministic timing fixture

Request a 60-second recording with a 30-second checkpoint interval. Simulate a stall beginning at 59.5 seconds and the next recorder update at 62 seconds.

| Observation | Expected result |
|---|---|
| Requested and actual durations | 60 seconds requested and 62 seconds actual. |
| Overshoot | 2 seconds. |
| First checkpoint | Published at 30 seconds with normal writer availability. |
| Second checkpoint | Suppressed because recording termination takes precedence under §102. |
| Final cutoff | First applicable update at 62 seconds. |
| Measurement gap | Report according to observed coverage. |

Repeat without the stall to verify cutoff at exactly 60 seconds. Repeat with the CLI terminated before the deadline to verify independent in-game scheduling.

### Additional verification coverage

| Area | Acceptance coverage |
|---|---|
| Parameters | Exercise minimum and longer durations, invalid inputs, overflow, rejected mode overrides, and checkpoint configuration. |
| Timing | Exercise accelerated simulation, pauses, mission clock resets, repeated hitches, delayed Start acknowledgement, and a duration exceeding the communication timeout. |
| Publication | Verify ZIP and directory output, sealed checkpoint writes, atomic publication, and identity preservation. |
| Validation | Exercise all five classifications and verify the pinned publication even if another recording becomes the latest. |
| Recovery | Interrupt communication at each operation and recover without duplicate execution. |
| Exit codes | Check successful partial publication, validation, and release after interruption (9), a confirmed disk-full failure (16), and unresolved publication (7). |
| Retail operation | Verify equivalent workflows on Windows and Ubuntu with Proton, including panel-closed and unfocused recording. |

Task 2.2.2f owns shared validation and integrity checks. Tasks 2.2.2g–h own recording, publication, and release commands. Task 2.2.2j owns packaged distribution, consolidated documentation, and integrated verification. Phase 2.3 retains comprehensive unattended runner and interruption qualification. Defer mission-time durations, duration expressions, repeated runs, and configurable warm-up periods beyond v1 under §11.

## 152 · Combined Sounding distribution

Distribute the complete Sounding mod through one Steam Workshop item and a matching complete package on GitHub Releases. Include the same game plugin and both self-contained, single-file CLI executables in each. Do not publish separate CLI downloads on GitHub Releases.

| Package path | Purpose |
|---|---|
| `Sounding.dll` | One plugin for Sea Power on Windows and under Proton. |
| `_info.ini` and `LICENSE.txt` | Existing mod metadata and license. |
| `CLI/Windows/sounding-cli.exe` | Windows x64 CLI. |
| `CLI/Linux/sounding-cli` | Native Linux x64 CLI, including control of Sea Power under Proton. |

**Planned UI dependency.** The table describes the current five-file package. [Section 161](later-milestones.md#161--keel-as-the-only-required-mod-dependency) allows a pinned `Controls.dll` alongside `Sounding.dll` once qualified. Keep the existing package checks until the build, inventory, notices, and installation guidance change together. Neither CLI should load the UI library.

Users can run the appropriate executable in place or copy just that file from either complete package to another location. Keep the CLI independent of game assemblies, a separate .NET installation, and adjacent package files. Live commands still require a reachable Sounding installation. Manual Control requires no CLI invocation. A copied executable is updated by copying the replacement from a newer complete package.

For 2.2.2j, stage the combined package and verify both executables in place and after copying each one out alone. Record the package size, check Linux execution permissions, and verify Keel discovery and startup behavior with the bundled tools present. Retain the shared version and artifact evidence under §§118–119. Milestone 4 retains release qualification and publication, including verification of the actual distribution paths. Preserve the Milestone 3 Sea Power CLI investigation under §10.

## 153 · Task 2.2.2j — Package, document, and verify the client library and CLI

Start after 2.2.2i merges under §142. The first verification build is `0.2.27.1`. This final task in phase 2.2.2 stages the complete §152 package and verifies all 20 v1 commands together.

1. **CLI packaging.** Produce self-contained, single-file Windows x64 and native Linux x64 executables from the shared CLI project.
2. **Combined distribution.** Stage the §152 layout with both executables and one identical plugin DLL for Windows and Proton. Keep the CLI optional for in-game use.
3. **Client library.** Deliver Sounding.Client as a reusable build artifact with documented integration instructions. Require no separate public distribution or NuGet publication for v1.
4. **Versioning and integrity.** Use the shared product version under §§118–119, record SHA-256 checksums, and verify the expected package contents.
5. **Protocol documentation.** Consolidate the External Control specification, schemas, compatibility rules, recovery procedures, and complete examples assigned under §95.
6. **User documentation.** Cover installation, executable locations, copying, updates, all 20 commands, scripting examples, troubleshooting, and exit codes.
7. **Integrated verification.** Exercise the packaged CLI and reusable library on Windows and native Linux, including control of Sea Power under Proton.

### Verification requirements

| Check | Expected result |
|---|---|
| Package contents | All required files are present with no unexpected dependencies. Versions and checksums identify the artifacts under review. |
| Windows execution | The bundled CLI runs without a separately installed modern .NET runtime. |
| Native Linux execution | The bundled CLI runs outside Proton and communicates with the game under Proton. |
| Independent execution | Run each executable in place and after copying only that file to another directory. Both locations support the same operations. |
| Offline operation | Help, version reporting, inspection, and validation work without Sea Power installed. Use supplied recordings for inspection and validation. |
| Linux permissions | Verify executable permissions and document any required corrective action. |
| Keel compatibility | Neither bundled tool causes unintended plugin discovery, assembly conflicts, or loading failures. |
| Manual Control | Normal in-game operation works without launching either executable. |
| Integrated commands | Exercise the approved behavior of all 20 commands using the packaged executables. |
| Documentation | Representative examples agree with verified behavior and output under §95. |
| Performance | Record package size, CLI startup time, and any change in game startup overhead with the bundled tools present. |
| Library integration | A minimal independent .NET consumer uses Sounding.Client without game assemblies. |

### Task boundaries

Earlier command tasks retain detailed failure and recovery verification. Phase 2.3 retains comprehensive unattended operation and interference qualification. Milestone 3 retains the Sea Power CLI feasibility investigation under §10. Milestone 4 retains actual Workshop delivery verification, release qualification, and publication under §152. Publish no separate CLI downloads.
