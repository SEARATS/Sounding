# Sea Power: Sounding development specification

**Proposed Keel companion · Windows and Linux through Steam Proton · December 2026**

This is the **planned v1 specification**. See the [M1](../verification/milestone-1.md) and [M2](../verification/milestone-2.md) verification records for available functionality and the [numbered contracts](README.md) for detailed acceptance criteria. The development build includes External Control for controlled tests and [CLI recording controls, inspection, waits, and request recovery](../building.md#build-and-test-the-standalone-cli). The [combined development package](../guides/user-guide.md#run-the-packaged-tools) supports [timed Run](../guides/integrators.md#one-timed-recording). Method timing remains planned. Numeric budgets require measured evidence. [Architecture overview](architecture-overview.md)

## What the first release delivers

| Investigation | What the modder can do | Result |
|---|---|---|
| Live frame performance | Place an optional compact overlay beside the tactical display and watch it while playing. | Live FPS, scrolling frame-time graphs, and a likely bottleneck when timing counters can distinguish one. |
| Frame hitch | Freeze the surrounding frames and drill down by thread, plugin, and method. | Frame time, calls, elapsed time, and coverage gaps. |
| Slow simulation | Compare requested speed, achieved speed, and frame pacing through pause, load, and resume. | Identify a simulation shortfall even when rendering stays smooth. |
| Expensive plugin | Rank measured mods, inspect coverage, and select a whole mod for a repeat run. | Startup cost, calls per frame, inclusive and observed self time, worst call. |
| Growing memory | Compare equivalent load/unload checkpoints and look for steadily increasing component calls. | Growth by memory domain, collection activity, and named methods worth investigating. |
| Regression | Compare captures of the same workload and display configuration differences. | Per-run percentiles, hitch counts, memory changes, and shareable evidence. |
| Unattended VM run | Record, export, and finish successive captures in one game process with the panel closed. Optionally publish cumulative checkpoints. | A distinct capture ID, checkpoints, and final output for each recording. |

Milestones 1–4 deliver these workflows. Author scopes and resource gauges follow. Use dedicated tools for engine call trees, GPU-pass analysis, and heap reference graphs. [Release milestones](#performance-analyzer-development-roadmap)

## Runtime and integration boundaries

The inspected Windows x64 player uses Unity `6000.0.85f2`, a non-development build with Mono/Boehm, BepInEx `5.4.23.2`, and HarmonyX `2.9.0`. Its `Seapower-Scripts.dll` matches Keel's `0.9.3-261116` snapshot (SHA-256 prefix `5e9d1a19fb48`). Key game adapters by scripts SHA-256 and engine capabilities by Unity version and renderer. [Game method history](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/method-history.md)

Ship [one complete mod](client-tasks.md) with one BepInEx plugin and both standalone CLIs. Require Keel 0.9.0 or newer as the only required mod. Baseline profiling must work with existing BepInEx and Anchor Chain mods without changes to their code. An installation that omits Sounding incurs no profiler hooks or sampling cost. The initial scaffold has a .NET Standard 2.1 project containing one `BaseUnityPlugin`, a separate offline test assembly, and a package target. The plugin project references the installed game, Unity, BepInEx, and HarmonyX assemblies. Keel handles dependency order, duplicates, and the globe startup gate. Sounding checks the loaded Keel version and required public APIs on the first `LateUpdate` after enable, initializes controls, and defers discovery until startup completes and the report closes. [Sounding build guide](../building.md) · [Keel mod packaging](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/for-mod-authors.md)

### Windows and Linux through Proton

Target the same Windows x64 retail player, managed Sounding DLL, Workshop item, and capture format on both systems. Windows is the reference environment. Linux through Steam Proton is a v1 qualification target, with support reported per tested configuration. The Linux setup uses Windows x64 BepInEx and Keel inside the game process. The Test Rig documents the loader setup for an Ubuntu guest and for existing native or Flatpak Steam installations. Sounding starts after the loader and uses the existing installation. A future native Linux player would require separate bindings and qualification. [Sea Power system requirements](https://store.steampowered.com/app/1286220/) · [Valve Proton](https://github.com/ValveSoftware/Proton) · [Test Rig Linux setup](https://github.com/SEARATS/sp-testrig/blob/main/docs/linux.md)

Keep frame accounting, managed probes, mission-clock bindings, UI commands, and export logic shared. At startup, record the **host OS**, **player OS/architecture**, and **compatibility layer and version** separately. The player can report Windows under Proton. Use available runtime evidence or identified rig metadata for the host and layer, label the source, and leave uncertain fields unknown. Record the Unity graphics API separately from a known translation backend such as DXVK. Select optional providers by probing their counters, units, and behavior on the active configuration. An OS label or a successful API call alone cannot establish what a counter measures.

## Keel interoperability

**Milestone 1.** Sounding reads `Keel.GetUiState()` on the main thread after Keel processes its report input. It defers the startup registration check and arm shortcut during startup or while Keel's report owns input. The baseline supports legacy first-arm discovery. [#90](https://github.com/SEARATS/sp-sounding/issues/90) removes this path. The registration check counts BepInEx entries. [3.1a](../building.md#check-the-method-catalog) adds startup discovery. 3.1b resolves code ownership from public evidence. Keel's `GetReport()` returns human-readable startup results, `IsRunning(guid)` checks a known entry, and `SourceOf(assembly)` identifies a published file behind a compat-pack image when available. The runner accumulates preparation and startup wall time in `StartMs`, including loader work. This covers plugins started before the companion. [Lifecycle fixture](../building.md#check-keel-startup-and-teardown) · [Public API](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/src/SeaPowerKeel/Keel.cs) · [Runner](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/src/SeaPowerKeel/Running/Runner.cs)

**Current limits.** In Keel 0.9.0, the public running query cannot distinguish a registered plugin outside Keel from an inactive declaration. A positive answer cannot select between two images declaring the same GUID. Sounding keeps instance evidence separately and retains only the published filename from a successful source lookup. A missing response leaves the source unknown. The public API has no structured per-entry duration. Sounding leaves startup milliseconds null and never parses the report. Loader wall time includes preparation and cannot stand in for measured method time.

**Proposed contract.** Prototype against public APIs, assembly metadata, and `Chainloader.PluginInfos`. That registry covers BepInEx entries. Complete Anchor Chain and prepared-image attribution warrants an optional main-thread `Keel.GetDiagnosticsSnapshotV1()` returning detached JSON. Discover the method once by capability. The sole dependency points from analyzer to Keel.

| Snapshot fields | Meaning |
|---|---|
| Schema, loader version, game build/hash, complete flag, revision | One consistent loader view at a point in the process. |
| GUID, name, version, entry kind/type, state, loaded module version ID (MVID) | A module can contain several plugins. Held or skipped entries carry inventory only. |
| Published hash, effective image hash, compat-pack ID | Distinguish the distributed file from the code timed. Omit unknown hashes and absolute paths. |
| `startup_ms` | Loader preparation plus startup. Null when unavailable. |

Snapshot after startup, on rescan, and at a known mod-list change. A new revision starts a catalog segment. Assembly-load callbacks only set a dirty flag. A patch can arrive without an assembly load, so record the last scan time. An absent or incompatible contract falls back to BepInEx entries and partial ownership. Keep report text for people and use only public APIs for data. [Plugin model](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/src/SeaPowerKeel/Model.cs)

For v1, check the loaded Keel version and public startup and input APIs before any in-game activation, including direct loading and Manual Control. [Compatibility and version acceptance](recording-tasks.md#120--versioning-requirements-for-the-keel-prerequisite) Reserve Keel's `BeginActivity` for rare operations. Its crash journal flushes and rate-limits entries. [Keel diagnostic scopes](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/for-mod-authors.md#errors)

## Capture controls and failure behavior

**Milestone 1** provides [shortcuts](../building.md#check-the-frame-heartbeat-and-controls), [panel controls, and frozen review](../building.md#check-the-in-game-views). In the current development build, Arm works only in Idle. Cancel and Discard require confirmation. Add [configurable defaults](controls.md#28--configurable-key-bindings-before-v1) before 4.3.

Give the panel a configurable shortcut distinct from Keel's Ctrl+Shift+K. **Arm** starts global metrics. The discovery and focused presets add selected probes after calibration. **Mark** adds a bookmark. **Freeze** retains history and a short tail. **Review** exposes the frame table, thread lanes, plugin/method tree, and memory checkpoints. Closing the UI leaves capture active. Show the indicator at the start of every recording. Its **X** hides it only for that recording. **Show indicator** in the panel restores it immediately. Record panel and overlay visibility changes.

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Armed: Arm or Start succeeds
    Armed --> Armed: Checkpoint or continuous hitch
    Armed --> Tail: Freeze or automatic trigger
    Armed --> Closing: Immediate stop or timed cutoff
    Tail --> Closing: Tail elapsed or immediate stop
    Armed --> Idle: Confirmed Cancel after cleanup
    Tail --> Idle: Confirmed Cancel before deadline after cleanup
    Closing --> Frozen: Sampling and resources retired
    Frozen --> Writing: Publish final capture
    Writing --> Frozen: Published or retryable failure
    Frozen --> Idle: Eligible Finish or confirmed Discard
```

### Probe and recorder cleanup

Keep capture-scoped probes, the frame heartbeat, counter recorders, and sampling subscriptions active through **Armed** and **Tail**. Manual freeze and freeze-on-hitch continue sampling to the end of the tail. **Stop** sets the cutoff immediately, including during the tail. At the cutoff, close the generation to new entries, stop sampling, and drain in-flight invocations within a bounded wait. Mark unfinished spans as truncated and seal the data. Ignore exits for a sealed or retired generation. A delayed exit must validate its generation before touching a stack slot, record, or counter that might have been reused.

At the main-thread safe point completing the freeze, remove Sounding’s capture-owned Harmony patches and player-loop node, disable fallback sampling, dispose of the capture’s counter recorders, and detach its sampling handlers. Complete cleanup before reporting **Frozen**. If the capture is canceled or arming aborts partway through initialization, retire the generation and clean up everything it acquired before returning to **Idle**. Another mod’s patches and loop nodes must survive. A later arm acquires fresh capture resources exactly once.

Session-level controls, window handling, and command polling stay available for review and re-arm. On plugin unload, close command intake, run any outstanding capture cleanup idempotently, unsubscribe the remaining session handlers, and release storage once outstanding users, including the writer, have relinquished it.

If provider detachment throws, retain the failed registrations for retry. A pending Stop or elapsed tail keeps its sealed history so successful cleanup can publish the original capture. Cancel, failed setup, and unload abandon publication and release the controller’s history references even while detachment is pending. A retired callback must stop sampling and relinquish its reference to the session.

### Frozen capture lifetime

| Action on a frozen capture | Required result |
|---|---|
| Open, close, or reopen Review | Keep the same capture ID, frames, spans, and catalog available in memory. |
| Export or publish after an external Stop | Enter **Writing**. Return to **Frozen** with the validated path or a retryable error. Reuse a matching publication. |
| Finish | Require successful final publication and resolved edits. Release only the named capture. Return to unowned Idle. |
| Discard | Require deliberate confirmation. Release even unpublished frozen data and unsaved edits. Preserve published files. |

Reject release while a final writer borrows the sealed data. Keep the original owner, destination, and in-memory data after failure. Resolve edits manually before external release. [Release rules](controls.md#25--recording-command-5-of-7--finish) · [Rig commands and checkpoints](#headless-capture-and-periodic-exports)

### Capture budgets and hot-path requirements

| Resource or policy | Proposed v1 limit or default |
|---|---|
| Raw frame history | Retain 10 seconds before a trigger and a 2-second tail, up to 4,096 frame records. Flag short prehistory and overwritten intervals. |
| Hitch trigger | Default to one frame interval of at least 50 ms. Additional triggers in the tail add markers. In continuous mode, mark the hitch and continue sampling. |
| Memory and long-run history | Keep up to 7,200 one-second memory samples per armed period and 120 one-minute summaries of frame count, summed frame time, maximum, hitch count, and memory range. Compute exact percentiles from retained raw frames. |
| Detail storage | Preallocate one 16 MiB detail-record pool for the active or frozen capture. Select at most 256 method bodies, reserve at most 32 thread slots, and retain up to 64 measured stack levels per thread. Bound the catalog as well. |
| Display updates | Use a shared content refresh rate of at most four times per second for all Sounding UI, including the overlay, recording indicator, main panel, settings, frozen review, and comparison views. Native input, dragging, and painting use the host’s event loop. |
| Combined writes | Zero recording writes while idle. Sustain below 0.1 MB/s normal and below 1 MB/s detailed. Allow at most 5 MB in any rolling second and 30 MB in any rolling ten seconds, including publication. [Measurement protocol](cli.md#31--exported-capability-reports-and-v1-io-acceptance) |

Unity access, discovery, UI, and hook changes run on the main thread. A probe appends numeric data to its own thread’s buffer and publishes the sequence after the fields are complete. Each published catalog revision is immutable. On rescan, publish a new revision and retain earlier revisions for as long as buffered or sealed records reference them. Reduction, review, and export resolve a span against its original revision. Keep reflection, formatted strings, file I/O, and contended locks off the callback path. A single background writer receives sealed plain data.

Shed detail before frame and memory samples. Count overwritten history separately from capacity drops. Disable only the failing counter or hook. Keep the game’s exception behavior and Keel’s plugin state intact. Calibrate with matched batches of empty fixture calls before and after instrumentation. Export the per-call timing floor, flag measurements near it, and start detail coverage at installation. Mark scans, calibration, and exports as analyzer activity.

## Frames and simulation

Use monotonic `Stopwatch` ticks internally and export integer microseconds from a session origin plus a UTC anchor. Prefer one main-thread heartbeat at a verified start-of-frame point in the active Unity player loop. Consecutive heartbeats define half-open observed frame intervals `[start, end)`, including waits. A callback that executes before the companion's `Update` can then be placed in its observed player-loop frame. External tools can independently observe a later stage of frame delivery.

If the hook is unavailable or another mod replaces the loop, use the companion's `Update` heartbeat. Set `frame_boundary` to `player_loop_start` or `update_fallback` in each segment and show it in hitch details. Only one source advances the frame sequence. On a switch, start a segment, mark the discontinuity, and omit the interval spanning the switch from frame statistics. In fallback mode show contributions within the observed interval and flag possible one-frame misalignment. Install and remove the analyzer's node against the current loop, preserving other mods' nodes. [Unity player-loop API](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/LowLevel.PlayerLoop.GetCurrentPlayerLoop.html) · [SPT frame attribution](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md#limits-important-for-interpretation)

| Signal | Collection and interpretation |
|---|---|
| Frame pacing | Record median, p95, p99, maximum, and count above budget, with the number of valid intervals. Use nearest rank, index `ceil(p × N)` starting at one. A 60 FPS budget is about 16.67 ms. |
| Main thread, render thread, GPU | Enumerate `ProfilerRecorderHandle.GetAvailable` and validate units. Direct `FrameTimingManager` capture depends on player settings. A recorder can activate individual timing counters on demand. Join delayed GPU timings only with a validated frame ID or timestamp. Otherwise show a separate series. |
| Rendering workload | Collect supported draw calls, batches, or triangles per frame. CPU submission and GPU execution can overlap. These counters describe the whole scene. |
| Simulation | The matched assembly exposes static `SeaPower.GameTime` getters `missionElapsedTime` (double) and `TimeCompression` (float). Bind verified signatures once. Check time units and compare compression with the UI at pause, 1×, and accelerated speed before labeling it requested speed. Achieved speed is the change in mission seconds divided by real seconds across uninterrupted play. |
| Mission context | Record menu, load, play, pause, unload, and return where verified events exist. Always offer manual markers. Add unit count only from a cheap, validated source. Clock resets and scene changes start new segments. |

An unmatched scripts hash disables its game adapter. Keep the heartbeat and verified counters active. Store source, units, cadence, and reason for missing data. Preserve valid zeros, and flag provider sentinel values such as an unavailable GPU duration. [Release counter availability](https://docs.unity.com/en-us/engine/6000.0/manual/analysis/profiler/counters-reference) · [Frame timing](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/FrameTimingManager.html)

## Timing mod code and assigning ownership

At a safe point, enumerate known plugin modules, concrete `Update`, `FixedUpdate`, `LateUpdate`, and `OnGUI` methods, and Harmony's registered targets and patch bodies. An Anchor Chain entry can contribute patches without creating a `MonoBehaviour`. Offer identified coroutine or async `MoveNext` bodies individually. Record each step on its executing thread. Link suspended intervals only through an explicit operation ID.

Key methods by effective module MVID and metadata token. Store declaring type and full signature. Deduplicate the same entry reported by Keel and BepInEx, retaining aliases for a dual-entry mod. An exact entry type or a patch owner GUID corroborated by its module gives direct ownership. A module containing one plugin supports assembly-level attribution. Shared helpers, multiple plausible plugins, or generated methods with insufficient identity retain candidate names or `unknown`. The call tree preserves the parent and the callee's separate owner. [Keel owner lookup](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/src/SeaPowerKeel/Running/Runner.cs)

The [3.1b resolver](../../src/Sounding/CatalogOwnership.cs) keeps the entry type and its aliases together. A conflicting local patch claim or a duplicated alias leaves a shared result. A custom Harmony string can accompany an exact declaring type. For a helper, every patch must resolve to the same entry in the loaded module for direct attribution. A single registered entry supports an assembly inference for an unpatched helper. A declaration alone, missing corroboration, or incomplete discovery leaves module candidates for helpers where available. A body without local candidates stays unknown. Patch IDs and targets remain available independently. Code ownership alone says nothing about whether an entry started or a body ran.

Install selected probes under a dedicated Harmony ID. Use a timing prefix and a guarded finalizer that closes the span once on return or exception. Preserve return values, exception identity, skipped originals, and ordering of existing patches. Bracketing a mod's prefix or postfix measures that body. Bracketing a game target includes the original and its patch chain. List transpilers as contributors. Their emitted work executes inside the rewritten target. [Harmony transpilers](https://harmony.pardeike.net/articles/patching-transpiler.html)

Keep a bounded invocation stack per thread. At exit, inclusive time is elapsed wall time. **Observed self time** subtracts directly measured children's inclusive time. Unmeasured callees and waits remain. Clip spans to the displayed interval before subtracting measured children, count calls by entry time, and keep worker lanes separate. The nested-call fixture checks for double counting. [Accounting acceptance checks](#comparison-and-acceptance)

Expose `selected`, `installed`, `observed`, `skipped`, and `failed` with reasons. Inlining can bypass an installed hook. A body registered on multiple targets gets one row listing possible targets. Late registrations enter at rescan. Divide calls by complete covered frames, including zero-call frames. Skip open generics or incompatible hooks. On missing exits or parents, mark a gap and withhold affected self-time rankings.

[Method and caller analysis](later-milestones.md#167--method-and-caller-analysis) defines complete-call statistics, the measured call tree, incoming and outgoing edges across mods, automatic hot-path selection, and bounded invocation history. Keep the nearest measured parent distinct from a proven direct caller. Compare only compatible paths and verify the results on both platforms.

### Finding a suspect within the 256-probe budget

Discover eligible bodies before installing timers. For each mod, show counts of distinct **eligible**, **instrumented**, and **observed** methods together in the live ranking and export. Eligible means the body passed discovery checks. If discovery hits its catalog limit, label the count as a lower bound. Instrumented means its probe installed successfully. Observed means it produced a call in the displayed window. Keep budget exclusions, installation failures, and installed probes with no calls distinguishable. Deduplicate bodies registered on several targets. Shared or unresolved ownership gets its own row.

Offer a broad first pass when the user has no suspect. Take one method per mod in rounds, sorting by GUID and using a stable method order within each mod. Keep ambiguous bodies in a shared or unknown group. Rank the measured main-thread work by observed self time per covered frame. Allow sorting by calls or worst frame, and show time on worker threads separately. Leave uninstrumented mods visible with empty timing cells. Selecting a row reveals the contributing methods, their coverage and a **Profile this mod next run** action.

Preview the selection before the next arm. Save the GUID, effective module identity, and selected method keys in a preset the next process can load. If the module changes, show the selection differences before comparing results. If the whole mod fits, time all its eligible bodies. If it exceeds the global cap, offer category filters or reproducible batches with their method lists saved in the manifest. Use the same mission in each run. Display each run's frame totals independently because the two batches measured different frames. A rescan that changes the selection starts a new coverage segment.

## Memory trends and leak investigation

At 1 Hz sample process memory where qualified. On Windows, record private bytes (private committed memory) and working set (resident pages). Under Proton, enable a process counter only after checking its meaning against an independent reading for the same game process. If Linux resident set size (RSS) is measured, export it under its own metric and source. RSS includes shared resident pages and cannot stand in for private committed bytes. A missing or unreliable process provider leaves its fields empty. The main thread still reads verified `GC Used Memory`, `GC Reserved Memory`, Unity allocator totals, and available graphics/audio counters. Report overlapping domains separately. Collection-count changes indicate frequency. Pause duration requires a timed event source. [Windows private bytes](https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/using-performance-monitor-to-find-a-user-mode-memory-leak) · [Linux process memory fields](https://docs.kernel.org/filesystems/proc.html)

When validating a Linux host reading, establish which host process corresponds to the running game. A Windows process ID from inside Proton alone is insufficient to select a Linux `/proc` entry. Store the metric definition and source in the capture. Baseline capture must work without direct access to `/proc` or a separate Linux helper.

Release Unity omits `GC Allocated In Frame`. Unity 6's Boehm backend returns zero for the current-thread allocation counter. Qualify any future allocation provider with a known allocation and a no-allocation control on the measured thread. Whole-heap deltas include concurrent work, collection, and reuse. Export them as heap changes. A native allocation-event collector would require a separate opt-in and overhead test. [Unity's Boehm implementation](https://raw.githubusercontent.com/Unity-Technologies/mono/unity-6000.0-mbe/mono/metadata/boehm-gc.c)

Warm the menu and mission once. Sample the same checkpoint after each load, close, and return, allowing the same settling time. Record natural collections, used and reserved heap, process memory, and any gauge for the suspected resource. Keep forced collections and snapshots in dedicated diagnostic runs. Repeated growth after equivalent work is a reason to inspect survivors.

![Synthetic post-unload heap use over five cycles. Baseline rises from 160 to 163 MiB. Adding the test mod raises the ending value to 201 MiB.](https://raw.githubusercontent.com/SEARATS/sp-media/main/sp-sounding/docs/design/pictures/performance-analyzer-memory.png)

*Illustrative data at ten seconds after each return. At cycle five the test run has grown 38 MiB more than the baseline. A panel subscription count or a reference path can distinguish retained panels from a cache filling up.*

Unity gates native snapshot capture on profiler support. With a matching development player, compare Memory Profiler snapshots and follow incoming references to survivors. Retail gauges can count resources at register/unregister boundaries. Use counts or bounded weak references so tracking allows collection. [Unity leak investigation](https://docs.unity3d.com/Packages/com.unity.memoryprofiler@1.1/manual/find-memory-leaks.html) · [Development-player profiling](https://docs.unity.com/en-us/engine/6000.0/manual/analysis/profiler/profiling-applications/profiling-target-device)

### Sustained growth in component callbacks

Flag a measured `Update` or `LateUpdate` whose calls per complete frame keep climbing under comparable conditions. For `FixedUpdate`, divide by verified physics steps in the same window. With an unavailable step count, leave that rate unavailable. This normalization matters when time compression changes how many physics steps fit in a rendered frame.

An initial rule for calibration on the rig is four consecutive 30-second windows with rising rates and a net gain of at least one call per frame or step. Compare windows only while mission phase, speed, and probe coverage stay stable. Restart the series after a change or a data gap, including a window with no verified frames or steps. Clear the live flag when the rate returns to its starting level. Export the method, owner, starting and latest rates, denominator, duration, and relevant timestamps. Keep the historical marker for review.

More active units can legitimately cause more callbacks. Use the flag to pick a method to inspect. Across reloads, compare matching post-unload checkpoints and look for corroborating object counts, heap growth, or a retaining reference. [SPT growth indicator](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md#usage)

## In-game interface

The development build includes [Capture and Phases](../guides/user-guide.md#name-a-recording-and-mark-phases). Both tabs use the same recorder and refresh schedule. The active hierarchy is available during recording. [Phase review](../building.md#check-phase-review) includes statistics, scoped navigation, and optional active phase details in the overlay. [Notes](../guides/user-guide.md#annotate-a-recording) supports Frozen edits, individual restoration, and retrospective bookmarks. [Annotation schema 1.0](../guides/integrators.md#recording-annotations) is independent of the recording schema.

### Compact live overlay

Offer a small, opt-in overlay that stays visible during play with the full panel closed. Lead with **Game FPS** and a scrolling frame-time graph in milliseconds, with the selected frame budget marked. For FPS, take the valid frame intervals ending in the past second of the current segment and divide their count by their total duration in seconds. Show a gap when there are no samples. Show the nearest-rank median and peak for the last five seconds of each graph in milliseconds. Use every valid sample in the current segment within that window. Preserve spikes when several frames share a screen pixel. Add labeled graphs for validated main-thread, render-thread, and GPU timings as available. Break the traces at discontinuities and label GPU readings plotted by arrival time **GPU (unaligned)**. Scale the graphs independently so optional timings cannot flatten the frame graph. When [clock precision is insufficient](../building.md#check-gpu-clock-precision), explain the gap and preserve the original observations for diagnosis. [MSFS 2024 visual reference](https://flightsimcoach.com/wp-content/uploads/2025/05/msfs2024-fps-00006.jpg)

Use aligned labels and values for live and selected-frame readings. Keep the latest one-second summary separate from the selected frame. A future background opacity slider should preserve text and graph contrast. Evaluate native brush changes during adjustment and at rest before adopting the control. See the [planned checks](../verification/planned-tests.md#open-cases-and-evidence).

The initial overlay shows **Bottleneck   Not implemented**. Once diagnosis is implemented, show **Likely bottleneck** only when validated counters distinguish main-thread work, render-thread work, or GPU execution as the sustained limit across comparable frames. Use active-work and wait evidence where available. A long main-thread interval can include waits for the GPU, VSync, or a frame cap. Qualify the decision rule and its margin against known workloads on each supported counter set, including the actual translation backend and driver on Proton. Show **Undetermined** for ties, pacing waits, missing evidence, or timing that cannot be aligned. Clear a stale diagnosis when its evidence expires or the segment changes. If only player-loop timing is available, keep FPS and the frame-time graph active. The panel can explain which counters supported or prevented the diagnosis.

[Task 1.5c](https://github.com/SEARATS/sp-sounding/issues/22) checks the initial overlay, its timing accuracy, and provider failures. [Task 4.2d](https://github.com/SEARATS/sp-sounding/issues/87) implements and qualifies diagnosis before phase 4.3. The live overlay acceptance row below covers both tasks.

Read the full panel’s frame history at the shared UI refresh rate. Toggling either view changes visibility only. Show **Idle** before arming and **Frozen** on a retained capture. Continuous capture keeps the graphs scrolling through a hitch. The rig can run with the overlay disabled. [Capture budgets](#capture-budgets-and-hot-path-requirements)

### Window placement and UI mod compatibility

Keep Sounding and Keel present for [every UI configuration](later-milestones.md). Neither UI mod is required. Apply the same compatibility criteria to whichever styling route is selected. Use the game’s Noesis window host for in-game placement on both operating systems. On Linux, qualify cross-monitor placement, focus, input, and click-through in the actual Proton and desktop combination. Record the session type (X11 or Wayland) and windowing backend if known. Pop-Out owns its commands for eligible windows. If a monitor disappears or a transfer fails, recover the view in-game with its selection and recording intact.

Every Sounding window must be freely repositionable within its game display with either, both, or neither UI mod installed. This applies to the compact overlay, recording indicator, main panel, and any separate settings, detail, review, or comparison windows added in any release. Tabs, menus, and dialogs hosted inside a window travel with their parent. Let players drag each independent window by its title bar or a small move handle. Make the passive overlay and indicator click-through during play, with a placement mode accessible from the main panel. Remember each window’s position across sessions and provide a **Reset Sounding layout** action reachable even if a saved window is off-screen. Keep handles reachable after resolution, UI scale, or monitor changes.

| Placement path | Sounding requirement |
|---|---|
| Native Sea Power | On the inspected retail build (`Seapower-Scripts.dll` hash prefix `5e9d1a19fb48`), `SeapowerUI.Window` exposes `Draggable` and title-bar drag handlers, and `SeapowerUI.WindowHost` hosts window content. Use native hosted windows wherever the active game screen supports them. Give each independent view a stable, distinct content type and window name. Where a native host is unavailable, provide dragging and position storage scoped to Sounding’s own views. |
| Alternative Game Interface | Expose recognizable window names for the mod’s **Remembered Windows** setting. Honor the player’s settings for snapping, placement, and per-desktop layout for managed Sounding windows. [Alternative Game Interface window settings](https://github.com/rgreat/SeaPower.AlternativeGameInterface/blob/62ffe2c1d470d2db6b641405d16df1995c2dfd52/README.md) |
| Sea Power Pop-Out | In missions, present independent views as top-level windows with content in the game’s main window host so Pop-Out can discover them. Keep templates available when Pop-Out rebuilds the view in its second host. Preserve the selected frame, capture state, and controls when popping out to another monitor or returning to the game. Leave title-bar commands, desktop movement, and pop-in to Pop-Out. [Pop-Out window discovery and transfer](https://github.com/struckl/SeaPowerPopOut/blob/19a6fe8237038ea279f2281b8a5713a1d6d5f6ae/src/SeaPowerPopOut/PopOutScreen.cs) |

Give every independent window its own title-bar **X**. In play, the overlay and indicator remain click-through. Expose their title controls in placement mode. Close just the requested view after the input event completes. Keep capture, export, and selection in the session. When leaving the mission host for the pause or after-action menu, hide the panel and overlay so the menu and exit confirmation stay accessible. Reopening review must preserve the selection. A host transfer may unload and reload the same window. Release drag capture, detach live handlers, and retire stale references without querying destroyed Noesis objects. Verify both the game and floating hosts through [close, transfer, monitor loss, and teardown](../building.md#check-window-close-transfer-and-recovery).

Use one placement owner per window at a time. Apply Sounding’s saved coordinates only when the host or an active UI mod is not restoring that window. Reset only Sounding-owned positions and use the active host’s supported controls for managed positions. Keep Sounding’s input handlers local to its controls, yield to Keel’s startup report, and leave the game’s and both mods’ shortcuts, focus, and drag gestures available. When a host cannot manage a view, keep in-game movement available and identify the limitation in the support matrix.

## Headless capture and periodic exports

**Current development build.** [Session publication](../building.md#check-the-external-control-handshake) exposes a last-known snapshot after startup. [Controlled verification](../building.md#check-shared-command-execution) supports Start with continuous recording by default or explicit selection of either mode, ordinary Mark, Freeze, Stop, Finish, confirmed Cancel and Discard, Frozen-only Export, live Status, and live Capabilities. The file alone cannot establish liveness. [Exact replay and read-only recovery](../guides/integrators.md#recover-a-mutation) are available in controlled tests. An active retry shares the eventual reply. Replaying a retained result preserves the original outcome, including failures.

[Timed Run](../guides/integrators.md#one-timed-recording) schedules continuous sampling on the in-game recorder’s monotonic clock. The client coordinates Export, or Stop on handled interruption, checks the published data and SHA-256 inventory, and releases an eligible recording. An interrupted Run reports the saved evidence separately from the command failure.

**Planned command handling.** External Control drives the ordinary recorder with the panel closed and the game rendering. It defaults off. Resolve the active BepInEx root, including custom Steam libraries under Proton. Exchange exact-case relative paths with `/` and perform native filesystem operations. See [storage, configuration, and identity](recording.md).

With control enabled, one installation owner publishes `Sounding/Control/session.json`. Acquire the shared `request.json` slot and publish by atomic rename. Consume responses from `Responses/<request_guid>.json`. Pin the session GUID, request, controller, sequence, and applicable capture. Only one owner mutates a capture. A confirmed manual takeover preserves samples and excludes further external mutation. Use the [protocol](external-control.md) and [file and CLI contracts](wire-format.md) for exact replay, revision checks, timeouts, stale sessions, quarantine, and recovery.

| Operation | Planned behavior |
|---|---|
| Start or Arm | Wait for readiness and Idle. Acknowledge a new capture after initialization. Default to continuous under External Control and freeze-on-hitch for manual use. |
| Mark | Record a bookmark or begin or end a nested investigation phase. Account for gaps, truncated phases, and coverage. |
| Freeze | Request the two-second tail. Wait for Frozen without exporting or extending an existing deadline. |
| Stop | Stop sampling immediately. External Stop publishes the final result and retains Frozen. Manual Stop now permits review before export. |
| Export | Publish only an owned Frozen recording. Preserve the original destination and validate any existing publication. |
| Finish | Release only after successful publication and resolution of edits. Confirm Idle before starting B. |
| Cancel or Discard | Confirm loss before abandoning active or frozen data, respectively. Retain published output. |
| Run | Schedule a continuous recording on the recorder clock, verify publication, and release when eligible. |

The standalone client provides 19 of the [20 planned commands](controls.md#14--approved-v1-command-inventory). For an uncertain outcome, recover the original request before considering another mutation. A known publication failure permits an explicit retry against the same frozen capture. [Automation walkthrough](../guides/integrators.md)

Checkpoints are optional. Seal bounded, cumulative summaries at a consistent cutoff while recording continues. Count skipped, failed, and completed writes separately. Recover completed checkpoints after interruption and report the missing tail. Use [phase accounting](investigation-tasks.md) and [publication rules](storage.md). A measured hitch retains its coverage, heartbeat source, measured contributors, and unexplained interval. Attribute a collection to a frame only with frame-level evidence.

## Capture format and external tools

**Historical M1.** Preserve numeric schemas 1.0 and 1.1, GUID-only and UTC-prefixed directories, and the original [PerformanceAnalyzer layout](../building.md#publish-a-baseline-capture). Leave historical data intact.

**Current development build.** The recorder assigns short session and capture references on arm. Numbered folders under `BepInEx/Sounding/Captures/` preserve full GUIDs in the manifest. From `0.2.10.1`, [schema 2.0 final directories](../building.md#validate-a-final-recording) include cumulative statistics, a retained summary, historical capabilities, and per-file checksums. Build `0.2.11.1` defaults to [compressed ZIP recordings](../building.md#check-compressed-recordings) and supports an explicit directory setting. Build `0.2.12.1` adds [live investigation phases](../building.md#check-investigation-phase-boundaries) through Mark. Build `0.2.13.1` measures [inclusive and exclusive scopes](../building.md#check-phase-statistics) in memory. Build `0.2.14.1` adds [saved phase rows](phase-table.md) and [offline phase recovery](../building.md#verify-saved-phases). The offline reader still accepts schemas 1.0 and 1.1. Optional [schema 2.0 checkpoints](../building.md#check-periodic-checkpoints) include a manifest, markers, cumulative phases, and SHA-256 checksums. A single publication slot bounds checkpoint and final writes. From `0.2.9.1`, [read-only recovery](../building.md#check-recording-recovery) validates a completed checkpoint in isolation. A separate outcome record can establish an end time, a publication failure, or an intentional release. A valid final supersedes checkpoint-only completion evidence. A subsequent Discard preserves the final. The first seal or final export locks the destination even if the attempt fails. The [allocation check](../building.md#check-session-and-capture-identities) covers reconciliation and manual fallback.

**Release format and planned extensions.** Write under `BepInEx/Sounding/Captures/` by default. Use sequential references and a local session timestamp in names. Preserve authoritative GUIDs, UTC, offsets, and monotonic timing in the data. Check casing, path limits, and staging on the destination filesystem. [Naming](recording.md#05--descriptions-naming-and-path-budget) · [Selection and packaging](cli.md#35--capture-packaging-and-shared-annotations)

| Publication | Contents |
|---|---|
| Final ZIP by default or equivalent directory | One named recording with `manifest.json` including the summary, `capabilities.json`, `checksums.sha256`, and applicable frame, memory, trend, marker, phase, GPU, method, and span CSVs. |
| Completed checkpoint directory | Self-contained manifest, markers, phases, and checksums at a single cutoff. No recovery of unsaved detailed events. |
| Supplementary files | One optional shared annotations file per capture outside the export. Preserve separate terminal evidence when needed. Never rewrite measured data for edits. |

Apply [schema and integrity checks](recording-tasks.md#131--task-22d--uncompressed-final-capture-verification) and [ZIP verification](recording-tasks.md#132--task-22e--compressed-capture-verification). Use UTF-8, invariant numbers, standard CSV quoting, explicit missing reasons, and compatible minor-version reads. [Storage and recovery](storage.md)

Keep manual and headless exports local. Use an editable scenario label and module identities. Omit usernames, absolute paths, save contents, and raw logs. Escape control characters and neutralize spreadsheet formula prefixes in CSV text fields. A shareable summary includes the mod set, capture differences, and coverage.

On Windows, PresentMon measures presentation pacing and supported GPU-busy time. On Linux/Proton, qualify a renderer-side frame-time log such as MangoHud on the selected graphics backend. Record the observation point, tool version, and logging cadence. Per-frame percentiles require individual frame samples. A sampled FPS series can corroborate longer trends. Correlate per frame only with a verified clock anchor and frame correspondence, otherwise compare marked intervals. These tools remain optional for players. dotTrace and BepInEx.Debug’s Simple Mono Profiler can supply additional managed-code evidence in separate matched runs where qualified. [PresentMon metrics](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md) · [MangoHud frame logging](https://github.com/flightlessmango/MangoHud#fps-logging) · [dotTrace](https://www.jetbrains.com/help/profiler/Profile_Unity_Application.html) · [Simple Mono Profiler](https://github.com/BepInEx/BepInEx.Debug#simple-mono-profiler)

## Comparison and acceptance

Qualify each environment independently. Compare a mod change within the same OS, Proton build when applicable, rendering path, driver, and frame cap. A Windows capture and a Proton capture can open in either reader. Flag the environment change, compare only metrics with matching definitions and scope, and leave an incompatible or unknown metric out of deltas. Treat missing platform fields in older captures as unknown. Report cross-platform differences as observations about those configurations.

Use fresh processes for each mod or overhead comparison run. Consecutive captures in one process retain game and mod state and can be used for observing successive mission phases or testing the recorder lifecycle. Keel's live disable can remove registered patches and destroy a plugin component, while loaded assemblies, subscriptions, or created objects can survive. For a **mod comparison**, keep the analyzer mode, probe set on common code, required dependencies, save, camera route, graphics settings, and requested simulation speed fixed. For an **overhead comparison**, hold the mod set fixed and vary the analyzer between absent, installed idle, armed, and detail. Warm up first and alternate run order. Compare equal-duration playing intervals and identical post-unload checkpoints. [Keel's live-disable behavior](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/src/SeaPowerKeel/Running/Runner.cs)

For example, a mod can create icons in a short callback and leave Unity drawing them for minutes. Report the callback time, draw-count change, and repeatable frame-time delta as three separate observations.

Show per-run p95/p99 and hitch counts with both absolute and percentage changes. Leave percentages blank for a zero baseline. Show spreads across at least three paired runs and flag a change smaller than run-to-run variation as inconclusive. Compare exact method keys within matching binaries. Across mod versions, match on GUID and full signature only when unique and label that match. A changed game hash, renderer, phase, or coverage is visible before interpreting differences.

| Acceptance check | Evidence required |
|---|---|
| Accounting, offline | Fake-clock fixtures for an 8 ms parent with a 3 ms child, recursion, exceptions, a call crossing a frame, two concurrent threads, and a dropped event. Verify counts, 5 ms observed self time for the parent, independent thread lanes, and missing-data flags. Run reduction and serialization without Unity. Publish a changed catalog during a fixture capture. Verify earlier spans keep their original method and owner in live accounting, frozen review, and a reopened export. |
| Integration, VM | Run BepInEx and Anchor Chain fixtures, two plugins in one DLL, two patches on one target, a late patch, a transpiler, and a coroutine that yields. Check ownership, skipped originals, results, and exceptions before/during/after capture. Confirm Keel report input, rejection of unsupported versions or APIs, and idempotent teardown. |
| Probe and recorder cleanup, VM | Exercise manual freeze through its tail, immediate stop (also during Tail), cancel, and aborted arm after partial installation. Count heartbeats and provider reads through the cutoff and over additional frames in Frozen and Idle. Require zero new capture samples after cutoff and release all capture-owned sampling hooks, handles, and subscriptions before reporting Frozen or Idle. Re-arm in the same process and verify one probe entry per instrumented fixture call and one heartbeat per active frame. Unload during capture and after freeze, and verify other mods’ hooks and nodes still work. [Lifecycle regression scenarios](../building.md#test-for-performance-regressions) |
| Late exits, offline | Hold two invocations open past capture A’s freeze drain deadline. Verify both are marked truncated. Deliver one exit while A is Frozen and verify A’s records and export remain identical. Finish A, arm capture B, reuse the thread slot, and deliver the other exit while B has a live invocation. Verify B’s stack, calls, timings, and drops are unaffected. |
| Whole-mod batching | Select a fixture mod with exactly 300 distinct eligible methods and the full 256-probe budget. Require two reproducible, disjoint batches of **256 and 44**, covering all 300 methods exactly once. Verify each capture manifest identifies its actual subset and repeat the selection to check membership and order. |
| Live overlay | Compare FPS, graph medians, and peaks with the same captured observations, including a hitch between UI refreshes. Exercise known main-thread, render-thread, and GPU limits on qualified counter sets. Test a frame cap, tied timings, missing or delayed counters, and a segment switch. Check that ambiguous cases clear the diagnosis and that hiding or moving the overlay preserves capture. Run the global-mode overhead check with the overlay visible and hidden, and report the difference. |
| Placement and coexistence, retail game | Test native alone, Alternative Game Interface alone, Pop-Out alone, and both together on recorded versions. Move every independent Sounding view away from its default, reopen it, and restart. Check the layout after changing resolution or UI scale and disconnecting a monitor. Exercise Alternative Game Interface snapping and desktop recall, and pop each eligible view to a second monitor and back during capture. Verify graph updates, selection, focus, click-through, shortcuts, and a single response to each drag. Compare ordinary game windows and both mods’ controls with their behavior in the same configuration without Sounding. |
| UI refresh limit | Instrument content refreshes in the overlay, indicator, main panel, settings, frozen review, and comparison views. Check each surface against the shared display budget while its data or selection changes. Verify dragging and input still follow the host’s event loop. |
| Accuracy and leaks, VM | Exercise pause, acceleration, mission reload, and the same menu checkpoint five times. Contrast a transient allocator, a bounded pool, and deliberately retained fixture objects. Check collection and GPU capability behavior. No unavailable counter may pass the test as zero. |
| Overhead, per environment | Take 120-second frame-time traces after warm-up on an uncapped, CPU-limited workload. Use PresentMon on the reference Windows rig and a qualified per-frame logger on the Linux rig. Keep the observer and settings fixed within each pair. Proposed limits are a median paired p95 increase of 0.5 ms in global mode and 1.0 ms for 32 detailed methods at 1,000 total calls/frame. Report results separately with p99, actual calls, and empty-probe cost. Mark an unmeasured budget as pending. |
| Linux/Proton qualification | Boot the same Workshop DLL through Keel on the Ubuntu Test Rig with a recorded Proton build. Verify startup, heartbeat and mission clock, a known mod-method cost, freeze/review, and continued baseline capture with a provider unavailable. Run the consecutive-capture protocol check, interrupt and retry an export, and open its files on Windows and Linux. Exercise the placement matrix on the claimed desktop configurations, including fallback after a failed pop-out. Record GPU, driver, rendering backend, display session, and any VM GPU sharing so results can be reproduced. [Ubuntu Test Rig](https://github.com/SEARATS/sp-testrig/blob/main/docs/linux-vm.md) |
| Bounded operation and export | Run beyond both ring capacities, try overlapping exports, and deny a write. Verify bounds and drop counts. Retry and reopen the published data offline. Check schema compatibility, quoted text, and preservation of previous exports. |
| Frozen capture lifetime | Verify selection across close and reopen, failed publication, blocked Finish, successful retry, edit resolution, held writer leases, and deliberate Discard. Preserve published output and allow a fresh arm after release. |
| Automated capture, VM | Complete A and B in one session on each rig. Exercise delayed checkpoints, lost replies, final export retry, replay, and stale Finish. Require independent reopened files, distinct identities, and unowned Idle. |
| Rig state errors and recovery | Check wrong state, takeover, duplicate and conflicting requests, publication failure, previous sessions, and separate process and guest interruptions. [Unattended qualification](qualification.md) |
| Application I/O | Verify the combined limits during normal, detailed, and maximum-load publication on both platforms. Include slow storage, the default 120-second export wait, concurrent UI, and zero file I/O in measured callbacks. Keep the [blind fixture and stress results](later-milestones.md#166--task-34c--io-qualification-at-maximum-instrumentation) distinct. |
| Frame and callback attribution, VM | Place a known expensive callback before the companion’s `Update`, replace the active player loop, and exercise both heartbeat sources. Check segment flags and hitch contributors. Sustained fixture growth must raise the callback warning. A fixed population under changing physics speed must stay clear, and a single-window spike followed by recovery must produce no sustained warning. Restore the growing fixture to baseline and verify the live warning clears while its historical marker survives export. |

## Performance analyzer development roadmap

Milestones 1–4 cover the first retail release. Windows supplies the reference baseline. Exercise Linux/Proton from Milestone 1 and carry its results through the same delivery sequence. Publish support separately for each tested configuration, including gaps in individual counters or window features. Unattended recording comes early so the same mission can qualify later measurements on both rigs. [Keel community roadmap](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/community/ROADMAP.md)

### Milestone 1 · Capture a trustworthy retail baseline

Deliver capability reporting, frame and memory histories, the mission clock on recognized builds, markers, freeze/review, and local export. Include the compact overlay and qualify window placement for the initial views.

**Ready when** a tester can warm a mission, mark pause, 1×, and accelerated play, return to the menu, and reopen the capture offline. Verify frame assignment with fixture work on both sides of the companion’s `Update` and compare pacing with the external source qualified for that environment. Replacing the player loop must produce one frame sequence, a marked gap, and a visible fallback label. Repeat on an unmatched scripts hash to verify generic counters. [Frame and simulation requirements](#frames-and-simulation) · [UI behavior](#in-game-interface)

### Milestone 2 · Run repeatable captures without opening the panel

Complete the [31 build tasks](../implementation-plan.md) for compatibility, identity, External Control, continuous recording, recovery, investigation phases, annotations, the reusable client, all 20 CLI commands, and unattended qualification. Preserve M1 readers and deliver both CLIs in the complete mod.

**Ready when** the runner completes two marked captures in one process and passes the automated capture, bounded storage, and export recovery checks on the target rigs. After an interrupted run, reopen its last completed checkpoint and verify that a request from the previous session cannot affect the new one. [Control protocol](#headless-capture-and-periodic-exports) · [Acceptance checks](#comparison-and-acceptance)

### Milestone 3 · Find a costly mod and trace its methods

Deliver the mod ranking, method statistics, cross-mod call tree, callers, callees, hot path, invocation history, thread lanes, hitch contributors, coverage counts, and ownership confidence. Use Keel’s public loader facts first. If the fixture exposes missing Anchor Chain or prepared-image identity, document the case for an optional diagnostics snapshot through Keel’s `#proposals` process. Partial ownership can ship with the gap labeled. [Keel interoperability](#keel-interoperability) · [Community proposals](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/community/how-we-work.md)

**Ready when** a tester can find an intentionally expensive callback without a prior suspect, select its mod, and identify the method in a fresh hitch capture. Reopen the same measured path and retained invocation. Verify nested self time, independent worker lanes, and the counted coverage for a shared DLL, a failed probe, a never-called body, and one body registered on two targets. Pass the exact whole-mod batching fixture. [Selection rules](#finding-a-suspect-within-the-256-probe-budget) · [Acceptance checks](#comparison-and-acceptance) Record the styling and compatibility matrix, separate maximum-instrumentation write results, percentile feasibility decision, and Sea Power CLI interoperability decision. After the blind investigation and stress results, qualify the [first-preview PDF](../guides/pdf-editions.md#first-preview) in 3.5. [Later milestone requirements](later-milestones.md)

### Milestone 4 · Qualify memory investigations and release v1

Deliver callback-growth indicators, repeatable post-unload checkpoints, and side-by-side regression reports. Compare methods, measured edges, and hot paths under [§167](later-milestones.md#167--method-and-caller-analysis). Qualify accuracy and recovery before closing the release matrix. Pass the positive, negative, and recovery cases in the frame and callback attribution check. Compare a bounded pool with deliberately retained objects at equivalent post-unload checkpoints. [Memory investigation](#memory-trends-and-leak-investigation) · [Callback-growth rule](#sustained-growth-in-component-callbacks) · [Acceptance checks](#comparison-and-acceptance) Include retrospective phase analysis, Options, capture storage, history reconciliation, configurable key bindings, and any feasible, coordinated CLI integration before 4.3.

**Ready to release when** the required acceptance checks pass for all v1 views and claimed environments. Publish supported game hashes, UI mod versions, placement capabilities by view, available counters, measured overhead, and known gaps with the Workshop item. Repeat placement checks for each new window or change in host window handling. [Acceptance checks](#comparison-and-acceptance) · [Release procedure](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/community/releases.md) Verify the [three illustrated PDF editions](../guides/pdf-editions.md#full-release) in phase 4.3.1 before tagging. Check the [guide and preview schedule](../preview-schedule.md), [full package](client-tasks.md#152--combined-sounding-distribution), and [version policy](recording-tasks.md#118--product-versions-and-stable-releases).

### Development after v1

| Area | Candidate and evidence needed |
|---|---|
| Author instrumentation | Add optional pre-registered scopes, async operation IDs, and numeric resource gauges when a real mod needs to trace deferred work or explain a surviving resource. Prototype a GUID-bound `RebuildMapPanel` scope and an `ActivePanelSubscriptions` gauge. Verify that queue wait and execution on different threads remain distinct, gauge tracking permits collection, and the mod runs with a no-op provider when the companion is absent. |
| Targeted Sea Power methods | Use repeatable hitches with little measured mod time to choose a small preset of base-game methods, following SPT's use of curated game probes. Verify method identity and behavior on each supported scripts hash, publish the preset's coverage, and measure its overhead before enabling it. [SPT game profiling](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md) |
| Additional providers and runtimes | Qualify an opt-in allocation-event provider with a known allocation, a no-allocation control, and an overhead measurement. Evaluate native Linux players or development players separately if suitable builds become available. |

For each supported game, Unity, BepInEx, HarmonyX, or Keel update, run the offline fixtures first and qualify the affected integrations on each rig. A Proton, graphics backend, or desktop update also calls for rechecking the affected Linux counters and window behavior. Recheck frame boundaries, attribution, and a fresh headless export when their dependencies change. Repeat overhead measurements after hook or runtime changes and publish results by environment. [Keel test procedure](https://github.com/SEARATS/sp-rats-keel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/how-to-test.md)

## Lessons from SPT and RimWorld

Dubs Performance Analyzer separates simulation ticks, updates, and UI work. Its method views distinguish frequent work from spikes, and its author-defined selections support repeat investigations. Apply that distinction to Sea Power using elapsed mission time as the workload clock. [Dubs Performance Analyzer guide](https://github.com/Dubwise56/Dubs-Performance-Analyzer/blob/develop/README.md)

SPT ModProfiler times Unity callbacks, Harmony patch bodies, and state-machine steps. Its broad ranking helps find an unexpected suspect. Its headless capture, periodic exports, callback-growth indicator, and frame-start hook provide precedents for the companion. Preserve its practice of reporting failed probes and when a method entered coverage. Sea Power supplies its own method catalog, thresholds and budgets. [SPT ModProfiler v1.4.0](https://github.com/maschine34675/ModProfiler/blob/v1.4.0/README.md)
