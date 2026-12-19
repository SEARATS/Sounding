# Recorder, ownership, and release scope

**Planned v1 behavior and acceptance criteria.** Start here for startup, data layout, ownership, launch flags, deadlines, and safe retries. The recorder belongs to the enabled plugin session. Clients and the panel share its decisions.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [01 · Scope and sequence](#01--scope-and-sequence)
- [02 · Keel, plugin identity, and terminology](#02--keel-plugin-identity-and-terminology)
- [03 · Storage, path contract, and time](#03--storage-path-contract-and-time)
- [04 · Identity, allocation, persistence, and recovery](#04--identity-allocation-persistence-and-recovery)
- [05 · Descriptions, naming, and path budget](#05--descriptions-naming-and-path-budget)
- [06 · Versioned files and historical data](#06--versioned-files-and-historical-data)
- [07 · Configuration, readiness, and polling](#07--configuration-readiness-and-polling)
- [08 · Control ownership and failure](#08--control-ownership-and-failure)
- [09 · Files, command lifecycle, and replay](#09--files-command-lifecycle-and-replay)
- [10 · Client tooling and integration roadmap](#10--client-tooling-and-integration-roadmap)
- [11 · Release scope and deferred features](#11--release-scope-and-deferred-features)
- [12 · Command deadlines and CLI overrides](#12--command-deadlines-and-cli-overrides)
- [13 · Automatic retries, lost acknowledgements, and retention](#13--automatic-retries-lost-acknowledgements-and-retention)

## 01 · Scope and sequence

- [Milestone 1](../verification/milestone-1.md) closed with [PR #89](https://github.com/SEARATS/sp-sounding/pull/89). Its checks describe the tested baseline.
- The first implementation task in Milestone 2 is the **Keel 0.9.0 minimum compatibility** prerequisite [#90](https://github.com/SEARATS/sp-sounding/issues/90) under [phase #24](https://github.com/SEARATS/sp-sounding/issues/24), with its own issue, branch, PR, and offline and retail evidence. Include the versioning requirements in §120 in that task. Follow it with the dedicated **Establish session and capture identities** prerequisite [#91](https://github.com/SEARATS/sp-sounding/issues/91) under the same phase (§121). Keep existing task IDs and numbers. Only the Keel prerequisite is eligible for Ready at pickup. Leave [#25](https://github.com/SEARATS/sp-sounding/issues/25) in Backlog until both prerequisites are accepted and merged.
- Keep a single shared recorder. #25 establishes paths and the session handshake under §122. Under §123, #26 owns request polling, shared execution, capture ownership, and the first four recording actions. #27 owns deterministic replay, rejection, recovery, and request housekeeping. Task 2.1d adds Freeze, Cancel, Discard, and the Frozen-only Export operation under §159. Continuous recording, bounded checkpoints, and interrupted-write recovery remain in #29–31. Follow #31 with tasks 2.2d and 2.2e for final capture contents and packaging under §130. Complete investigation phases and recording annotations in 2.2.1, then Sounding.Client and Sounding CLI in 2.2.2, before unattended qualification in 2.3 under §133.
- Investigate Sea Power CLI integration in M3, before M4. A feasibility decision is required before v1. Integrate and qualify in M4 before 4.3 if feasible and coordinated. Add an Options tab, configurable capture storage, and manual history reconciliation in M4.

## 02 · Keel, plugin identity, and terminology

- Require Keel **0.9.0 or newer** for all in-game Sounding functionality, including manual use. Verify the loaded version and required public API capabilities. The [v0.9.0 API](https://github.com/SEARATS/sp-rats-keel/blob/v0.9.0/src/SeaPowerKeel/Keel.cs#L28-L52) exposes the version and `GetUiState()`. Under §161, keep the sole required Workshop dependency on Keel item `3835527459` and its GUID `dev.sewerlabs.seapowerkeel`. Do not assume the Workshop dependency line enforces a minimum version.
- Remove legacy manual first-arm and main-menu discovery fallbacks. Use a single startup path. Wait for startup to finish, preserve Keel report input ownership, and retain idempotent teardown. Missing, too old, or incompatible Keel leaves Sounding inactive with an actionable diagnostic when the plugin can run. Leave the game and other mods operational. Keep the offline reader independent of Keel, Unity, BepInEx, and the game.
- Raise the minimum only through an intentional compatibility decision with documentation and regression evidence. Verify later versions against the required API before claiming support.
- Retain `dev.sewerlabs.sounding`, `Sounding.dll`, and `BepInEx/config/dev.sewerlabs.sounding.cfg`. Keep the existing plugin ID. Future related IDs may use `dev.sewerlabs.sounding.<component>`.
- **Manual Control** covers the panel and keyboard. **External Control** uses the local filesystem and the `Control/` directory. Both operate on the same recorder.

## 03 · Storage, path contract, and time

Use the active `Paths.BepInExRootPath` as the default base. Agree on one relative root between the game and the external runner. Under the default layout, exchange paths relative to BepInEx using `/` and exact casing, and use native filesystem operations on each side. Keep the panel's useful local destination display. Reject traversal, rooted input, and escapes from the agreed root. Report casing conflicts without silently renaming existing directories.

```text
BepInEx/
├── config/dev.sewerlabs.sounding.cfg
└── Sounding/
    ├── state.json
    ├── state.json.bak
    ├── Client/
    │   └── Controllers/
    │       ├── default/
    │       │   ├── controller.json
    │       │   └── Pending/
    │       │       └── <request_guid>.json
    │       └── agi-benchmark/
    │           └── controller.json
    ├── Control/
    │   ├── session.lock
    │   ├── session.json
    │   ├── request.json
    │   ├── Responses/<request_guid>.json
    │   └── Quarantine/    (created only when needed)
    └── Captures/
        └── S0042_20261214-143000_AGI_Investigation/
            ├── S0042-C0001_Baseline.zip
            ├── S0042-C0001.checkpoints/
            │   └── 0001/
            ├── S0042-C0002_AGI_Enabled.zip
            ├── S0042-C0003_AGI_and_Pop-Out/
            ├── S0042-C0003.annotations.json
            └── S0042-C0003.outcome.json
```

- Keep installation state, client identities and recovery data (§§58–59), protocol files, diagnostics, and default capture storage together under `BepInEx/Sounding/`. The example shows one pending mutation for the default controller and a named controller without pending work. Keep player preferences in the BepInEx config. Document backing up the Sounding data directory before removing the loader. Avoid assumptions about Steam Cloud backup.
- A Linux runner resolves the real Steam library for app `1286220` and verifies the installation used by the running Proton player. Do not rely on a fixed drive letter, Wine prefix, home path, default library, or the first executable found. Cover a genuine custom Steam library. Qualify Flatpak separately.
- Create a session's capture directory only when output needs writing. No empty folders just for playing or discarding a recording. Use same-filesystem staging and rename, including on an alternate storage volume. Apply §112 when the configured capture root changes. Keep historical `PerformanceAnalyzer/Captures/` files readable in place.
- Session folder pattern is `S0001_yyyyMMdd-HHmmss[_Optional_Name]`, using the original session start in the recording computer's local time, 24-hour clock, and whole seconds. Use the capture base name `S0001-C0001[_Optional_Name]` without a capture date or time. Append `.zip` by default or write the equivalent plain directory. Optional suffixes include the separator only when present. Preserve the destination and format across retries. See §35 for final packaging and shared annotations and §98 for checkpoint directories.
- Use local time for names, normal displays, and user-facing output. Respect regional display preferences where practical. Preserve original local session and capture times with explicit UTC offsets and full available precision in metadata. Preserve the UTC anchor for absolute correlation, interchange, and compatibility. Keep monotonic Stopwatch ticks and session-relative integer microseconds for performance measurements. Mission time remains separate. Do not infer recording time from filesystem timestamps or recompute local times using the export computer's offset.

## 04 · Identity, allocation, persistence, and recovery

- A fresh internal session GUID is generated on plugin enable, including re-enable and process restart. All captures in that enabled session share it. Each arm has its own capture GUID. GUIDs remain authoritative for automation, sharing, replay protection, and distinguishing independent installations. A session GUID exists before a sequential session ID or capture directory.
- Assign the human-readable session number on the **first successful recording** of the enabled session. Do not reserve a number for an ordinary launch, startup discovery, or handshake alone. Retain the assigned number until the session ends. A failed first arm after a persisted reservation (§70), cancellation, or discard can leave gaps. Never deliberately reuse a known allocated number. Keep numbering installation-specific across restarts.
- `S0001` and `S0001-C0001` use four digits minimum, with the capture number restarting at 1 in each new session. Use the existing capture generation mechanism where appropriate. Expand to `S10000` and `C10000` without wrapping. Use checked 64-bit counters and numeric sorting. Preserve identity through segment changes, freeze, export, retries, and takeover.
- Store the highest reserved session number in `Sounding/state.json` with `"schema_version": "1.0"` and `last_session_number`. Include successfully persisted reservations even if arming subsequently fails (§70). Keep `state.json.bak`. Coordinate simultaneous allocators, reserve numbers safely, and update atomically. No recurring counter work on idle frames. Account for crashes and failed allocation without silently reissuing a known number.
- On allocation, compare valid primary state, backup, and recognizable top-level session references. Perform a deeper scan when state is missing, damaged, outdated, or inconsistent. Read relevant directory references and manifests without loading frame tables. Allow explicit manual reconciliation from M4 Options. Keep scans outside measured callbacks.
- Preserve the highest credible allocation even if the user removed older files. For conflicting names and metadata, flag the discrepancy, reserve known occupied references, and preserve the evidence. Examples include mismatched folder and manifest IDs, two GUIDs sharing a reference, empty session directories, and partial writes. Apply §108 when weighing contradictory evidence. Accept changed descriptive suffixes when the identities agree. Legacy GUID-only captures do not contribute sequential IDs.
- Reconstruct application state only. Do not automatically rename, move, rewrite, delete, or renumber recordings. If every trace of prior allocations has disappeared, numbering can restart at `S0001`. GUIDs still distinguish histories. Apply §107 to recording histories imported from other installations.
- For irrecoverable persistence failure, allow manual recording with a clearly distinguishable temporary identity and a warning. See §69 for the reference format and lifetime and §109 for recovery and fallback conditions. Automated recording returns an explicit persistence error. Preserve files with unsupported future schemas. Never treat a newer valid schema as ordinary corruption or overwrite it during reconciliation.

## 05 · Descriptions, naming, and path budget

| Field | Meaning and persistence | Limit |
|---|---|---|
| Session name | Optional investigation name. Retain across that session's recordings. Clear in a new session. | 64 user-perceived characters for display and metadata, up to 32 user-perceived characters for the filesystem suffix |
| Capture name | Optional description of this recording or configuration. Clear on Finish, Cancel, or Discard. | 64 user-perceived characters for display and metadata, up to 32 user-perceived characters for the filesystem suffix |
| Scenario | Workload or mission, independent of both names. Detect at the start of each capture where supported. | 128 characters, excluded from folder names |

- Support optional names in the panel and client protocol with generated defaults. Users may intentionally repeat descriptions. Descriptive names never replace identities. Suggested configurable default names have no final persistence policy beyond the agreed lifecycle above. Custom naming templates remain deferred.
- Preserve the original detected scenario alongside any manual override. Allow an override before publication, clear it between captures, and persist the automatic detection preference. Apply §115 at capture start and §116 to subsequent context transitions. Investigate the bindings for menu, editor, scenario, campaign, localization, and unknown cases. Describe unverified availability honestly.
- A session name can change until the first export or checkpoint **attempt** fixes its destination. The session folder then remains fixed. Each capture name can change during recording or frozen review until that capture's first export or checkpoint attempt. Apply §103 to the timing of the locks, skipped checkpoints, and failed attempts. Apply the same rules to panel and runner. Show a lock icon and explanatory tooltip when locked.
- Preview the actual ZIP or directory name and destination before publication, including automatic shortening. Make the original validated metadata available. Keep previews provisional until IDs and destinations exist. Show an informational tooltip for shortened names.
- Keep international letters and digits, preserve existing hyphens, and convert spaces and incompatible punctuation to underscores. Retain underscores, collapse repeated separators, trim edge separators, reject control characters and line breaks, and omit empty suffixes. Example `AGI + Pop-Out` becomes `AGI_Pop-Out`. Truncate without splitting user-perceived characters. Apply consistent validation and privacy protections to manual and automated inputs. Exclude usernames, machine names, absolute paths, raw logs, and save data from shareable metadata. Retain CSV protections.
- Enforce the §110 budget of **240 UTF-16 code units** for each complete absolute generated path. Check native filesystem limits independently. Reserve space before locking folders. Shorten only optional suffixes under §111, preserving full validated metadata. Use compact collision-resistant temporary names. Give an actionable error when fixed components alone cannot fit. Verify portability with the supported tools.

## 06 · Versioned files and historical data

- One JSON string `schema_version` in `"Major.Minor"` form per file type. Parse the two components as integers so 1.10 follows 1.9. Increment minor for compatible additions, major for incompatible changes, and neither for implementation-only fixes. Track product version separately under §118.
- Initial persistent state, session handshake, request, and response schemas are each 1.0. See §71 for the External Control file identifiers. Baseline checkpoints and final exports use capture manifest schema 2.0. Focused captures use schema 2.1 under §96. See §§73–94 for common protocol and CLI structures, outcomes, reasons, and diagnostics, and §95 for example assignments.
- In new records separate short IDs, internal GUIDs, and optional names. New capture metadata includes both identity pairs, local offsets, the UTC anchor, and scenario information. Do not reinterpret old `session_id` or `capture_id` GUIDs as sequential references.
- Read M1 schemas 1.0 and 1.1 using their original numeric `schema_major` and `schema_minor`. Retain GUID-only folders and timestamped UTC folders with their historical validation and reopened data. Label unavailable fields. Do not rewrite old files or require old readers to open schema 2.0.
- Tolerate compatible additive minor versions. Preserve unknown information when updating mutable files or decline unsafe rewrites. Reject unexplained major versions clearly. Protect future state and protocol files from destructive downgrade, automatic replacement, and cleanup.

## 07 · Configuration, readiness, and polling

- External Control is opt-in, disabled by default. Use `[ExternalControl]` with `Enabled = false` in Sounding's existing BepInEx config. Saved changes apply at the next game launch. Preserve the distinction between persistent preferences and the effective state.
- Temporary process flags are `--sounding-external-control` and `--sounding-no-external-control`. A single explicit flag overrides configuration, then the default applies. Both flags together disable the feature and log a warning. Do not persist launch overrides. Use double hyphens and lowercase, hyphenated, namespaced long options for Sounding game arguments on both platforms. No short game aliases. Verify delivery through Steam and Proton.
- Disabled means no control directory creation, handshake, or recurring control polling. Manual use and sequential numbering still work. Activation never auto-arms. The M4 Options tab shows saved and effective settings, including overrides and restart requirements.
- On supported Keel, publish readiness after startup discovery and successful External Control initialization. This is independent of focus, panel visibility, a loaded mission, or previous recording. Do not gate background intake on keyboard input. Preserve the normal report and startup gates. Distinguish readiness to receive commands, availability to arm, and an active recording.
- The initial session snapshot has a fresh GUID, with no sequential ID or session-specific capture destination yet. Use the six identity fields and lifecycle in §68. Publish changes atomically when relevant information changes. A reader establishes freshness on demand under §61. A file alone cannot prove liveness. Retire only the owned handshake on orderly disable, destroy, or quit. On control publication failure, report the problem, preserve manual use where compatible, and follow §55 for session publication recovery.
- Start with a **100 ms** real-time interval. Compare **200 ms** in performance verification and adjust if warranted. Only the installation's External Control owner (§62) polls across Idle, sampling, Frozen, and Writing, including simulation pause and unfocused operation while the game loop runs. Stop and release resources at teardown.
- Keep filesystem operations off timed callbacks using bounded background work. Dispatch recorder operations on the main thread. Avoid repeated empty-poll logging, per-frame writes, and per-sample status updates. Measure actual delay and cost, including marker receipt versus application. Do not assume mean polling delay equals actual latency. Check disabled versus enabled work, same-workload retail pacing, responsiveness, and cleanup on both rigs.

## 08 · Control ownership and failure

- Manual Control and External Control use one recorder with exclusive ownership per capture. Establish ownership during arming and retain it through recording, Tail, Frozen, Writing, and export retry. Return to unowned Idle after release or cancellation. External commands cannot modify a manual recording.
- Read-only inspection, opening or closing views, moving them, and changing display visibility remain available. Suppress conflicting mutation shortcuts. Disable restricted buttons with explanatory tooltips. Show ownership and the optional controller name. A displayed controller name is descriptive only.
- Provide **Take Manual Control** with an explicit warning about interrupting automation, Cancel, and confirmation. After confirmation preserve the session, capture, samples, and existing writer protections. Record the evidence under §117, enable manual controls, and reject further external mutations of that capture. Transfer is one-way for that recording.
- One logical external controller exclusively owns a recording. Multiple observers may read published state and captures. Sounding.Client manages a persistent GUID for the default controller and each named controller under §57. Independent workflows need distinct controller names. If the identity is lost, manual takeover remains possible. This coordinates clients and does not authenticate an actor with filesystem access.
- v1 uses **no inactivity timeout for recording ownership**. Controller silence is compatible with a long test. Continue within the selected mode and normal limits, complete outstanding output where possible, and keep frozen data and ownership until release or confirmed takeover. A restarted controller can recover through validated state and retained identity. Do not assert disconnection based only on silence. Optional controller heartbeat monitoring remains future work. Keep this separate from the existing frame heartbeat and command deadlines.

## 09 · Files, command lifecycle, and replay

- One combined `Control/session.json` contains a coherent snapshot of session identity, start, names, readiness, product version, current recorder and capture state, recorder state revision (§53), owner, controller identity, and protocol progress including `next_sequence` (§54), pending work, and completion information. Publish through same-filesystem rename or atomic replacement on meaningful transitions. This includes allocation, name and destination changes, state transitions, ownership, and request progress. Do not rewrite just because a frame arrived, time advanced, or an empty poll ran. There is no separate `status.json`.
- **One shared `Control/request.json` slot** and **one `Control/Responses/<request_guid>.json` per request**. Clients write a unique sibling temporary file, close it, and rename into the slot without replacing an existing request. A busy client waits within a bounded timeout. No client overwrites or deletes another client's pending request.
- Pin requests and replies to the correct live session GUID, logical controller GUID, request GUID, and session-wide increasing sequence. Include a capture GUID for actions on an existing recording. See §73 for the common request fields. Keep the same request identity, sequence, and payload on an exact retry. Sequence continues across captures. Short IDs and optional names are for people. Validate schema, identities, ownership, ordering, parameters, and recorder state before mutation.
- Register the proposed mutation internally and publish pending progress before executing it. Release the request slot after acceptance under §§52 and 55. On completion, retain the result for replay and atomically publish the matching response. Failure to publish an acknowledgement must preserve the completed result for safe recovery without permanently blocking the slot. A client validates the response, consumes it, and removes its own reply. Keep an earlier client's result available if another controller sends a request before it is read.
- The originating client handles its own temporary files. Sounding handles the shared request after processing, orderly retirement of its session, and bounded stale-file recovery and orphan housekeeping. Only recognized, safe-to-remove protocol files are eligible. Protect partial live writes, unknown or newer formats, captures, and unrelated user files.
- Exact duplicates of the retained mutation replay its result, including Finish after release. A duplicate in progress shares its eventual outcome. For new requests, require the next expected sequence under §54. Reject stale sessions, conflicting reuses, mismatched captures, wrong owners, and wrong-state operations without changing the recording. No delayed execution of a rejected Finish. Older commands must never affect a newer capture.
- Start arms from Idle and acknowledges after initialization. Mark adds one marker to the named recording. Stop freezes and exports, returning the relative published path or an error and staying Frozen. On a Frozen capture, a new Stop or Export can retry a failed export or return an existing final path. Export never stops sampling (§47). Finish requires successful final publication and resolution of unsaved annotations. It releases only the named Frozen capture, acknowledges Idle, and preserves published files. Reject Finish during recording or writing. Discard is the explicit way to abandon an unwanted frozen capture.
- Reject conflicting mutations during a long export without queueing them (§52). Bind each new mutation to the originally observed recorder state revision (§53) even when refreshing its sequence before publication (§54). Follow §55 if progress publication fails and §56 for stale or malformed slot contents.

## 10 · Client tooling and integration roadmap

- Build an official standalone **Sounding CLI** and reusable **Sounding.Client** .NET library in Milestone 2. Include both platform-specific CLI executables in the complete Steam Workshop and GitHub Releases packages under §152. Users can copy either executable out for independent use. Do not offer separate CLI downloads. Ordinary in-game use must not require running the CLI. The planned project names are `Sounding.Client` and `Sounding.Cli` with the `sounding-cli` executable. Publish the protocol and usage documentation. Keep the client independent of game assemblies.
- Support interactive and scripted use of the commands in §14. The library handles path discovery, session pinning, logical controller identity, sequence bookkeeping, atomic publication, waiting, exact retries, validated replies, recovery, and meaningful errors. Provide human-readable and machine-readable output. See §15 for Start options and §§99–100 for shared checkpoint interval and count bounds.
- Exercise the official client in the phase 2.3 runner on Windows and Ubuntu/Proton. Keep user-facing automation available to modders without making them implement the file protocol. Preserve direct scripting as an option. External measurement tools such as PresentMon and MangoHud are complementary.
- The [Sea Power CLI](https://github.com/SEARATS/sp-cli#transport-and-limits) game bridge and [SPT ModProfiler](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md#headless-capture) offer relevant examples. The planned Sounding client uses its own protocol. Sea Power CLI already operates the game and uses a distinct JSON request transport. Avoid duplicating its scenario and game automation responsibilities.
- **Required M3 investigation before M4** includes deciding the interoperability architecture under §163. Evaluate whether and how Sea Power CLI could use Sounding.Client. Cover command discovery, naming, configuration, errors, output, dependencies, installation paths, platform compatibility, maintenance, and a working prototype if feasible. Coordinate with other maintainers only with authorization. Aim for `seapower-cli sounding …` so modders can use a single CLI. Record the feasibility decision before M4. If feasible and coordinated, integrate and qualify before phase 4.3, then revisit whether to retain the bundled CLI or keep it as a development utility. Section 152 governs distribution unless a later decision changes it. Do not promise delivery of an external repository change without coordination.

## 11 · Release scope and deferred features

- **Project scope.** Keep the complexity and maintenance burden appropriate for a free game mod. Exclude digital signatures and authentication from v1 and future plans. Retain the local controller coordination, ownership, and replay rules in §§08–09. Use the checksums in §40 to detect accidental changes or corruption.
- **UI library permission.** Sounding has permission to use and redistribute the compiled `Controls.dll` from [SEARATS/sp-controls](https://github.com/SEARATS/sp-controls). Follow the [UI construction and delivery rules in §161](later-milestones.md#161--keel-as-the-only-required-mod-dependency) and the compatibility policy in §02.
- **Diagnostic scope.** Keep automatic repairs, dependency installation, and comprehensive system diagnostics outside Sounding's scope. Doctor focuses on identifying Sounding setup problems and explaining how to resolve them (§41).
- Add **Options** as a tab of Sounding's UI in M4 before phase 4.3. Task **4.2e** [#120](https://github.com/SEARATS/sp-sounding/issues/120) covers browsing, opening, validating, saving, and resetting the capture folder. Keep state and control paths predictable. Use the effective destination under §112 for manual and automated output, protect established paths and active writes, and verify cross-volume staging and runner discovery. Preserve existing data. Default remains `BepInEx/Sounding/Captures/`.
- Include **Reconcile Capture History** and the External Control setting with saved versus effective status. Qualify settings persistence, compatibility, placement, parent-window transfer, focus, input, performance, and the shared UI refresh budget on both rigs. The tab travels with its parent.
- In 4.2f [#121](https://github.com/SEARATS/sp-sounding/issues/121), expose every Sounding hotkey under Options → Key Bindings in M4 before phase 4.3. See §28 for defaults and the M2 change to Arm.
- **Deferred** configurable naming templates may eventually expose placeholders for session and capture IDs, dates, times, and names. Preserve defaults, path safety, and stable retries. No task commitment for M2.
- **Possible post-v1 enhancement.** Consider persistent management of multiple recording libraries. Keep v1 discovery on demand under §114, with explicit selection of older custom locations.
- **Deferred beyond v1** reusable investigation templates would let users prepare a sequence of named phases and reuse it across recordings. Keep this separate from naming templates. The planned CLI and client library will allow a script to repeat a sequence of Begin, End, and bookmark actions.
- **Deferred beyond v1** configurable raw prehistory and tail durations. Retain the existing ten-second lookback target and two-second tail for v1. Revisit capacity, drops, memory use, and retention guarantees before making these durations configurable.
- **Deferred** opt-in external controller heartbeat monitoring and selectable actions on lost contact. No mandatory heartbeat or automatic intervention in v1.
- **Deferred beyond v1** continuous terminal monitoring via `sounding-cli status --watch`. Keep one-shot snapshot and live queries, JSON output, and the separate Wait command in v1.
- **Deferred beyond v1 for Inspect** arbitrary time ranges, custom statistical queries, interactive terminal exploration, user-defined report templates, and raw measurement table output through the CLI. The exported CSVs support specialized external analysis.
- **Deferred beyond v1 for Recover** browsable command history, bulk recovery, interactive recovery management, and automatic corrective commands.
- **Deferred beyond v1 for Wait** compound AND/OR conditions, measurement thresholds, named bookmark or phase conditions, user-configurable polling intervals, and automatic execution of a follow-up command.
- **Deferred beyond v1 for Validate** bulk library validation, automatic repair and reconstruction, scheduled integrity checks, and HTML validation reports.
- **Future consideration for Help** interactive tutorials, shell autocomplete, and extensive embedded documentation. Keep these outside v1.
- **Deferred beyond v1 for Run** mission-time-based durations for comparing equivalent periods of simulation at different compression settings, duration expressions such as `5m` or `1h30m`, built-in repeated runs, and configurable warm-up periods. Use whole seconds on the monotonic recording clock in v1 (§§44–45).
- **Outside Export's v1 scope** format conversion, selective measurement exports, per-command destination overrides, and bulk exports. Use the effective capture destination and established format under §§35 and 112–113. An emergency alternative destination for an unsaved Frozen capture is a possible future enhancement.
- **CLI output in v1** supports human-readable text and JSON (§51). Keep XML, YAML, and HTML outside the v1 CLI. This leaves the capture package's measurement CSVs unchanged.
- **Pending measurement** an exposed polling interval preference is optional only if evidence justifies it. Start with the internal interval and do not promise a setting.

## 12 · Command deadlines and CLI overrides

| Stage | Approved default | Behavior |
|---|---:|---|
| Waiting for the shared request slot | 5 seconds | Return busy if the slot stays occupied. Leave the other request alone. |
| Expiration of an unaccepted request | 10 seconds | Carry an expiration timestamp. Reject late first execution, including after a game stall. |
| Client waiting for an ordinary response | 30 seconds | Stop waiting at the deadline. Preserve the identity needed for recovery. |
| Client waiting for an export response | 120 seconds | Allow more time for final publication. A slow accepted export continues after the client stops waiting. |

- The CLI accepts `--timeout` in seconds for that invocation's response wait, for example `sounding-cli stop --timeout 180`. This does not persist a preference, extend the request's validity, override slot policy, or limit the duration of a recording.
- Keep admission expiry separate from a client's wait. Expiration prevents first execution of a stale request. Neither expiration nor the client timing out cancels work already accepted, proves failure, or authorizes a second execution. Preserve the original request identity for outcome recovery.
- Waiting for the slot must never turn a Finish attempted during Writing into a deferred release. Verify this alongside late admission, long exports, and the per-invocation override.

## 13 · Automatic retries, lost acknowledgements, and retention

- For transient communication failures, allow at most two additional attempts, after 500 ms and then 1 second, within the original client deadline. This gives three attempts total. Examples include a sharing violation, a temporary reply read error, or a failed acknowledgement publication. Wait for an occupied slot within its own limit. Observe accepted work already in progress without submitting another action.
- Replay only the exact original request, retaining its GUID, controller, session, capture target where applicable, sequence, expiration, and full command contents. Reject late first execution. Allow recovery of an already accepted result after the original admission deadline. Never retry invalid parameters, ownership conflicts, wrong state, a changed session, or an expired unaccepted command automatically.
- Recover Start with the original capture identity, Mark with one marker, Stop or Export with the original publication outcome, and Finish with the original release result. After a confirmed export failure, explicitly submit a new Stop or Export for the owned Frozen capture with a new request identity and sequence to try publishing again. Replaying the original request retrieves the original failure.
- The CLI distinguishes a confirmed failure from an unconfirmed outcome. On uncertainty, identify the operation and target, preserve the pending mutation record under §59, and offer status and **`sounding-cli recover`**. Recover looks for the matching response and uses the dedicated read-only query in §60 when necessary. Exact mutation replay remains available to automatic communication retries under this section. Read-only requests need no persistent recovery record.
- Keep the active mutation record until completion and the last completed mutation and acknowledgement in memory even after its reply file is consumed. The next accepted mutation supersedes that replay entry. Read-only queries, rejected requests, and duplicate observations preserve it (§52). Session teardown ends it. An older matching reply file may still provide its original result. Once neither file nor replay entry is available, reject stale execution and report any unresolved outcome honestly.
- The client removes its validated reply after consumption. Keep abandoned replies for up to 24 hours with a cap of 256 retained replies. Evict the oldest eligible abandoned responses first under capacity pressure. The time window is best effort. Abandoned temporary files become eligible after 1 hour. Protect active work, pending replies, unknown files, newer formats, and unrelated data. Never apply these limits to recordings or checkpoints.
- Run bounded background housekeeping at External Control initialization and every 15 minutes. Include the separate quarantine limits under §56. Keep retry and retention policy internal for v1. The per-invocation response timeout remains configurable.
