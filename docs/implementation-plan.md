# Sounding implementation and build plan

Sounding ships as one optional Keel companion. The four milestones below follow the development specification. Each phase produces a result the next phase can use. The task IDs identify the same work in GitHub Projects and remain stable when issues move across the board. [Implementation board](https://github.com/orgs/SEARATS/projects/3/views/3) · [Development specification](design/performance-analyzer-design.md) · [Architecture overview](design/architecture-overview.md)

## Build order

| Milestone | Phases | Tasks | Exit evidence |
|---|---:|---:|---|
| 1 · Capture a trustworthy retail baseline | 5 | 15 | A reopened retail capture from each rig |
| 2 · Run repeatable captures without opening the panel | 3 | 9 | Two successive captures and an interrupted-run recovery |
| 3 · Find a costly mod and trace its methods | 4 | 12 | A blind hitch investigation and a verified method |
| 4 · Qualify memory investigations and release v1 | 4 | 13 | A qualified release with per-environment evidence |

## Working from a task issue

Check [planned tests by task](verification/planned-tests.md) for edge cases discovered during earlier work and for the phase or milestone that will exercise them end to end.

1. Pick a **Ready** task in **Sounding Implementation**. Check its prerequisite issues, specification sections, and acceptance check. Phase prerequisites apply to every child. Within a phase, independent tasks can proceed as soon as the phase prerequisites are complete.
2. Implement the smallest change that produces the stated result. Open one PR for the task and link the issue. Record the build or commit, the fixture command or rig scenario, the expected result, the observed result, and the capture, trace, or test output a reviewer can use to reproduce it. [Pull request conventions](../AGENTS.md#pull-requests)
3. Move the task to **In review** when its implementation is ready. Record the configuration for each retail result, including unavailable counters and untested configurations. Close a task after its required evidence is reviewed, a phase after its deliverable is verified, and a milestone after its end-to-end exit check passes.

For runtime tasks, exercise the affected performance path as part of the task. Count work in deterministic fixtures and compare matched runs when the change affects game pacing. Carry the baseline, result, and any outstanding retail measurement into the task evidence. Record accepted results in the milestone summary. [Performance regression checks](building.md#test-for-performance-regressions) · [Verification evidence](../AGENTS.md#verification-evidence) · [Milestone 1 verification](verification/milestone-1.md)

The suggested order is numeric. Phases 1.3 and 1.4 can proceed together after 1.2 establishes the capture model. Phases 3.2 and 3.3 share the catalog from 3.1, and the whole-mod batch fixture also needs installed probes. Phases 4.1 and 4.2 can proceed together after milestone 3.

### Discord phase updates

After verifying a phase deliverable, close its phase issue as **Completed**. The [Discord workflow](../.github/workflows/discord-phase-completed.yml) posts a link to the closed issue for each of the 16 phases in this plan. A board status change alone sends no update. The feed starts with new closures after the workflow lands on `main`. Review the feed's scope after phase 4.4.

To enable delivery, create an incoming webhook in the intended Discord channel and save its URL in Sounding's [Actions secrets](https://github.com/SEARATS/Sounding/settings/secrets/actions) as `DISCORD_FEED_WEBHOOK`. If delivery fails because the secret is missing or the webhook was revoked, fix the secret and rerun the failed workflow.

## Milestone 1 · Capture a trustworthy retail baseline

Give a tester a complete path from installing Sounding to reopening a real mission event. Windows is the reference environment. The Ubuntu/Proton rig exercises the same packaged DLL from the first phase.

### 1.1 · Build and load the optional plugin

Start here. The same Workshop DLL loads through Keel on both rigs and the offline tests run without the game.

- **1.1a · Build the plugin, test assembly, and Workshop package.** Create one .NET Standard 2.1 BepInEx plugin that references the installed game and loader assemblies. A clean checkout with those references builds one packaged DLL. The test assembly can inspect the staged package offline. *Verify with offline fixtures.* [Task 1.1a](https://github.com/SEARATS/Sounding/issues/4) · [Build and package commands](building.md)
- **1.1b · Integrate Keel startup and teardown.** Initialize controls in `Awake`, defer discovery until startup completes, yield input to Keel’s report, and exercise manual arming on an older Keel version. Verify repeated cleanup and the absence of Sounding hooks when the plugin is omitted. *Verify on a retail rig.* *After 1.1a.* [Lifecycle check](building.md#check-keel-startup-and-teardown)
- **1.1c · Smoke-test the same package on Windows and Proton.** Check idle work counts and reuse of the legacy Keel lookup offline. Load the packaged DLL through Keel on both rigs. Record its hash, game hash, loader versions, host OS, player architecture, and compatibility layer. Check that both installs load the same binary. *Verify offline and on both retail rigs.* *After 1.1b.* [Smoke-test procedure](building.md#smoke-test-one-package-on-both-rigs)

[Runtime and integration boundaries](design/performance-analyzer-design.md#runtime-and-integration-boundaries) · [Keel interoperability](design/performance-analyzer-design.md#keel-interoperability) · [Windows and Linux through Proton](design/performance-analyzer-design.md#windows-and-linux-through-proton)

### 1.2 · Build the capture controller and bounded history

After 1.1. A fake-clock run exercises every controller transition and capacity limit, including failure and retry.

- **1.2a · Define capture identities and the clock.** Represent sessions, captures, generations, segments, and monotonic timestamps as plain .NET data. Replay a synthetic timeline without Unity and verify the exported time base against the session origin. *Verify with offline fixtures.* [Task 1.2a](https://github.com/SEARATS/Sounding/issues/8) · [Timeline fixture](building.md#replay-the-capture-timeline)
- **1.2b · Implement frame, memory, and trend retention.** Drive the 4,096-frame ring, 7,200 one-second memory samples, and 120 trend buckets past capacity. Exercise the 50 ms default hitch trigger, ten-second prehistory, and two-second tail. Distinguish overwritten history, capacity drops, and short prehistory. *Verify with offline fixtures.* *After 1.2a.* [Task 1.2b](https://github.com/SEARATS/Sounding/issues/9) · [Retention fixture](building.md#replay-bounded-history)
- **1.2c · Implement freeze, stop, cancel, finish, and discard.** Count provider calls through the tail and after immediate stop, cancel, or partial-arm failure. Continue driving the clock in Frozen and Idle and require zero additional samples. Closing review and retrying an export preserve the frozen generation. Finish and Discard release it only in Frozen, after the writer returns its reference. Re-arm and verify one sampling registration for the new generation. *Verify with offline fixtures.* *After 1.2b.* [Task 1.2c](https://github.com/SEARATS/Sounding/issues/10) · [Capture control fixture](building.md#replay-capture-controls)

[Capture controls and failure behavior](design/performance-analyzer-design.md#capture-controls-and-failure-behavior) · [Capture budgets and hot-path requirements](design/performance-analyzer-design.md#capture-budgets-and-hot-path-requirements) · [Frozen capture lifetime](design/performance-analyzer-design.md#frozen-capture-lifetime)

### 1.3 · Attach frame, mission, and memory providers

After 1.2. Both rigs retain frame timing when an optional provider fails. The capture identifies each measurement’s source, units, and availability.

- **1.3a · Qualify both frame-boundary sources.** Install the player-loop heartbeat and add Mark, Stop, and Discard shortcuts. Preserve the 50 ms trigger, two-second tail, and frozen writer protection. Inject work before and after the plugin’s `Update`, then replace the active loop. Require one advancing sequence, a marked gap, a labeled fallback, and preservation of other mods’ nodes. On each source, verify that heartbeat counts stop after cleanup and advance once per frame after a same-process re-arm. *Verify offline and on a retail rig.* [Task 1.3a](https://github.com/SEARATS/Sounding/issues/12) · [Controls and heartbeat](building.md#check-the-frame-heartbeat-and-controls)
- **1.3b · Bind the mission clock by scripts hash.** Verify pause, 1×, acceleration, scene changes, and clock resets. Compare requested speed with achieved mission time per real second across uninterrupted play. An unknown hash retains generic timing and manual markers. *Verify on a retail rig.* [Task 1.3b](https://github.com/SEARATS/Sounding/issues/13) · [Clock checks](building.md#check-the-mission-clock)
- **1.3c · Qualify counters by source, units, and availability.** Check Unity timing, rendering, and memory counters, Windows private bytes and working set, and any independently verified Proton process metric. Preserve valid zeros, record missing reasons, and keep unaligned GPU timings on a separate series. *Verify on a retail rig.* [Task 1.3c](https://github.com/SEARATS/Sounding/issues/14) · [Counter checks](building.md#check-counter-availability)

[Frames and simulation](design/performance-analyzer-design.md#frames-and-simulation) · [Memory trends and leak investigation](design/performance-analyzer-design.md#memory-trends-and-leak-investigation) · [Windows and Linux through Proton](design/performance-analyzer-design.md#windows-and-linux-through-proton)

### 1.4 · Export and reopen a capture

After 1.2. An offline reader reproduces the sealed baseline capture and can recover from a failed export.

- **1.4a · Reduce frames into reproducible statistics.** Use a fake clock to verify counts, nearest-rank percentiles, hitch counts, segment boundaries, and memory checkpoints. Live and frozen consumers must return the same results for the same input. *Verify with offline fixtures.* [Task 1.4a](https://github.com/SEARATS/Sounding/issues/16) · [Statistics fixture](building.md#reduce-a-recording)
- **1.4b · Publish the versioned JSON and CSV capture.** Write the manifest and baseline records in a sibling partial directory, close the streams, and rename on the same volume. Verify invariant formatting, quoted text, CSV formula neutralization, and omission of usernames, absolute paths, and raw logs. *Verify with offline fixtures.* *After 1.4a.* [Task 1.4b](https://github.com/SEARATS/Sounding/issues/17) · [Writer fixture](building.md#publish-a-baseline-capture)
- **1.4c · Reopen a capture offline and recover a failed export.** Test additive fields, incompatible major versions, partial directories, denied writes, overlapping exports, and retry. Compare the reopened capture ID, selected frame, markers, and values with the frozen recording. Preserve previous exports. *Verify with offline fixtures.* *After 1.4b.* [Task 1.4c](https://github.com/SEARATS/Sounding/issues/18) · [Reopen and recovery fixture](building.md#reopen-a-capture-offline)

[Frames and simulation](design/performance-analyzer-design.md#frames-and-simulation) · [Capture format and external tools](design/performance-analyzer-design.md#capture-format-and-external-tools) · [Frozen capture lifetime](design/performance-analyzer-design.md#frozen-capture-lifetime)

### 1.5 · Deliver the initial views and qualify the baseline

After 1.3, 1.4. The baseline mission, reopened capture, and window checks pass on the recorded configurations.

- **1.5a · Build the overlay, recording indicator, controls, and frozen review.** Compute FPS from valid intervals in the current segment and preserve spikes between refreshes. Exercise the shared four-updates-per-second content budget. Verify that hiding a window preserves the capture and reopening review restores the frozen selection. *Verify offline and on a retail rig.* [Task 1.5a](https://github.com/SEARATS/Sounding/issues/20) · [Initial offline checks](building.md#check-the-capture-view-model)
- **1.5b · Qualify placement and input for every initial window.** Test native placement, Alternative Game Interface, Pop-Out, and both mods together. Check click-through, drag ownership, reset, layout recall, resolution and scale changes, monitor loss, and recovery of selection and controls. *Verify on a retail rig.* *After 1.5a.*
- **1.5c · Run the baseline acceptance scenario on both rigs.** Warm a mission, mark speed changes, return to the menu, and reopen the export. Establish matched absent and installed-idle pacing traces, then measure global capture with the overlay hidden and visible. Use PresentMon on Windows and a qualified per-frame source on Proton. Check pacing under a frame cap. Verify FPS and graph statistics when readings are missing, arrive late, or cross a segment boundary. Keep **Bottleneck   Not implemented** until [4.2d](https://github.com/SEARATS/Sounding/issues/87). *Verify on both retail rigs.* *After 1.5a.* [Task 1.5c](https://github.com/SEARATS/Sounding/issues/22) · [Baseline procedure](building.md#qualify-the-retail-baseline)

[Compact live overlay](design/performance-analyzer-design.md#compact-live-overlay) · [Window placement and UI mod compatibility](design/performance-analyzer-design.md#window-placement-and-ui-mod-compatibility) · [Comparison and acceptance](design/performance-analyzer-design.md#comparison-and-acceptance)

**Milestone exit.** A tester can capture, freeze, inspect, export, and reopen the same mission event. Attach both frame-boundary traces, the unknown-game-hash result, the initial window matrix, and the capabilities observed on each rig.

## Milestone 2 · Run repeatable captures without opening the panel

Give the runner a repeatable way to exercise later features. Test two independent captures in one process, including a lost acknowledgement and a failed write.

### 2.1 · Implement the local control protocol

After M1. The runner obtains a fresh session, drives the controller, and can replay a request safely.

- **2.1a · Establish the control directory and session handshake.** Resolve paths from the active BepInEx installation, publish a fresh session ID, and verify exact casing and relative output paths. Exercise a custom Steam library on Proton. *Verify offline and on a retail rig.*
- **2.1b · Route start, mark, stop, and finish through the shared controller.** Acknowledge start after arming, stop after final publication or failure, and finish after the named capture returns to Idle. Exercise the same transitions from the panel and runner. *Verify offline and on a retail rig.* *After 2.1a.*
- **2.1c · Make command replay and rejection deterministic.** Exercise exact and in-flight duplicates, conflicting or stale sequence numbers, stale sessions, wrong capture IDs, and wrong-state commands. Test finish during recording and final writing. A rejected finish must never release a later capture. *Verify with offline fixtures.* *After 2.1b.*

[Headless capture and periodic exports](design/performance-analyzer-design.md#headless-capture-and-periodic-exports) · [Capture controls and failure behavior](design/performance-analyzer-design.md#capture-controls-and-failure-behavior)

### 2.2 · Record continuously and publish checkpoints

After 2.1. A busy or interrupted writer preserves sampling, previous checkpoints, and the final capture.

- **2.2a · Add continuous hitch capture.** Verify that a hitch emits a marker while sampling continues. Preserve the frame-boundary source and coverage in effect at the event, including an unexplained hitch with no measured contributors. *Verify offline and on a retail rig.*
- **2.2b · Publish bounded periodic summaries.** Seal a summary while recording continues, count skipped checkpoints when the writer is busy, enforce the checkpoint limit, and preserve completed files. Exercise segment changes at a checkpoint boundary. *Verify offline and on a retail rig.* *After 2.2a.*
- **2.2c · Recover the last completed checkpoint.** Interrupt a write, reopen the latest completed checkpoint, and identify the missing tail. Retry final export and confirm that the captured data and previous output survive the failure. *Verify offline and on a retail rig.* *After 2.2b.*

[Headless capture and periodic exports](design/performance-analyzer-design.md#headless-capture-and-periodic-exports) · [Capture format and external tools](design/performance-analyzer-design.md#capture-format-and-external-tools)

### 2.3 · Prove unattended operation

After 2.2. Two captures finish independently and the interrupted-run case passes on both rigs.

- **2.3a · Build the repeatable runner scenario.** With the panel closed, wait for readiness, mark the workload, stop, verify the returned path, finish, and start a second capture. Exercise command intake with the game unfocused and verify the second capture samples once per active frame. Keep the request sequence increasing across both captures. *Verify on a retail rig.*
- **2.3b · Exercise command and writer failures.** Lose a finish acknowledgement, replay it, delay a checkpoint, deny a final write, and send an old capture’s finish while the next capture is active. Verify IDs, histories, published files, and counted skips at each step. *Verify offline and on a retail rig.* *After 2.3a.*
- **2.3c · Run the full protocol on Windows and Proton.** Produce two independently readable captures from one process on each rig. Recover the last checkpoint of a separate interrupted run and verify that the restarted process rejects the previous session’s requests. *Verify on a retail rig.* *After 2.3b.*

[Headless capture and periodic exports](design/performance-analyzer-design.md#headless-capture-and-periodic-exports) · [Comparison and acceptance](design/performance-analyzer-design.md#comparison-and-acceptance)

**Milestone exit.** The runner finishes in Idle, both captures reopen independently, and an interrupted run retains its latest completed checkpoint. Replayed or stale commands leave a newer capture intact.

## Milestone 3 · Find a costly mod and trace its methods

Start with a hitch and no known suspect. Use a broad pass to identify a candidate, show the measured coverage, and let a tester select that mod for a fresh run.

### 3.1 · Discover methods and establish ownership

After M2. The catalog identifies known owners, explains uncertain ownership, and preserves the revision in effect for each span.

- **3.1a · Build the mod and method catalog.** Discover BepInEx and Anchor Chain entries, Unity callbacks, Harmony patch bodies, and eligible state-machine steps. Deduplicate bodies by effective module MVID and metadata token. Retain their signatures and possible targets. *Verify offline and on a retail rig.*
- **3.1b · Resolve ownership from public loader evidence.** Exercise dual entries, multiple plugins in one DLL, shared helpers, and prepared images. Preserve candidate or unknown owners and identify the source of startup timing. Record any fixture-proven need for the optional Keel diagnostics proposal. *Verify offline and on a retail rig.* *After 3.1a.*
- **3.1c · Version catalog and coverage changes.** Rescan after a late registration. Use synthetic spans to verify that live reduction, frozen review data, and reopened files resolve earlier records against their original revision. Repeat with real probes in phase 3.4. *Verify offline and on a retail rig.* *After 3.1b.*

[Timing mod code and assigning ownership](design/performance-analyzer-design.md#timing-mod-code-and-assigning-ownership) · [Keel interoperability](design/performance-analyzer-design.md#keel-interoperability)

### 3.2 · Time invocations and account for measured work

After 3.1. Fixture spans preserve game behavior and thread accounting across faults, capacity limits, and re-arm.

- **3.2a · Install and retire calibrated probes.** Use Sounding-owned Harmony hooks and measure the empty-call timing floor. Verify original results, exception identity, skipped originals, patch ordering, and cleanup before, during, and after capture. Re-arm and check for duplicate hooks. *Verify offline and on a retail rig.*
- **3.2b · Compute per-thread inclusive and observed self time.** Test nesting, recursion, exceptions, cross-frame calls, and concurrent workers. An 8 ms parent with a 3 ms measured child must report 5 ms observed self time. Clip spans to the displayed interval and count calls by entry. *Verify with offline fixtures.*
- **3.2c · Enforce detail limits and isolate late exits.** Exercise the 16 MiB pool, 32 thread slots, 64 stack levels, drops, and truncated calls. Deliver a late exit while frozen and a second after re-arm with a reused slot. Require unchanged frozen output and intact new-generation counts, timings, and stacks. *Verify offline and on a retail rig.* *After 3.2a, 3.2b.*

[Timing mod code and assigning ownership](design/performance-analyzer-design.md#timing-mod-code-and-assigning-ownership) · [Capture budgets and hot-path requirements](design/performance-analyzer-design.md#capture-budgets-and-hot-path-requirements) · [Probe and recorder cleanup](design/performance-analyzer-design.md#probe-and-recorder-cleanup)

### 3.3 · Select useful probes within the 256-method budget

After 3.1. The same input produces the same broad pass, focused selection, and full-mod batches with recorded coverage.

- **3.3a · Implement deterministic broad discovery.** Select one eligible method per mod in stable rounds. Keep uninstrumented mods visible and distinguish budget exclusions, failed installs, and successful installs with zero observed calls. *Verify with offline fixtures.*
- **3.3b · Save and validate a focused next-run preset.** Persist the mod GUID, module identity, and method keys. Show selection differences after a binary change and record the actual subset in each capture manifest. *Verify offline and on a retail rig.* *After 3.3a.*
- **3.3c · Implement reproducible whole-mod batches.** For 300 eligible fixture methods and a 256-probe budget, require disjoint batches of exactly 256 and 44. Repeat selection, compare order and membership, verify each manifest, and keep frame totals independent between runs. *Verify offline and on a retail rig.* *After 3.3b, 3.2a.*

[Finding a suspect within the 256-probe budget](design/performance-analyzer-design.md#finding-a-suspect-within-the-256-probe-budget) · [Comparison and acceptance](design/performance-analyzer-design.md#comparison-and-acceptance)

### 3.4 · Deliver ranking, drill-down, and hitch attribution

After 3.2, 3.3. A tester locates the fixture method from a blind first pass and recovers its evidence from the fresh capture.

- **3.4a · Build the mod ranking and method drill-down.** Rank measured main-thread self time per complete covered frame, including zero-call frames. Show calls, worst cost, and eligible, instrumented, and observed counts. Preserve independent worker lanes and shared or unresolved owners. *Verify offline and on a retail rig.*
- **3.4b · Explain a selected hitch.** Show measured contributors and each contributor’s costliest method alongside the frame boundary and unexplained interval. Withhold affected self-time rankings when events are missing. Check events on both heartbeat paths. *Verify offline and on a retail rig.* *After 3.4a.*
- **3.4c · Run the blind-suspect fixture end to end.** Find the expensive callback without a prior suspect, select its mod, restart, and identify the method in a fresh hitch capture. Include shared ownership, duplicate registration, failed and never-called probes, a transpiler, and a yielding coroutine. Compare the result with the reopened capture. *Verify on a retail rig.* *After 3.4b.*

[Timing mod code and assigning ownership](design/performance-analyzer-design.md#timing-mod-code-and-assigning-ownership) · [Finding a suspect within the 256-probe budget](design/performance-analyzer-design.md#finding-a-suspect-within-the-256-probe-budget) · [Comparison and acceptance](design/performance-analyzer-design.md#comparison-and-acceptance)

**Milestone exit.** A tester identifies the intentionally expensive callback without knowing its name in advance. The reopened export agrees with live and frozen views on ownership, timing, coverage, and uncertainty. Document gaps that remain when optional Keel diagnostics are unavailable.

## Milestone 4 · Qualify memory investigations and release v1

Qualify the investigations a tester will perform, measure Sounding’s overhead, and publish support for the configurations exercised with the release build.

### 4.1 · Qualify memory and callback-growth investigations

After M3. Comparable checkpoints distinguish the three fixtures, and callback warnings pass positive, negative, and recovery cases.

- **4.1a · Build repeatable post-unload checkpoints.** Warm the menu and mission, run five load/unload cycles, and sample after the same settling interval. Report process, managed, and Unity memory domains separately and record natural collections. *Verify on a retail rig.*
- **4.1b · Implement sustained callback-growth detection.** Evaluate four comparable 30-second windows with rising rates and a net gain of at least one call per frame or step. Normalize Update and LateUpdate by complete frames and FixedUpdate by verified physics steps. Reset after a gap or a phase, speed, or coverage change. *Verify with offline fixtures.*
- **4.1c · Prove positive, negative, and recovery cases.** Compare transient allocation, a bounded pool, and deliberately retained objects. Exercise genuine growth, a fixed population under changing physics speed, a brief spike, and return to baseline. Verify that the live flag clears while the historical marker survives export. *Verify offline and on a retail rig.* *After 4.1a, 4.1b.*

[Memory trends and leak investigation](design/performance-analyzer-design.md#memory-trends-and-leak-investigation) · [Sustained growth in component callbacks](design/performance-analyzer-design.md#sustained-growth-in-component-callbacks) · [Comparison and acceptance](design/performance-analyzer-design.md#comparison-and-acceptance)

### 4.2 · Compare matched runs and explain differences

After M3. The comparison view reports differences and uncertainty consistently when reopening either platform’s files.

- **4.2a · Check capture comparability.** Surface game hash, environment, scenario, graphics settings, requested speed, and coverage differences. Compare deltas only for compatible metric definitions and scopes. Treat missing platform fields in older captures as unknown. *Verify with offline fixtures.*
- **4.2b · Produce per-run regression statistics.** Use fresh, warmed processes and alternate matched runs. Report p95, p99, hitches, checkpoint deltas, and absolute and percentage changes. Leave zero-baseline percentages blank and flag changes within the spread of at least three paired runs. *Verify offline and on a retail rig.* *After 4.2a.*
- **4.2c · Deliver side-by-side review and a shareable summary.** Match exact keys within identical binaries and label unique GUID/signature matches across versions. Open Windows and Proton files in either reader and verify that incompatible counters are excluded from deltas. *Verify offline and on a retail rig.* *After 4.2b.*
- **4.2d · Implement and qualify live bottleneck diagnosis.** Validate sustained main-thread, render-thread, and GPU limits against known workloads for each supported counter set. Separate active work from waits. Show **Undetermined** for ties, pacing waits, missing evidence, and unaligned timing. Clear stale results on expiry and segment changes. *Verify offline and on both retail rigs.* *After 4.2a.* [Task 4.2d](https://github.com/SEARATS/Sounding/issues/87) · [Compact live overlay](design/performance-analyzer-design.md#compact-live-overlay)

[Comparison and acceptance](design/performance-analyzer-design.md#comparison-and-acceptance) · [Capture format and external tools](design/performance-analyzer-design.md#capture-format-and-external-tools)

### 4.3 · Qualify overhead, accuracy, and every v1 view

After 4.1, 4.2. The acceptance matrix links every release claim to a result on its claimed build and environment.

- **4.3a · Measure profiler overhead on each environment.** Alternate fresh, warmed, uncapped, CPU-limited runs with Sounding absent, idle, armed globally, and recording detail. Take 120-second per-frame traces. Test median paired p95 increases of at most 0.5 ms global and 1.0 ms for 32 methods at 1,000 total calls/frame. Report p99, actual calls, empty-probe cost, and overlay-visible versus hidden results. *Verify on a retail rig.*
- **4.3b · Complete the retail UI and platform matrix.** Repeat placement, focus, monitor transfer, fallback, and refresh-budget checks for every shipped view and claimed UI-mod combination. Record the desktop session, renderer, backend, GPU, driver, and VM GPU sharing where applicable. *Verify on a retail rig.*
- **4.3c · Close the specification’s acceptance matrix.** Map each acceptance row to a fixture result, capture, trace, or tester observation for the relevant build and environment. Record unresolved and unmeasured combinations, rerun affected checks after fixes, and limit release claims to verified configurations. *Verify offline and on a retail rig.* *After 4.3a, 4.3b.*

[Comparison and acceptance](design/performance-analyzer-design.md#comparison-and-acceptance) · [Window placement and UI mod compatibility](design/performance-analyzer-design.md#window-placement-and-ui-mod-compatibility) · [Capture budgets and hot-path requirements](design/performance-analyzer-design.md#capture-budgets-and-hot-path-requirements)

### 4.4 · Package, verify, and release v1

After 4.3. The release owner verifies the tagged package and publishes matching GitHub and Workshop artifacts.

- **4.4a · Prepare the release candidate and support matrix.** Document supported game hashes, loader and UI-mod versions, per-view placement, available counters, measured overhead, and known gaps. Identify the release candidate and link its qualification evidence. *Verify in release review.*
- **4.4b · Verify the tagged package.** Build from the release tag, run the compatibility and release checks, and install the exact artifact on each claimed configuration. Verify the Workshop dependency on Keel and record the packaged checksums. *Verify on a retail rig.* *After 4.4a.*
- **4.4c · Publish the approved v1 release.** The release owner publishes matching Workshop and GitHub artifacts, then records the tag, links, checksums, and qualification evidence. Follow the SEARATS release procedure referenced by the development specification. *Verify in release review.* *After 4.4b.*

[Comparison and acceptance](design/performance-analyzer-design.md#comparison-and-acceptance) · [Performance analyzer development roadmap](design/performance-analyzer-design.md#performance-analyzer-development-roadmap) · [SEARATS release procedure](https://github.com/SEARATS/RatsSeaPowerKeel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/community/releases.md)

**Milestone exit.** The release owner can trace each support claim to the exact build, configuration, and test evidence. Publish Windows and Proton results independently and identify any gaps in counters or window features.

## After v1

Author scopes and resource gauges, targeted base-game method presets, and additional providers or runtimes are candidates for later work. Requalify affected integrations after game, loader, runtime, graphics, or desktop changes. [Development after v1](design/performance-analyzer-design.md#development-after-v1)
