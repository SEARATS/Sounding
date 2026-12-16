# Sea Power: Sounding architecture overview

Sounding is a proposed in-process profiler for Sea Power. A mod author can use a slow frame as the starting point for three questions. What was the simulation doing? Which measured calls ran during that interval? How much of the frame can those calls explain? Sounding answers from one capture that the live overlay, review panel, and offline reader can all interpret. The development specification defines the measurements, operating limits, file formats, and release criteria. [Development specification](performance-analyzer-design.md)

The plugin entry point initializes the arm shortcut and uses Keel’s public UI state to gate its startup registration check and input. A successful arm now opens a capture on the session clock. The plain .NET fixtures exercise that lifecycle, replay its timeline, and inspect the staged package. The components and data flows below describe the planned profiler. [Build guide](../building.md)

## Components and ownership

```mermaid
flowchart LR
    Game["Sea Power, Unity, and host counters"] --> Providers["Measurement providers"]
    Loader["Keel, BepInEx, and Harmony registrations"] --> Catalog["Mod and method catalog"]
    UI["In-game controls"] --> Control["Capture controller"]
    Rig["Automation or CLI"] --> Client["Sounding.Client"]
    Client --> Filesystem["Opt-in External Control"]
    Filesystem --> Control
    Control --> Snapshot["Session and request-specific results"]
    Control -->|arm| Providers
    Control -->|enable detail| Probes["Selected method probes"]
    Catalog -->|method keys| Probes
    Providers --> History["Capture buffers"]
    Probes --> History
    History --> Accounting["Frame and method accounting"]
    Catalog -->|identities and coverage| Accounting
    Accounting --> Live["Live views"]
    Control -->|freeze| Frozen["Sealed capture"]
    Accounting -->|records and catalog revision| Frozen
    Frozen --> Review["Review and comparison"]
    Frozen --> Writer["Paced background writer"]
    Accounting -->|sealed checkpoint| Writer
    Writer --> Files["Published ZIP, directory, or checkpoint"]
    Review --> Notes["Optional shared annotations"]
    Files -->|reopen| Review
```

| Component | What it owns | What other components receive |
|---|---|---|
| Plugin entry point and adapters | The loader connection, player-loop hook, game bindings, and counter handles. | Startup readiness, a description of available measurements, and providers the controller can arm. |
| Catalog and instrumentation | The association between a loaded method and its possible mod owners, plus the probes installed for this capture. | Stable method keys, a catalog revision, and a record of which methods had coverage. |
| Capture controller | Recording policy, the active or frozen capture, and its lifetime. | One command interface for the panel and rig, plus a capture ID that survives view changes. |
| Providers and probes | Frame boundaries, mission and memory readings, and timed invocations on their executing threads. | Timestamped values and spans that can be interpreted without holding a live game object. |
| Accounting | The association between a frame, the spans that overlap it, and the catalog in effect at the time. | The same frame times and mod contributions for live display, frozen review, and export. |
| Views, writer, and reader | Window state, file publication, and reconstruction of completed captures, respectively. | Independent ways to inspect the same recording. Sampling continues while a panel is closed or a checkpoint is being written. |

The capture model depends on ordinary .NET values. Unity, Noesis, Keel, and HarmonyX enter through the components that use them. This permits a test assembly to replay a known sequence of frames and calls through the same accounting used in the game. It also lets someone open a capture without installing the mods that produced it.

