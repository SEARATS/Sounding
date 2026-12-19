# UI compatibility, investigations, and instrumentation costs

**Planned v1 behavior and acceptance criteria.** These assignments extend Milestone 3 and carry qualification into Milestone 4. A feasibility study can establish that an approach is unsuitable. It does not authorize production work.

[Design index](README.md) · [Implementation order](../implementation-plan.md) · [Planned checks](../verification/planned-tests.md) · [Tested baseline](../verification/milestone-1.md)

- [161 · Keel as the only required mod dependency](#161--keel-as-the-only-required-mod-dependency) · [#45](https://github.com/SEARATS/sp-sounding/issues/45) · [#64](https://github.com/SEARATS/sp-sounding/issues/64)
- [162 · Phase 3.3.1 — Align Sounding with Sea Power’s native UI](#162--phase-331--align-sounding-with-sea-powers-native-ui) · [#94](https://github.com/SEARATS/sp-sounding/issues/94) · [#116](https://github.com/SEARATS/sp-sounding/issues/116) · [#117](https://github.com/SEARATS/sp-sounding/issues/117) · [#118](https://github.com/SEARATS/sp-sounding/issues/118)
- [163 · Sea Power CLI interoperability investigation](#163--sea-power-cli-interoperability-investigation) · [#119](https://github.com/SEARATS/sp-sounding/issues/119)
- [164 · Task 3.4d — Investigate Sea Power CLI interoperability and integration](#164--task-34d--investigate-sea-power-cli-interoperability-and-integration) · [#119](https://github.com/SEARATS/sp-sounding/issues/119)
- [165 · Task 3.2d — Investigate bounded-memory approximate percentiles](#165--task-32d--investigate-bounded-memory-approximate-percentiles) · [#115](https://github.com/SEARATS/sp-sounding/issues/115)
- [166 · Task 3.4c — I/O qualification at maximum instrumentation](#166--task-34c--io-qualification-at-maximum-instrumentation) · [#44](https://github.com/SEARATS/sp-sounding/issues/44) · [#48](https://github.com/SEARATS/sp-sounding/issues/48) · [#52](https://github.com/SEARATS/sp-sounding/issues/52)
- [167 · Method and caller analysis](#167--method-and-caller-analysis) · [3.4](https://github.com/SEARATS/sp-sounding/issues/49) · [4.2g](https://github.com/SEARATS/sp-sounding/issues/188) · [4.3d](https://github.com/SEARATS/sp-sounding/issues/189)

## 161 · Keel as the only required mod dependency

1. **Player requirements.** Keel **0.9.0 or newer** remains the only mod players must install alongside Sounding. Keep Keel as the sole Workshop dependency and follow the compatibility policy in [§02](recording.md#02--keel-plugin-identity-and-terminology). Neither Rigging nor a separate Controls & Settings item is required.
2. **UI construction.** Use sp-controls by default in the single production UI. Use direct Noesis and Sea Power APIs for specialized visuals, compatibility, or measured performance needs. Migrate the existing views in [#117](https://github.com/SEARATS/sp-sounding/issues/117). Keep graphs, command dispatch, and model state in Sounding.
3. **Delivery.** In #117, [bundle](client-tasks.md#152--combined-sounding-distribution) the unchanged [sp-controls v0.4.0](https://github.com/SEARATS/sp-controls/releases/tag/v0.4.0) DLL alongside `Sounding.dll`. Sounding keeps its own settings. No upstream change is required.

### Designing for shared controls

Use the [public helpers](https://github.com/SEARATS/sp-controls/blob/424b68f38239a36d68f9bc6a4fba60dd99281a2a/src/UI/catalogue.md) directly in views. Factor out repeated combinations, such as a labeled field with validation. Keep assembly selection, version checks, and startup handling out of individual views. Avoid wrapping every widget or implementing a second provider.

Look for existing support first. For example, [`SyncSelection`](https://github.com/SEARATS/sp-controls/blob/424b68f38239a36d68f9bc6a4fba60dd99281a2a/src/UI/LiveCollections.cs#L7-L19) can preserve selection by key as rows change. Sounding decides which frame to select after a hitch.

When a gap affects other mods, consider a small, backward-compatible contribution to the project that owns the behavior. Include a second mod’s use case, a minimal example, and a regression test. One candidate is letting mods use widgets without triggering settings discovery, while preserving registration for mods that use settings. Keep a working local solution until a compatible release is available. Coordinate upstream only with authorization.

Revisit delivery when a released version of Keel or [Rigging](https://github.com/struckl/SeaPowerRigging) exposes compatible public controls. Verify which assembly loads on a clean install, after an upgrade with a stale copy, and alongside a separately installed copy. Requiring Rigging or raising the Keel minimum needs a separate compatibility decision.

## 162 · Phase 3.3.1 — Align Sounding with Sea Power’s native UI

Add phase **3.3.1** to Milestone 3 between phases 3.3 and 3.4. At the start of 3.3, check whether Keel provides usable public controls under §161. Carry that finding into 3.3.1a. Complete the UI work before the ranking and method views in 3.4 so subsequent Milestone 3 and 4 views can follow the same approach. The existing 31 Milestone 2 tasks and their numbering are unchanged.

### Phase 3.3 entry finding

At [#46](https://github.com/SEARATS/sp-sounding/issues/46) pickup, Keel's latest release was [v0.9.0](https://github.com/SEARATS/sp-rats-keel/releases/tag/v0.9.0). Its [public API](https://github.com/SEARATS/sp-rats-keel/blob/v0.9.0/src/SeaPowerKeel/Keel.cs) and the [current main API](https://github.com/SEARATS/sp-rats-keel/blob/d2f2f38d91fcca4dd993afaea452c66347dfe1ac/src/SeaPowerKeel/Keel.cs) exposed startup and report controls, with no UI building controls. The [loader project](https://github.com/SEARATS/sp-rats-keel/blob/d2f2f38d91fcca4dd993afaea452c66347dfe1ac/src/SeaPowerKeel/SeaPowerKeel.csproj) had no sp-controls reference. [Controls & Settings](https://github.com/SEARATS/sp-controls/blob/775224e457b2a1c149c9f9e3e460f552739f3e60/src/Controls/README.md) documents its own installed assembly and Workshop dependency. This finding led [#116](https://github.com/SEARATS/sp-sounding/issues/116) to retain the existing Noesis styling under the original Keel-only rule.

| Task | Approved responsibility |
|---|---|
| 3.3.1a · Assess Keel integration | Record the phase 3.3 finding, the original selection, and the revised approach under §161. Distinguish a successful prototype from qualification of the bundled plugin. |
| 3.3.1a.1 · Integrate and qualify sp-controls | In [#202](https://github.com/SEARATS/sp-sounding/issues/202), test the pinned DLL with one representative control. Record the integration and performance decisions before migrating existing views. |
| 3.3.1b · Apply the selected styling | Apply the chosen approach across existing Sounding views. Align typography, colors, borders, spacing, visual hierarchy, buttons, tabs, tables, inputs, and tooltips with Sea Power. Preserve specialized graphs, performance visualizations, and existing behavior. |
| 3.3.1c · Verify the integrated UI | Verify appearance, readability, usability, compatibility, and performance on Windows and Ubuntu/Proton. Cover placement, focus, input, click-through, window transfer where applicable, recovery, and the shared display refresh budget. Record versions, findings, and limitations for the final 4.3b qualification. |

### 3.3.1a decision · Keep Noesis

[PR #201](https://github.com/SEARATS/sp-sounding/pull/201) retained Sounding’s [existing Noesis windows](../../src/Sounding/NativeWindows.cs). The original rule permitted a prototype only if Keel exposed suitable public controls. The [revised plan](#using-sp-controls-in-sounding) allowed the separate #202 qualification.

On 18 December 2026, the latest Keel release was [v0.9.0](https://github.com/SEARATS/sp-rats-keel/tree/132e2876a92e04e6bf3cd6d475ceec0e36fb78cb). The loader C# sources matched [main](https://github.com/SEARATS/sp-rats-keel/tree/d2f2f38d91fcca4dd993afaea452c66347dfe1ac/src/SeaPowerKeel). [GetUiState](https://github.com/SEARATS/sp-rats-keel/blob/d2f2f38d91fcca4dd993afaea452c66347dfe1ac/src/SeaPowerKeel/Keel.cs#L50-L55) supplies [plain state](https://github.com/SEARATS/sp-rats-keel/blob/d2f2f38d91fcca4dd993afaea452c66347dfe1ac/src/SeaPowerKeel/KeelUiState.cs) for startup and report input gating. The loader’s own [Noesis options and rows](https://github.com/SEARATS/sp-rats-keel/blob/d2f2f38d91fcca4dd993afaea452c66347dfe1ac/src/SeaPowerKeel/UI/KeelOptions.cs) are internal.

The [Controls project](https://github.com/SEARATS/sp-controls/blob/775224e457b2a1c149c9f9e3e460f552739f3e60/src/Controls/Controls.csproj) builds the widgets separately. Its [documented installation](https://github.com/SEARATS/sp-controls/blob/424b68f38239a36d68f9bc6a4fba60dd99281a2a/src/Controls/README.md) uses a separate Workshop item.

### Using sp-controls in Sounding

The [#202](https://github.com/SEARATS/sp-sounding/issues/202) qualification tested one Hide button from the public API. The build reference and bundled copy both matched the published v0.4.0 SHA-256 `3d24a34a08ab0688f711721a533708c248095b29f065def8d4800e93283bf15f`.

In an isolated **0.3.11.2** trial, Keel loaded the bundled Controls & Settings 0.4.0 before Sounding on Windows and Ubuntu/Proton. One `NativeUi.Button` hid the panel, the overlay stayed visible, and reopening restored the Phases tab. The trial covered only this interaction on the default UI. The [accepted baseline](../verification/milestone-3.md#331a--keel-controls-assessment) remains **0.3.11.1**.

**Approved for #117.** Use sp-controls v0.4.0 for Sounding’s UI. The decision uses the [shared dependency comparison](../verification/milestone-3.md#when-another-mod-loads-controls-first) and accepts the measured extra startup work once per game launch for players who would otherwise run without Controls. The current five-file build still uses direct Noesis. Preview qualification remains open.

**Introducing Controls.** [Matched startup measurements](../verification/recording-checks.md#measuring-the-preview-ui) exceeded 2× in all four comparisons. Each timing is the median of three starts in milliseconds. Totals include Keel preparation and startup for both plugins where applicable, plus Sounding’s active initialization through discovery and input readiness.

| Default UI, main menu | Direct 0.3.11.1 | Bundled 0.3.12.1 | Ratio |
|---|---:|---:|---:|
| Windows, cold | 97.1 | 3,674.9 | 37.85× |
| Windows, warm | 103.2 | 3,757.3 | 36.42× |
| Ubuntu/Proton, cold | 133.5 | 3,857.7 | 28.91× |
| Ubuntu/Proton, warm | 128.5 | 4,122.4 | 32.07× |

Cold runs started a new player with a fresh BepInEx cache and Sounding deployment. Warm runs restarted the same deployment. OS and shader caches were left alone. These are package timings on Sea Power 0.9.3-261116 with Keel 0.9.0 and neither optional UI mod.

**When another mod already loads Controls**, the [matched retest](../verification/milestone-3.md#when-another-mod-loads-controls-first) measured median differences from −66 to +258 ms. All four startup comparisons passed with the shared cost included on both sides. Panel opening passed the relative response check on both platforms. Both builds missed the 100 ms feedback target on Proton. The target miss alone does not disqualify the bundle.

**Responsiveness remains open.** On the five-file **0.3.12.2** fallback, the guest display showed overlay feedback at p95 in 293 ms on Windows and 281 ms on Proton. Both miss the 100 ms target. The Windows baseline also missed it. Proton occasionally showed the result without a sampled press. These measurements include input and display latency. In [#117](https://github.com/SEARATS/sp-sounding/issues/117), check feedback independently of data refresh, repeat the matched actions, and distinguish a missed press frame from a slow result. Keep the [preview checks](#preview-decision-for-bundled-controls) open through #118 and #52.

The [Controls plugin](https://github.com/SEARATS/sp-controls/blob/424b68f38239a36d68f9bc6a4fba60dd99281a2a/src/Controls/Plugin.cs) discovers settings providers and can patch other mods. Sounding [may use and redistribute the compiled DLL](recording.md#11--release-scope-and-deferred-features). In #117, use the same pinned bytes for the build reference and staged DLL. Update package tests, notices, and installation instructions together. Verify game compatibility, one active image, and one settings registration for the other mod. Check both load orders and failure diagnostics. Keep both CLI executables independent.

For [#117](https://github.com/SEARATS/sp-sounding/issues/117), apply [§161](#161--keel-as-the-only-required-mod-dependency) to the existing views. Keep the specialized graphs, keyboard and mouse controls, and model state across presenter changes. Retain the [shared refresh schedule](../../src/Sounding/CaptureViews.cs) so adding a visible view does not add another refresh loop. Compare matched workloads before claiming a cost difference. [#118](https://github.com/SEARATS/sp-sounding/issues/118) owns the four configurations on each platform, including host transfer and recovery.

### Preview decision for bundled controls

Keep the invitation-only Milestone 3 preview on the [existing schedule](../preview-schedule.md#first-preview-checklist). Either of two independent blockers rules out the bundled UI for that preview.

1. **Integration.** A substantial problem remains unresolved. Examples include startup failure, competing DLLs, interference with another mod, or incorrect attribution.
2. **Performance.** Exceeding any limit in the table on either platform in a required configuration blocks the bundle. Compare like actions with direct Noesis under the same conditions.

| Measure | Block the bundle when |
|---|---|
| Sounding startup | Median time exceeds **2×** the matched direct Noesis baseline, cold or warm, with the same external Controls installation on both sides. |
| UI response | For any representative action, the median or 95th percentile (p95) exceeds **1.5×** the corresponding baseline statistic. Check time to visible feedback and time to a usable result separately. |
| Completion and progress | Routine completion p95 exceeds **1 second**, or a longer operation lacks visible status by **1 second** or ongoing progress beyond **10 seconds**. |

**Startup scope.** Also test a Keel-only installation and disclose the full difference against direct Noesis without Controls. Approval covers the [measured cost of introducing v0.4.0](#using-sp-controls-in-sounding) on that installation. Investigate further regressions separately. A different release needs a new assessment.

**First visible feedback.** Aim for **100 ms at p95** on either UI. Record and investigate misses, including delays shared by both builds. Missing this target alone blocks neither framework selection nor the preview. The **1.5×** rule still applies to both median and p95 feedback, even below 100 ms. A dropped action is a functional failure.

The target and the completion and progress limits adapt [Nielsen Norman Group’s response-time guidance](https://www.nngroup.com/articles/response-times-3-important-limits/) to Sounding. A press should visibly register independently of the four-per-second data refresh. A value exactly at a limit passes that limit.

[Measure the selected build](../verification/recording-checks.md#measuring-the-preview-ui) in [#202](https://github.com/SEARATS/sp-sounding/issues/202) before migration, after styling in #117, across the #118 matrix, and on the exact #52 preview candidate. Fix and repeat affected checks. If either blocker persists or evidence remains insufficient for the preview, use the direct Noesis UI without `Controls.dll`. Keep one production UI. Recheck the actual fallback package, affected configurations, investigation, and guide. Withhold invitations if the selected build still fails the preview checks.

### Compatibility and scope

Players must be able to use Sounding with Keel alone. Verify [retail compatibility](performance-analyzer-design.md#comparison-and-acceptance) on both platforms with the same Sounding package in every configuration.

| Configuration | Alternative Game Interface | Pop-Out |
|---|---|---|
| Baseline | Absent | Absent |
| Alternative Game Interface alone | Present | Absent |
| Pop-Out alone | Absent | Present |
| Both UI mods | Present | Present |

Phase 4.3 retains final qualification of all shipped views.

## 163 · Sea Power CLI interoperability investigation

Expand the existing Milestone 3 investigation under §10. **The interoperability architecture remains open.** The intended command form, `seapower-cli sounding …`, describes the user experience. It leaves the integration mechanism, discovery method, and capability reporting undecided. Direct use of `Sounding.Client` is a candidate to evaluate.

Before Milestone 4, record the feasibility decision and the evidence behind it. The investigation must address the following questions.

1. How would [Sea Power CLI](https://github.com/SEARATS/sp-cli) work with Sounding? Describe how commands and results would pass between them and which component would handle each responsibility. Preserve Sea Power CLI’s existing ownership of game and scenario automation.
2. How would Sea Power CLI discover Sounding, determine whether it is available, and learn which capabilities it supports? Distinguish an absent installation, an unavailable live session, an incompatible version, and an unsupported capability. Decide how to report each case.
3. What changes would each repository need? Identify proposed enhancements to `sp-cli`, Sounding, and `Sounding.Client` where applicable. For each change, record the owning repository, proposed maintainer responsibility, prerequisites, implementation order, compatibility requirements, and observable acceptance criteria.

If feasible, demonstrate the proposed architecture with a working prototype, record the selected approach and rationale, and identify the coordinated work needed for integration and qualification before phase 4.3. If infeasible, document the blockers and retain the independent Sounding workflow. Coordinate with other maintainers only with explicit project owner approval.

Keep integration optional for players. Keel remains the only separately required mod under §161. Neither Sea Power CLI nor its game bridge is required to use Sounding. Milestone 2 scope and §152 distribution remain unchanged.

## 164 · Task 3.4d — Investigate Sea Power CLI interoperability and integration

Track the investigation in §§10 and 163 under **3.4d** within Milestone 3 phase **3.4 · Deliver ranking, drill-down, and hitch attribution**. The independent investigation keeps its prerequisites while [§167](#167--method-and-caller-analysis) adds three steps between 3.4a and 3.4b.

- **Scheduling.** Start 3.4d alongside 3.4a once their shared prerequisites are complete. These are phases 3.2, 3.3, and 3.3.1 under §162. The investigation and the ranking work can proceed independently. Neither requires the other to finish first.
- **Deliverables.** Record the architecture decision, feasibility assessment, and supporting evidence under §163. Address discovery, availability, and supported capabilities. Propose the implementation tasks needed in both repositories, including ownership, prerequisites, sequencing, compatibility requirements, and acceptance criteria. Demonstrate a working prototype if feasible.
- **Milestone exit.** Complete 3.4d before closing Milestone 3. A finding that integration is infeasible satisfies the task when the evidence, approaches considered, and blockers are documented. Preserve the independent Sounding workflow in that case.
- **Scope.** Production integration and qualification remain conditional on feasibility and coordination in Milestone 4 before phase 4.3. The architecture remains open until 3.4d. Section 152 continues to govern distribution. Check both projects for overlapping work at pickup. Obtain project owner approval before contacting maintainers or opening issues in another repository.

## 165 · Task 3.2d — Investigate bounded-memory approximate percentiles

Assign the long-phase percentile investigation in §20 to **3.2d** within Milestone 3 phase **3.2 · Time invocations and account for measured work**.

- **Scheduling.** Start alongside 3.2a after phase 3.1. Use the exact statistical accounting established by 2.2.1b under §137 as the reference. The investigation can proceed independently of 3.2a–c.
- **Accuracy.** Compare approximate p50, p95, and p99 frame times with exact nearest-rank results for the same full set of observations. Use steady and hitch-heavy workloads long enough to exceed raw retention. Retain the complete reference data in the verification fixture so a retained-window percentile cannot be mistaken for the full-phase result.
- **Cost.** Measure recording overhead and memory use, including the maximum of 256 phase records per capture. Record the error at each percentile and explain how estimated results would be labeled.
- **Completion.** Document the evidence and the decision on whether to pursue an estimator. A supported decision against implementation completes the task. A favorable finding alone does not authorize production implementation. Preserve the exact, retained-window, and unavailable results under §20 unless a separate decision changes them.

### Long-phase percentile decision

Keep the [current reporting rules](controls.md#20--phase-statistical-accounting). A histogram would recover useful context when the last few seconds look much better than the rest of a phase. The [fixture](../../tests/Sounding.Tests/PercentileStudy.cs) demonstrates the size of that difference. On the hitch-heavy input, p99 fell from 193.995 ms over the phase to 12.100 ms over the retained window. Both numbers are exact for their own samples.

Run `dotnet run --project tests/Sounding.Tests -c Release -- --percentiles`. Each synthetic phase contains 32,768 positive whole frames at 1 MHz. Seven raw windows of steady jitter or clustered stalls precede one quieter window. The fixture keeps all durations, runs the [phase reducer](../../src/Sounding/PhaseSnapshot.cs) on the complete history and the ordinary 4,096-frame ring separately, and cross-checks full ranks against a sorted copy. The two histograms consume every observation. Each reports the midpoint of the first bin whose cumulative count reaches ⌈pN⌉. Errors below are estimate minus full result in milliseconds.

| Input | Rank | Full | Retained | 1 ms bins | Error | 0.25 ms bins | Error |
|---|---|---:|---:|---:|---:|---:|---:|
| Steady | p50 | 16.543 | 12.050 | 16.500 | −0.043 | 16.625 | +0.082 |
| Steady | p95 | 17.315 | 12.096 | 17.500 | +0.185 | 17.375 | +0.060 |
| Steady | p99 | 17.383 | 12.100 | 17.500 | +0.117 | 17.375 | −0.008 |
| Hitch-heavy | p50 | 16.631 | 12.050 | 16.500 | −0.131 | 16.625 | −0.006 |
| Hitch-heavy | p95 | 81.308 | 12.096 | 81.500 | +0.192 | 81.375 | +0.067 |
| Hitch-heavy | p99 | 193.995 | 12.100 | 193.500 | −0.495 | 193.875 | −0.120 |

Each exclusive phase row uses 64-bit counts for the half-open bins from 0 to 256 ms and one overflow bin. At 256 phases the 257-counter layout needs 526,336 bytes, and the 1,025-counter layout needs 2,099,200 bytes. Including an independent capture row, .NET allocated 528,416 and 2,107,424 bytes respectively for the flat array. These are incremental costs. The recording loop updates only the capture and the innermost phase. Inclusive queries would have to combine compatible counts across descendants before reading a rank. The experiment excludes that reduction, snapshots, export, and recovery.

The timing baseline calls `FrameTotals.Add` twice per frame. The candidate also finds one bin and increments two counters. Each pass processes the same sequence eight times with one active leaf. After one warm-up per variant, nine pairs alternate which runs first. The figures are median **paired increases in ns/frame**. The full reference sort, ring preparation, allocation, array clearing, and rank queries are outside timing.

| Input | Bin width | Windows .NET 10 | Windows player | Proton player |
|---|---:|---:|---:|---:|
| Steady | 1 ms | 2.26 | 2.47 | 1.90 |
| Steady | 0.25 ms | 2.25 | 2.83 | 5.10 |
| Hitch-heavy | 1 ms | 4.05 | 2.12 | 2.86 |
| Hitch-heavy | 0.25 ms | 2.27 | 2.27 | 4.14 |

The .NET run allocated 24 bytes on the first baseline warm-up and zero in the measured loops. The retail observer replayed the synthetic inputs at main-menu startup using the packaged rank reducer and a separate copy of the timed loop. Both players matched all ranks and errors. Their allocation counters returned zero even for the table allocation, so retail allocations are unknown. Individual retail differences ranged from −6.22 to +11.83 ns/frame. These short, noisy measurements cannot establish game pacing or sustained overhead.

**Decision for [#115](https://github.com/SEARATS/sp-sounding/issues/115).** Do not pursue either layout now. Recording cost looks small in isolation. The coarser midpoint can move a value across the 60 FPS budget, and the finer layout roughly quadruples the storage. The worst absolute errors observed were 0.495 and 0.120 ms, within half a bin. Neither layout bounds the error once the rank reaches 256 ms. A separate boundary check put 255.999 ms in the last finite bin and withheld a midpoint at 256 ms. The extra state and the need to preserve scope and coverage through recording, recovery, and review outweigh the demonstrated benefit for these two synthetic inputs.

If reconsidered, show **Estimated full-phase p99 ≈ 193.875 ms** with the scope, sample count (32,768), method, bin width (0.25 ms), and interval [193.750, 194.000) ms. Use a lower bound of ≥256 ms for overflow. Keep exact budget and hitch counts independent. With incomplete input, withhold the full-phase estimate. Sounding continues to preserve completed exact ranks when possible, identify a retained window and its count separately, and mark missing full-phase ranks unavailable.

## 166 · Task 3.4c — I/O qualification at maximum instrumentation

Expand [3.4c](https://github.com/SEARATS/sp-sounding/issues/52) within phase 3.4. Keep the blind-suspect fixture and its acceptance criteria intact. Run a separate stress scenario on Windows and Ubuntu/Proton and report the results of each scenario independently in the same task. Preserve the existing sequence after 3.4b.

### Supporting evidence

- **3.2c** supplies evidence for detail buffer capacity, drops, and truncated calls from its existing limit checks.
- **3.3c** supplies evidence for reproducible whole-mod batches, the supported probe budget, and actual instrumentation coverage from its batch selection checks.
- **3.4c** uses that evidence to establish the workload and owns end-to-end verification of §31 on both platforms.

### Stress scenario and acceptance

1. Exercise maximum supported instrumentation with full detail buffers, high method invocation rates, and serialized method traces. Record actual probe coverage, call rates, and buffer use so the workload can be verified.
2. Apply every §31 write limit across all Sounding output, including overlapping activity, checkpoint publication, and final export. Check every rolling one-second and ten-second window. Report reads and physical device activity separately from application writes.
3. Verify zero direct file I/O in measured callbacks. Compare equivalent normal and `--verbose` CLI workloads. Verbosity must leave sampling frequency, instrumentation coverage, and persistent logging unchanged and must never enable per-invocation logging.
4. Verify bounded queues, counted checkpoint skips when the writer is busy, and complete final output. Check maximum supported exports against the 120-second default wait. Preserve retry and timeout behavior.
5. Record the §31 measurements on each platform, including throughput, operation frequency, write and flush latency, queue size, skipped checkpoints, export duration, memory use, dropped measurements, and frame pacing. Assess pacing independently of the write limits.

Phase 4.3 retains final release qualification under combined worst-case conditions, including slow storage and concurrent UI activity. No additional task or phase is required for the M3 stress scenario.

## 167 · Method and caller analysis

**Planned for phases 3.4, 4.2, and 4.3.** Start at a mod or hitch, follow the measured work through other mods, and reopen the same call. The [timing rules](performance-analyzer-design.md#timing-mod-code-and-assigning-ownership) and [detail limits](performance-analyzer-design.md#capture-budgets-and-hot-path-requirements) apply throughout. [Acceptance fixtures](../verification/planned-tests.md#method-and-caller-analysis)

### What the recording can prove

[3.2b](https://github.com/SEARATS/sp-sounding/issues/43) records a distinct invocation on its executing thread. Resolve it by capture, generation, thread, and a sequence that cannot alias a reused slot. Retain the measured parent reference, method key, applicable catalog revision, entry and exit ticks, and validity. A parent can belong to a different mod or catalog revision. Resolve each endpoint against its own evidence. Keep recursion levels distinct.

A measured parent is the nearest enclosing instrumented call. An intervening method might have no probe. Label that limitation even with no dropped events. Keep a known root separate from an unavailable parent. Never invent an edge from overlapping timestamps, a Harmony registration, a possible patch target, or a worker starting during another call. An iterator or async step ends when it returns. Do not charge suspended time or stitch stacks across threads.

[3.2c](https://github.com/SEARATS/sp-sounding/issues/44) must preserve explicit gaps on drops, truncation, overwrite, depth overflow, and late exits. Keep the 16 MiB detail pool, 32 thread slots, depth 64, and 256 selected bodies. Bound derived indexes and scratch space separately and measure their cost. No new per-call allocation, symbol lookup, formatting, logging, or I/O in measured callbacks. Reduce numeric records outside probes. Reuse the shared four-refresh-per-second budget, render only visible rows, and skip hidden view work.

### Method statistics and scope

[3.4a](https://github.com/SEARATS/sp-sounding/issues/50) passes the current capture, thread, frame or phase selection, and coverage to [3.4e](https://github.com/SEARATS/sp-sounding/issues/185). Keep the ranking denominator of complete covered frames, including zero-call frames. In Methods, show call count and valid sample count. For both inclusive and observed self duration, show total, arithmetic mean, minimum, maximum, median (p50), p95, and p99 in milliseconds, with the timing floor and missing reasons.

| Question | Population and calculation |
|---|---|
| How much measured work overlapped the selection? | Intersect each span with the union of selected half-open intervals, including disjoint Exclusive phase slices. For observed self time, subtract only the union of its directly measured children over the same slices. Sum by method. Missing child evidence invalidates affected self time. Inclusive totals can overlap, especially under recursion. |
| How often did it run? | Count entries inside the selection once. A call already running at the left edge can contribute time without a new entry. Keep per-covered-frame cost separate from cost per call. |
| How long was a complete call? | Use valid, fully retained calls wholly inside the selection for each metric. Show the population and its total separately when it differs from the overlapping work. Divide that total by the valid count for the mean. Use exact nearest rank, one-based index `ceil(p × N)`, on those observations. Never divide clipped work by the entry count. |

Label partial retention and the covered interval. Do not compute full-history quantiles from an incomplete window or average batch percentiles. If no valid sample exists, leave durations unavailable with a reason. Distinguish a covered zero count from a failed probe, unselected method, or missing history. [§165](#165--task-32d--investigate-bounded-memory-approximate-percentiles) remains a separate frame-time study.

### Navigating calls across mods

[3.4f](https://github.com/SEARATS/sp-sounding/issues/186) provides an expandable **Call tree** per thread, grouped by ordered measured path. **Callers** groups incoming edges to the selected method. **Callees** groups its outgoing edges. Each row shows both methods and their owners, confidence, calls, child inclusive and observed self cost, and coverage. Count a child once per actual edge. Keep shared and unknown owners visible. Do not attribute child cost to the parent's mod a second time. Selecting a row narrows to that path. Back restores the prior selection and expansion state.

[3.4g](https://github.com/SEARATS/sp-sounding/issues/187) provides **Hot path** and **Invocations**. Score each actual root-to-leaf chain by summing its clipped observed self times within the selected thread and scope. Highlight the highest score automatically. Break ties by earliest root entry, then by the ordered invocation sequences. Show the score and tie. Never combine different executions or add siblings to a path. At a selection boundary retain known ancestry for context with zero out-of-scope cost. Withhold a winner when missing records could change it. State that uninstrumented work and waits can remain in observed self time.

For example, a 12 ms root spends 2 ms in its own work. Its 7 ms child A has 1 ms self and two separate 3 ms leaf calls. Its 3 ms child B has no measured children. The two paths through A each score **6 ms**. The path through B scores **5 ms**. Highlight the earlier tied leaf. The separate [branching fixture](../verification/planned-tests.md#method-and-caller-analysis) also tests a winner outside the largest inclusive branch.

Open any retained call by identity. Show the method, owner, parent, thread, entry and exit offsets, inclusive and observed self time, frame range, and validity. Jump to the frame, parent, child, or method and back. Report an expired selection instead of selecting a replacement slot. [3.4b](https://github.com/SEARATS/sp-sounding/issues/51) connects the hitch explanation to this navigation.

### Persistence and acceptance

3.4e establishes a versioned final-export representation and reader checks for the retained evidence. Include identities, clock units, scope, coverage, and gaps. Validate references, bounds, and acyclic ancestry. Distinguish recorded loss from invalid references. Preserve existing recording readability. An older file or summary-only checkpoint without invocation detail reports that limitation. The existing schema does not promise these fields. Reconstruct each view from the same retained records and selection in live, frozen, and reopened results. [3.4c](https://github.com/SEARATS/sp-sounding/issues/52) verifies the blind investigation before revealing the fixture truth. Repeat maximum-instrumentation I/O separately under §166.

[4.2g](https://github.com/SEARATS/sp-sounding/issues/188) compares methods, directed edges, and ordered paths across matched runs. Compare thread roles, phase scope, metric definition, units, coverage, and retained population. Match every endpoint by effective key for identical binaries. Label a unique GUID and signature match across builds. Withhold ambiguous or incompatible deltas. Compare cost per call and frequency independently. If the hot path changes, show both paths. Inspect individual invocations within their own capture only. Preserve the same decisions in the shared summary and in both reading directions.

[4.3d](https://github.com/SEARATS/sp-sounding/issues/189) combines the independent timing oracle with [overhead](https://github.com/SEARATS/sp-sounding/issues/63) and [UI](https://github.com/SEARATS/sp-sounding/issues/64) evidence. Verify the candidate on Windows and Ubuntu/Proton with neither optional UI mod, Alternative Game Interface only, Pop-Out only, and both. Carry exact-build evidence forward, repeat affected checks, and link results and gaps before [4.3c](https://github.com/SEARATS/sp-sounding/issues/65).
