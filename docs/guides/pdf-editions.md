# Illustrated PDF guides

**Planned for the first preview and v1.0.0.** Keep the four [Markdown guides](../../README.md#start-here) useful online. Generate a PDF edition of each from the same instructions. Match every edition to the build pictured and the commands it runs. [Preview schedule](../preview-schedule.md) · [Build sequence](../implementation-plan.md) · [Acceptance checks](../verification/planned-tests.md#illustrated-pdf-guides)

| Edition and source | Reader’s goal | What to illustrate | Worked examples |
|---|---|---|---|
| [First preview](preview.md) · [#126](https://github.com/SEARATS/sp-sounding/issues/126) | Reproduce a slowdown and send useful evidence | Aim for 12–16 screenshots, from installation to a focused trace and reopened frame. | Find an unknown suspect, repeat with focused probes, and recover from a failed save. |
| [Player quick start](quick-start.md) · [#128](https://github.com/SEARATS/sp-sounding/issues/128) | Make a first recording in one sitting | Aim for 8–12 screenshots with one clear action per figure. | Catch a hitch automatically, then record a longer session and save it safely. |
| [Complete user guide](user-guide.md) · [#129](https://github.com/SEARATS/sp-sounding/issues/129) | Choose the right view, setting, or command and interpret the results | Aim for 30 or more screenshots covering every shipped tab, key dialogs, graphs, and recovery states. | Follow at least one investigation per major workflow and show a runnable example for each of the 20 commands. |
| [Developer and integrator guide](integrators.md) · [#130](https://github.com/SEARATS/sp-sounding/issues/130) | Drive a recording from another tool and use the data | Aim for 8–12 screenshots of the running integration, recorded state, imported data, and diagnostics. | Script a timed capture, build a .NET consumer, recover a lost reply, and import a recording into a third-party tool. |

These counts guide planning. Choose images that answer a question. A second picture of the same panel earns its place when the reader needs to see what changed. Track coverage by workflow and flag missing steps during review.

## First preview

[Phase 3.5](https://github.com/SEARATS/sp-sounding/issues/123) starts when [#52](https://github.com/SEARATS/sp-sounding/issues/52) supplies the tested build, its attribution example, and its limitations. The separate [#119](https://github.com/SEARATS/sp-sounding/issues/119) study can proceed independently. Qualify the PDF before offering a preview. The release owner decides separately whether to invite testers.

1. **Prepare the shared layout** in [#125](https://github.com/SEARATS/sp-sounding/issues/125). Use a short proof with a full view, enlarged detail, numbered callouts, a graph, a multi-page table, and copyable commands. Document how to regenerate it.
2. **Follow one investigation** in [#126](https://github.com/SEARATS/sp-sounding/issues/126). Use the same scenario, mod versions, camera, and workload for the broad and focused runs. Label each run and its own capture, segment, and frame. Keep the answer out of the opening walkthrough so readers can try finding the suspect.
3. **Check the finished guide** in [#127](https://github.com/SEARATS/sp-sounding/issues/127). Give a new tester on each platform the PDF and exact package. Without prompting, can they find the suspect, identify a measured method, explain one coverage limit, reopen the right frame, and prepare a useful report? Record where they hesitate, revise the steps, and repeat the affected checks.

### Screenshot sequence

| Scene | Pair the picture with an action and an observable result |
|---|---|
| Install and launch | Show the supplied folder and successful Keel report. Show the Steam library location on Windows and under Proton when they differ. |
| Place the overlay | Show the panel command, unlocked handles, and locked graph beside the mission. Point out the recording indicator, reference line, and a real spike. |
| Record the event | Show the continuous mode and discovery preset, a named phase, a bookmark, and the transition to Frozen. Make the capture reference readable. |
| Find a lead | Show the chosen interval, slowest retained frame, measured mod ranking, and eligible, instrumented, and observed counts. Mark any unexplained time. |
| Check the lead | Show the saved focused selection, a fresh run, and the method detail. Locate thread, calls, inclusive time, observed self time, and worst call. |
| Trace the call | Expand a cross-mod path, switch between callers and callees, and follow the hot path to one invocation. Explain the valid sample count, a percentile, and an instrumentation gap. |
| Save and reopen | Show successful publication, the same frame and retained call in the reopened result, and what changes after Finish. Include a separate failed export and retry with the original recording still present. |
| Report and roll back | Provide a filled-in, sanitized feedback example, limitations, and instructions to preserve recordings while restoring the previous install. |

**Example of a timing explanation.** A measured parent takes 8 ms, including a 3 ms child. Its observed self time is 5 ms. Show which row is the parent, where to find the child, and why adding 8 and 3 would double-count work. These are illustrative numbers. Use the actual values from the pictured run in the published walkthrough. State whether missing probes could change the interpretation.

## Full release

[Phase 4.3.1](https://github.com/SEARATS/sp-sounding/issues/124) follows the [4.3 qualification](https://github.com/SEARATS/sp-sounding/issues/62). Use the verified procedures, examples, and support limits from [#65](https://github.com/SEARATS/sp-sounding/issues/65). Produce the three guides in parallel. Finish their combined review in [#131](https://github.com/SEARATS/sp-sounding/issues/131) before [#67](https://github.com/SEARATS/sp-sounding/issues/67) pins the release candidate documentation.

- **Quick start.** Pair each step with the next visible result. Include the graph before and after a hitch, the difference between Freeze and Stop now, the published path, and the reopened selection. Show when it is safe to Finish and arm again.
- **User guide.** Demonstrate a change in call frequency versus cost per call, a changed hot path, and a withheld comparison using [#189](https://github.com/SEARATS/sp-sounding/issues/189). Include annotated tours of Capture, Phases, Mods, Methods, Memory, Compare, Options, and other shipped views. Contrast a single expensive call with many inexpensive ones. Compare the same workload with different mod versions, explain an unavailable counter, and show how to spot incomplete coverage. Walk through keyboard remapping, storage selection, manual takeover, and recovery. Show the corresponding CLI steps where supported. Give every command a purpose, invocation, expected result, and likely failure. Use disposable recordings to demonstrate destructive commands.
- **Integrator guide.** Show a script beside the live recorder, a complete buildable Sounding.Client example, the pending request and recovered outcome, and a chart produced from the same saved recording. Include commands for both shells, representative JSON and CSV, validation, and expected exit codes. Trace the same capture GUID from command result to import. Label the time axis, missing samples, and segment boundaries. Cover a Sea Power CLI integration only if it ships.

Use the qualified [caller analysis](../design/later-milestones.md#167--method-and-caller-analysis) evidence for the integrator example. Verify retained parent links, unavailable detail in older recordings, and the limits of checkpoint recovery.

## Production and review

### Shared page design

Give all four editions the same typography, figure numbering, and navigation. Show the exact version on the cover and in the running footer. Mark the early-access edition **Preview** in both places. Use a clear distinction between an action, the result to check, and advice for recovery.

For a typical walkthrough, start with the question the reader is trying to answer. Place the numbered steps alongside one large, annotated image. Enlarge the important detail, such as the selected method’s self time. Close with the expected result and a short explanation of what to try if the reader sees something different. Keep the figure, caption, and related steps together. Use a full-width layout for code and dense screens.

### Capture the evidence

- Use real screenshots of the exact build. Record the build number, source revision, OS, display scaling, enabled mods, scenario, figure ID, and related recording or command for each image. Show platform differences where they affect a step. Recheck both platforms even when they look the same.
- Keep raw captures, proof copies, and review renders under ignored `artifacts/` according to the [evidence rules](../../AGENTS.md#verification-evidence). Retain the sanitized inputs needed to regenerate each edition. Exclude account details, private paths, save names, personal labels, and private logs from images, text, metadata, and links. Inspect the finished files again after redaction.
- Begin each unfamiliar view with enough context to locate it. Follow with a sharp crop at readable size. Use consistent numbered callouts tied to the steps, never cover the relevant value, and give each figure a caption that explains what to notice. Include a text equivalent for each key observation. Distinguish states with labels as well as color.
- Use live text for every command, shortcut, code block, output excerpt, and table. Pair screenshots of a terminal or editor with selectable examples. Show expected output and explain which identifiers or paths a reader should replace.

### Generate and inspect

1. Keep the build instructions, guide sources, figure references, and shared styles together. Document a repeatable command, tool versions, fonts, metadata inputs, and output names. Keep PDF generation independent of game packaging. From a clean setup, regenerate each edition without hand-editing the PDF.
2. Give each edition its audience, build version, platform scope, and revision. Use consistent headings, page numbers, margins, and captions. Add linked contents, PDF bookmarks, internal cross-references, and a command index for the long reference. Embed fonts and preserve searchable text, sensible reading order, and usable links. The core walkthrough must work offline.
3. Render **every page** to an image and inspect at normal reading size. Check UI labels, figure placement, caption breaks, contrast, glyphs, tables, code wrapping, links, and page numbers. Check representative dense pages in a grayscale print preview. Correct clipped or overlapping elements in the source and render again.
4. Open the PDFs on Windows and Linux. Follow the steps from the PDF. Copy and run the examples, build the sample consumer, and compare the results with the documented outputs. Verify internal navigation and external links. Record the tested build, source revision, PDF filename and SHA-256, reader, platform, corrections, and pass or outstanding gaps for each edition.

### Deliver the right edition

| Stage | Required handoff |
|---|---|
| First preview | Keep the four-component build number in the filename and on the cover. Supply the approved PDF with the invitation through the same restricted channel. Keep notes about unavailable features visible. |
| Optional refresh | Repeat the affected walkthroughs, replace changed screenshots, and issue a newly versioned preview guide. Keep the previous edition paired with its original build. |
| Release candidate | [#67](https://github.com/SEARATS/sp-sounding/issues/67) reconciles all three PDFs against the candidate before tagging. Regenerate affected pages after any build or UI change and repeat visual and workflow checks. |
| Tagged build | [#68](https://github.com/SEARATS/sp-sounding/issues/68) checks the edition labels, examples, installed files, links, and hashes against the tag. Correct any drift and repeat the affected checks before publication. |
| Stable release | [#69](https://github.com/SEARATS/sp-sounding/issues/69) publishes the three versioned PDFs as separate documentation assets on the approved GitHub Release. Link each guide from the release notes and Workshop description, then download and open each linked file. Keep the [five-file mod package](../design/client-tasks.md#152--combined-sounding-distribution) unchanged. |
