# Sounding preview schedule

**Proposed invitation-only program.** No build has been released through this program. Schedule each round by the evidence below. A missed check delays that round. Use the actual four-component development version, revision, and checksums in each invitation. The round name is a label for testers.

| When | Who receives it | What they should be able to do | Decision |
|---|---|---|---|
| After [#35](https://github.com/SEARATS/Sounding/issues/35) · internal rehearsal | Project testers | Exercise the full recorder on Windows and Ubuntu/Proton. Record twice in one session, recover an interruption, and reopen the results. | Keep this build internal. Method attribution is still pending. |
| After [#52](https://github.com/SEARATS/Sounding/issues/52) and [phase 3.5](https://github.com/SEARATS/Sounding/issues/123) · first preview | Selected mod authors and testers | Follow the illustrated PDF to record a complete session investigation, find a costly mod, and time its methods. | Require both #52 results and the PDF walkthroughs in [#127](https://github.com/SEARATS/Sounding/issues/127). The separate [#119](https://github.com/SEARATS/Sounding/issues/119) study can finish independently before M3 closes. |
| After [phase 4.2](https://github.com/SEARATS/Sounding/issues/58), before 4.3 · optional refresh | Returning testers and selected new participants | Repeat the original investigation, try comparisons, change recording destinations and key bindings, and verify fixes. | Update the preview PDF for the new build and repeat affected checks. List memory tools only when their own checks pass. Feed results into [#65](https://github.com/SEARATS/Sounding/issues/65). |
| After phases 4.3, 4.3.1, and 4.4 · stable handoff | All players on qualified configurations | Install the complete release and use the three illustrated guides. | Review support evidence before tagging. Publish only the approved, verified build. |

## First preview checklist

1. **Recorder.** Carry forward the [five M2 phases](implementation-plan.md), including both control paths, all 20 commands, continuous and triggered recording, phases, bookmarks, annotations, checkpoint recovery, export, validation, and reuse. Recheck any later changes on both rigs.
2. **Overlay.** Keep the indicator, graph, controls, and selection usable through hiding and transfer. Attach the [UI matrix](design/later-milestones.md#162--phase-331--align-sounding-with-sea-powers-native-ui) from [#118](https://github.com/SEARATS/Sounding/issues/118). State exact versions and open issues.
3. **Attribution.** Attach the blind investigation and separate maximum-instrumentation write results from [#52](https://github.com/SEARATS/Sounding/issues/52). Verify that live, frozen, and reopened timing, calls, coverage, and uncertainty agree. Withhold the invitation if a tester cannot reproduce that workflow.
4. **Instructions.** Turn the [preview quick start](guides/preview.md) into an [illustrated PDF](guides/pdf-editions.md#first-preview). Have a first-time tester on each platform follow it without coaching. Record corrections, installation, recovery, and rollback. Pair the verified PDF with the exact build.
5. **Scope.** List unfinished features, unsupported configurations, known overhead, and outstanding qualification. Memory investigations, matched comparisons, bottleneck diagnosis, and final customization may still be incomplete. A preview grants no additional platform support.

## Distribute and review a round

The release owner chooses the recipients and approves each distribution separately. Provide the complete package and separate preview PDF through a restricted download or direct transfer, with a build sheet listing the game and Keel versions, tested configurations, file hashes, guide revision, known issues, and feedback route. A public prerelease would expose the build to everyone. Keep the Workshop item and public release channel for the coordinated release.

Collect the reproduction steps, precise version, mod set, selected frame, observed timings, and coverage. Ask before collecting any recording. Review file names, notes, and scenario text for private information. Link confirmed regressions to the affected task. Pause distribution for data loss, attribution errors, or startup failures. Issue a new numbered build after a fix and repeat affected checks. End a round by recording the findings, unresolved issues, and replacement or rollback instructions.

## Documentation before v1

[PDF production and review](guides/pdf-editions.md) follows the guide walkthroughs. The three stable editions can proceed in parallel after phase 4.3. All three must pass [#131](https://github.com/SEARATS/Sounding/issues/131) before release preparation.

| Deliverable | Verification owner and pass condition |
|---|---|
| [Player quick start](guides/quick-start.md) | [#35](https://github.com/SEARATS/Sounding/issues/35) adds the complete recorder walkthrough to the verified baseline. [#65](https://github.com/SEARATS/Sounding/issues/65) repeats it with the final controls on both platforms. A player can open the overlay, record, save, reopen, and start again. [#128](https://github.com/SEARATS/Sounding/issues/128) produces the illustrated edition. |
| [User guide](guides/user-guide.md) | [#113](https://github.com/SEARATS/Sounding/issues/113) checks command coverage and complete-package instructions. [#52](https://github.com/SEARATS/Sounding/issues/52) checks investigation steps. [#65](https://github.com/SEARATS/Sounding/issues/65) matches all shipped UI, settings, shortcuts, and commands to the actual build, including recovery. [#129](https://github.com/SEARATS/Sounding/issues/129) produces the illustrated edition. |
| [Developer and integrator guide](guides/integrators.md) | [#113](https://github.com/SEARATS/Sounding/issues/113) documents buildable library examples and command output. [#33](https://github.com/SEARATS/Sounding/issues/33) and [#34](https://github.com/SEARATS/Sounding/issues/34) verify automation and failure recovery. [#65](https://github.com/SEARATS/Sounding/issues/65) reproduces the examples and checks third-party imports against released formats. [#130](https://github.com/SEARATS/Sounding/issues/130) produces the illustrated edition. |
| [Preview quick start](guides/preview.md) | [#52](https://github.com/SEARATS/Sounding/issues/52) verifies the scenario. [#125](https://github.com/SEARATS/Sounding/issues/125) establishes the layout, [#126](https://github.com/SEARATS/Sounding/issues/126) creates the PDF, and [#127](https://github.com/SEARATS/Sounding/issues/127) verifies it before any invitation. Repeat affected checks at each refresh. |

Before tagging, [#67](https://github.com/SEARATS/Sounding/issues/67) retires planning labels only for verified workflows, records omissions, and pins the three PDFs and their sources to the candidate. [#68](https://github.com/SEARATS/Sounding/issues/68) checks those instructions from the tagged package. [#69](https://github.com/SEARATS/Sounding/issues/69) posts the three PDFs as documentation assets on GitHub Releases, links them from Workshop and GitHub, and verifies each download. Keep the package contents unchanged. [Package layout](design/client-tasks.md#152--combined-sounding-distribution) · [Numbering](design/recording-tasks.md#119--pre-10-development-numbering)
