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

1. **Dependencies and compatibility.** Keel is Sounding’s only required mod and Workshop dependency. Retain the §02 minimum of Keel 0.9.0 and its explicit process for changing that minimum. Sounding must work with Sea Power and a functioning Keel installation without additional mods. Compatibility with Alternative Game Interface and Pop-Out is required for v1. Players may install either, both, or neither. Verify all four configurations under the [retail UI acceptance criteria](performance-analyzer-design.md#comparison-and-acceptance), regardless of which styling approach Sounding uses.
2. **UI library.** At the start of phase 3.3, check whether Keel has integrated [sp-controls](https://github.com/SEARATS/sp-controls) and exposes usable controls through its public API without another required mod. Only then investigate and prototype that integration. Adopt it if the prototype succeeds without major compatibility, usability, or performance problems. A merge does not automatically change Sounding’s minimum Keel version.
3. **Fallback.** If Keel does not provide suitable controls at that point, retain Sounding’s existing Noesis UI and adjust its styling to resemble Sea Power’s own UI before v1.0.0. This also applies if the library remains standalone, is available only through Rigging, or is merely planned for Keel. Do not embed a separate copy, require Controls & Settings, or delay the release for upstream integration.

## 162 · Phase 3.3.1 — Align Sounding with Sea Power’s native UI

Add phase **3.3.1** to Milestone 3 between phases 3.3 and 3.4. At the start of 3.3, check whether Keel provides usable public controls under §161. Carry that finding into 3.3.1a. Complete the UI work before the ranking and method views in 3.4 so subsequent Milestone 3 and 4 views can follow the same approach. The existing 31 Milestone 2 tasks and their numbering are unchanged.

| Task | Approved responsibility |
|---|---|
| 3.3.1a · Assess Keel integration | Review the phase 3.3 finding. If Keel provides suitable controls through its public API, prototype their use in Sounding. Record the findings and select the approach under §§02 and 161. If the controls are unavailable or the prototype exposes major blockers, proceed with styling the existing Noesis UI. |
| 3.3.1b · Apply the selected styling | Apply the chosen approach across existing Sounding views. Align typography, colors, borders, spacing, visual hierarchy, buttons, tabs, tables, inputs, and tooltips with Sea Power. Preserve specialized graphs, performance visualizations, and existing behavior. |
| 3.3.1c · Verify the integrated UI | Verify appearance, readability, usability, compatibility, and performance on Windows and Ubuntu/Proton. Cover placement, focus, input, click-through, window transfer where applicable, recovery, and the shared display refresh budget. Record versions, findings, and limitations for the final 4.3b qualification. |

### Compatibility and scope

Keel is the sole required mod. Compatibility with Alternative Game Interface and Pop-Out is mandatory regardless of the styling approach. Exercise all four configurations on each platform with Sounding and Keel present throughout.

| Configuration | Alternative Game Interface | Pop-Out |
|---|---|---|
| Baseline | Absent | Absent |
| Alternative Game Interface alone | Present | Absent |
| Pop-Out alone | Absent | Present |
| Both UI mods | Present | Present |

Keep the Keel minimum under §02 unless changed by a separate compatibility decision. Maintain one production UI. Exclude a separate copy of sp-controls, additional required mods, and migration to the shared gameplay settings framework. Proceed with the existing UI if the controls are unavailable at the decision point. Later upstream availability can be reconsidered as a future enhancement without delaying v1.0.0. Phase 4.3 retains final qualification of all shipped views.

## 163 · Sea Power CLI interoperability investigation

Expand the existing Milestone 3 investigation under §10. **The interoperability architecture remains open.** The intended command form, `seapower-cli sounding …`, describes the user experience. It leaves the integration mechanism, discovery method, and capability reporting undecided. Direct use of `Sounding.Client` is a candidate to evaluate.

Before Milestone 4, record the feasibility decision and the evidence behind it. The investigation must address the following questions.

1. How would [Sea Power CLI](https://github.com/SEARATS/sp-cli) work with Sounding? Describe how commands and results would pass between them and which component would handle each responsibility. Preserve Sea Power CLI’s existing ownership of game and scenario automation.
2. How would Sea Power CLI discover Sounding, determine whether it is available, and learn which capabilities it supports? Distinguish an absent installation, an unavailable live session, an incompatible version, and an unsupported capability. Decide how to report each case.
3. What changes would each repository need? Identify proposed enhancements to `sp-cli`, Sounding, and `Sounding.Client` where applicable. For each change, record the owning repository, proposed maintainer responsibility, prerequisites, implementation order, compatibility requirements, and observable acceptance criteria.

If feasible, demonstrate the proposed architecture with a working prototype, record the selected approach and rationale, and identify the coordinated work needed for integration and qualification before phase 4.3. If infeasible, document the blockers and retain the independent Sounding workflow. Coordinate with other maintainers only with explicit project owner approval.

Keep integration optional for players. Keel remains the only required mod under §161. Neither Sea Power CLI nor its game bridge is required to use Sounding. Milestone 2 scope and §152 distribution remain unchanged.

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