**Milestone 1.** Enabling Sounding creates a session GUID and pairs a UTC anchor with a monotonic `Stopwatch` origin and frequency. Each accepted arm creates a capture GUID, advances the session’s generation, and starts segment 1. A new segment retains the capture and generation. Its start tick and identity stay valid after disarm or re-arm. The current shortcut reads the capture clock on arm, and idle frames leave it untouched. The export conversion rounds elapsed time down to whole microseconds from the session origin across all captures and segments. [Replay the capture timeline](../building.md#replay-the-capture-timeline)

Arming reserves fixed-size buffers for frame intervals, one-second memory samples, one-minute trends, GPU observations, and markers. Providers submit observations in timestamp order on the main thread. Frames belong to the minute in which they end, and a new segment starts a fresh series of minute buckets. Memory samples hold managed, engine, and process readings along with collection counts. Each nonnegative measurement or missing reason occupies one 64-bit slot. A capture owns one-sample Unity recorders. The reader drains each recorder into a reusable list and checks that it is still running. This distinguishes a missing update from an unchanged reading. For floating-point nanosecond sources, the reader checks the range before rounding to whole nanoseconds. The GPU history holds up to 4,096 observations by receipt time, independent of frame IDs. [Counter checks](../building.md#check-counter-availability) The heartbeat installs after Unity’s TimeUpdate and uses the plugin’s Update if the node fails to run. The first edge seeds the interval. A switch or missing frame starts a new segment, marks the gap, and seeds again. A 512-entry ring retains the latest bookmarks and gap markers and counts overwrites.

The first interval lasting at least 50 ms sets the trigger at its end. The history protects intervals overlapping the preceding ten seconds and accepts completed frames through the two-second deadline. Further hitches are reported without extending the tail. Rolling overwrites, an incomplete stretch of prehistory, and incoming frames dropped from a full protected buffer have separate accounting. Trend totals still include those dropped raw frames. [Replay bounded history](../building.md#replay-bounded-history)

## Session and capture identity

**Current recorder.** The plugin assigns a fresh GUID on enable. Before the first arm starts sampling, the recorder reconciles installation state and imported history, reserves a session number under an exclusive lock, and assigns a fresh capture GUID. It exposes the session reference after successful setup. Each later arm uses the same session reference and the next capture number. The recorder preserves the GUIDs and short reference across segments, frozen review, and export retries. Returning to Idle clears the current capture. GUIDs remain authoritative. [Offline checks](../building.md#check-session-and-capture-identities)

If persistence is unsafe, manual recording keeps a visible temporary reference for the rest of the session. The automated recorder entry point reports the failure. The current writer still publishes GUID-only identities. [Allocation and recovery](recording.md) · [Storage](storage.md)

**Current development build.** [External Control publication](../building.md#check-the-external-control-handshake) is opt-in. The game thread copies recorder values on meaningful changes. One background worker owns the installation lock and publishes the latest complete snapshot. It retries a transient failure after five seconds. Teardown joins the worker, retires only its matching file, and releases the lock last.

The worker polls the request slot and publishes progress before releasing the slot. The game thread rechecks the revision, target, deadline, and owner before applying a mutation. Manual Control and External Control share the recorder. Inspection stays available during publication. A confirmed manual takeover transfers ownership in one direction. [Controlled verification only](../building.md#check-shared-command-execution).

The game thread keeps the active mutation and the last accepted result until the next accepted mutation or session teardown. It records a well-sequenced refusal separately. Observations, failed acknowledgements, and reply consumption leave the accepted result intact. The worker releases only the inspected request, writes replies without overwriting an existing file, and runs bounded cleanup at startup and every 15 minutes. The Windows player uses file handles on Windows and under Proton. [Recovery examples](../guides/integrators.md#recover-a-mutation)

**Planned integration.** The client will preserve controller identity and pending mutations outside the game and manage retries and request-specific locks. Keep these files outside the capture root. [Protocol](external-control.md) · [Wire format](wire-format.md)

## How Sounding attaches to a running game

Keel starts Sounding as an optional BepInEx plugin from its Workshop item. Sounding waits for game startup before inspecting loaded modules and patch registrations. Keel provides loader identities and startup facts. BepInEx and Harmony help establish what code is present and where it runs. The catalog connects those accounts. For example, a Workshop file identifies what the author distributed, while the loaded module identifies the method body that actually executed. Several registrations can lead to the same body, and one DLL can contain several plugins. Recording ownership evidence once in the catalog lets every view give the same answer, including an unresolved owner. The proposed Keel diagnostics snapshot can improve that evidence when available. [Runtime integration](performance-analyzer-design.md#runtime-and-integration-boundaries) · [Keel interoperability](performance-analyzer-design.md#keel-interoperability)

Windows and Linux through Proton use the same plugin. The Sea Power adapter binds mission data for a recognized game build. Engine and platform providers identify counters they can interpret on the running system. Each publishes its source and availability to the capture. The recorder attaches verified mission readings to frame intervals and keeps GPU timings in a separate series by receipt time. Frame timing continues when an optional provider fails. Windows is the reference environment, and Proton configurations require their own qualification. [Platform capabilities](performance-analyzer-design.md#windows-and-linux-through-proton)

### Cost of leaving Sounding installed

**Historical startup path.** After startup discovery, an ordinary idle frame checks the arm shortcut. Sounding checks focus when all shortcut keys are down. On the press edge it reads the available Keel report state in `LateUpdate`, after Keel handles input. A known legacy Keel binding lasts for the enabled session. If Keel has yet to load, the next shortcut retries the lookup. While modern startup is pending, automatic readiness checks are spaced at least 250 ms apart. A shortcut can request a fresh check immediately.

In the phase 1.1 retail test with Keel 0.8.0, a single loaded-assembly search on the main thread took a median 0.545 ms on Windows and 0.547 ms on Ubuntu with GE-Proton11-16. Both players had 234 loaded assemblies. Caching the result removes this search from subsequent legacy shortcuts. With Keel 0.9.0, the revised focused idle callback took about 51 ns per call on each rig, measured in 120 warmed batches of 1,024 calls at the main menu. Whole-game pacing and unfocused callback cost remain unmeasured. [Performance regression checks](../building.md#test-for-performance-regressions)

**Current startup.** On the first `LateUpdate` after enable, Sounding resolves Keel once, checks its version (0.9.0 or newer), and binds the public UI state API. A missing or incompatible API leaves Sounding inactive until a new enable. While waiting for readiness, automatic polls are at least 250 ms apart. Discovery runs once when startup is complete and the report is closed. After discovery, only a focused input edge or queued action requests a snapshot. Disabled External Control creates no worker or control files. [Startup acceptance](recording-tasks.md)

The capture owns its heartbeat, counter handles, and sample buffers. Idle and Frozen still need controls. Exercise a long idle interval and a re-arm to check that capture work stops and registrations do not accumulate. Later, let hidden views skip content refresh, hand sealed data to the writer, and resolve method identities when the catalog changes. Each of these choices keeps work off the frame or probe that supplied the data. [Capture cleanup and budgets](performance-analyzer-design.md#probe-and-recorder-cleanup)

## How a frame acquires mod timings

**Arming establishes the recording context.** A command from the panel or the rig reaches the same controller. It opens a capture in the current game session and associates it with the available providers and catalog revision. Global recording starts with frame boundaries and counters. When detail is enabled, the instrumentation component selects methods from the catalog and installs timing probes. A later rescan can change coverage. Earlier records retain the identities and coverage that applied when they were collected. [Capture controls](performance-analyzer-design.md#capture-controls-and-failure-behavior) · [Method discovery and selection](performance-analyzer-design.md#timing-mod-code-and-assigning-ownership)

**Providers and probes meet on a common clock.** The player-loop heartbeat closes an observed frame interval. On each measured call, a probe uses its thread’s invocation stack to associate entry and exit with the method, its parent, and the capture generation. The callback publishes numeric records to a bounded buffer. Resolving plugin names, composing the display, and writing files happen elsewhere. Frame and memory acquisition can continue when method detail exceeds capacity. Accounting carries any resulting gap into the affected breakdown. [Frame boundaries](performance-analyzer-design.md#frames-and-simulation) · [Retention and probe limits](performance-analyzer-design.md#capture-budgets-and-hot-path-requirements)

**Accounting builds the frame seen by the author.** Consider a 54 ms frame in which the only measured main-thread callback took 14 ms, including 5 ms in a measured helper. The heartbeat supplies the 54 ms interval. The probes supply the nested spans. The catalog supplies the owner of each method. Together they let the panel show 9 ms of observed self time for the outer call, 5 ms for the helper, and 40 ms outside those measured calls. A worker active at the same time appears on its own lane. The hitch remains visible even when the measured calls explain only part of it. [Timing and ownership rules](performance-analyzer-design.md#timing-mod-code-and-assigning-ownership)

Startup discovery queues a single scripts SHA-256 check. The matched adapter binds the static mission clock, compression, and pause signatures. The main thread reads them at frame boundaries while the mission scene is loaded. Achieved speed divides the change in mission seconds by real seconds since the first uninterrupted observation at the current setting. A pause, missing reading, changed request, or gap resets this baseline. A scene change or clock reset also starts a segment. [Clock checks](../building.md#check-the-mission-clock)

Mission and memory providers use this same timeline at their own sampling cadence. Mission markers let the reviewer compare like phases of play or align successive returns to the menu. A change of clock source or game context starts a segment so analysis can recognize the boundary. The reader can then use the session, capture, segment, and coverage identities to decide which observations belong together. [Simulation measurements](performance-analyzer-design.md#frames-and-simulation) · [Memory and callback trends](performance-analyzer-design.md#memory-trends-and-leak-investigation)

## How views share a capture

The [statistics reducer](../building.md#reduce-a-recording) reads the same ordered history interface during recording and after Stop. Each consumer owns its scratch array. A reduction sorts copied durations on demand and keeps no reference to the source. The [initial view model](../building.md#check-the-capture-view-model) schedules visible content together at most four times per second. It computes FPS over the current segment’s last second and retains the maximum observed duration per graph column. The visible overlay computes each five-second median and maximum from the valid observations in that graph, using reusable scratch arrays. Each graph scales independently. The [clock check](../building.md#check-gpu-clock-precision) runs once at attachment. On affected Wine adapters the plot skips the GPU series, and the manifest flags the raw observations for diagnostic use only. Review remembers the capture ID and frame number, so it can look up the selection without holding the history buffers. The [native windows](../../src/Sounding/NativeWindows.cs) publish indicator, overlay, and panel content through Noesis. Button events queue the displayed capture ID for a fresh focus and Keel input check in LateUpdate. The [panel](../../src/Sounding/CapturePanel.cs) passes the selected number to the writer. Catalog browsing, thread lanes, and method breakdown are planned. The controller owns capture state, and the review model owns the selected frame. A window can be hidden or rebuilt while the recorder continues. The rig uses the same controller with all panels closed. [Overlay behavior](performance-analyzer-design.md#compact-live-overlay) · [Rig command protocol](performance-analyzer-design.md#headless-capture-and-periodic-exports)

Each independent view has a stable identity and can bind its content to a native game window. Alternative Game Interface can manage a recognized window’s placement. Sea Power Pop-Out can rebuild eligible content in another host, where it reconnects to the same selection and capture. The active host manages the window, and Sounding provides in-game placement when that facility is unavailable. The host item stays the same when Pop-Out transfers it. The new presenter binds a fresh visual after the old one unloads. A refresh between presenters skips that view. If the destination still has no visual on the following refresh, Sounding retires the hosted item and reopens the view in-game. Monitor loss bypasses that wait. Measurement, export, and selection live outside the visual tree. [Placement and compatibility requirements for all views](performance-analyzer-design.md#window-placement-and-ui-mod-compatibility)

## Who owns a frozen capture

**M1 writer.** The frozen capture carries the session clock’s origin, tick frequency, and UTC anchor. The writer combines that anchor with the capture start offset for the [UTC directory prefix](../building.md#publish-a-baseline-capture). A reader checks the prefix when present and can translate recorded ticks after unload without holding the live clock provider.

The current controller owns sampling registrations for one generation. A provider registers each acquisition during arm. Cancel and failed setup unwind the acquisitions in reverse order. At a cutoff the controller seals the history and detaches registrations before publishing Frozen. A failed detachment stays pending for retry, and callbacks from that generation can no longer record. On cleanup, Sounding removes only its own callback node from the current loop. If another mod added children beneath it, they take its place in their original order. The arm shortcut preserves a retained capture. Separate [keyboard controls](../building.md#check-the-frame-heartbeat-and-controls) mark, stop, or explicitly discard it.

Manual freeze and freeze-on-hitch share the two-second tail. A heartbeat at the deadline can record its frame and a due memory sample. If the next heartbeat arrives late, or the source falls silent, the controller seals at the original deadline. Stop can seal earlier. Review reads the frozen history directly. Each export attempt borrows its own read-only reference, which the writer returns on success or failure. Finish requires successful publication. Discard requires confirmation for unsaved data. Both release only the named frozen capture. [Replay capture controls](../building.md#replay-capture-controls)

Continuous-mode hitch markers and periodic summaries are planned for phase 2.2. When detailed probes land, they must drain in-flight calls within a bounded wait, mark unfinished calls as truncated, and retire their capture-owned registrations at cutoff. [Probe and recorder cleanup](performance-analyzer-design.md#probe-and-recorder-cleanup)

**Planned release rules.** Closing Review preserves the capture. Finish requires a published final recording and resolved edits. Confirm Discard to abandon unsaved frozen data. Block both during final writing. A failed publication keeps the data and its owner available for retry. Teardown waits for remaining readers. [Frozen lifetime](performance-analyzer-design.md#frozen-capture-lifetime) · [Controls](controls.md)

The [baseline writer](../building.md#publish-a-baseline-capture) borrows the frozen history, writes to a fresh sibling staging directory, closes each stream, and publishes by directory rename. The worker releases its reference before signaling completion. Canceling a wait cannot release the worker’s data. A failed attempt keeps the original recording available for retry, even when cleanup also fails. The [offline reader](../building.md#reopen-a-capture-offline) opens completed capture directories by ID. It reads schema 1 by column name, tolerates additive fields, verifies timestamps and retained counts, and checks the summary against the exact tick durations. The manifest can preserve a selected frame by ID across ring wrap. Comparison can then match methods across runs and check whether the workloads, environments, and metric definitions support a meaningful difference. The same boundary gives offline tests a route from a synthetic event through accounting and export to a reopened frame. [Capture format](performance-analyzer-design.md#capture-format-and-external-tools) · [Comparison and acceptance](performance-analyzer-design.md#comparison-and-acceptance)

For v1, pace aggregate writes across recording, control, and diagnostics. The default final ZIP and the equivalent directory use schema 2.0. Review annotations stay beside the original recording. Checkpoints have independent cutoffs and integrity checks. [Capture format](performance-analyzer-design.md#capture-format-and-external-tools) · [Writer limits](cli.md#31--exported-capability-reports-and-v1-io-acceptance)
