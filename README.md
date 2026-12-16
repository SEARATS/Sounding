# Sea Power: Sounding

Sounding helps Sea Power mod authors and testers investigate a slow mission. The current build records what happened around a hitch. Planned method timing will help you trace that work to a mod.

| Project | Details |
|---|---|
| Status | The [verified baseline](docs/verification/milestone-1.md) includes Keel startup, frame and mission timing, optional counters, and bounded capture history. The [offline reader](docs/building.md#reopen-a-capture-offline) reopens published JSON and CSV recordings. Use **Ctrl+Shift+F9** to open the [in-game panel](docs/building.md#check-the-in-game-views), show the overlay, review frames, and export a frozen recording. Use **Move displays** to drag or close a compact view. [Both test rigs reopened retail recordings](docs/verification/milestone-1.md#15c--retail-baseline-and-reopen). |
| Development build | [Milestone 2 verification](docs/verification/milestone-2.md) covers the Keel prerequisite. The recorder now assigns [short references](docs/building.md#check-session-and-capture-identities) on the first recording. [Final recordings](docs/building.md#check-compressed-recordings) default to one ZIP per capture. A plain directory is optional. Both include a schema 2.0 manifest with statistics and GUIDs, a historical capability report, and SHA-256 checksums. [Optional checkpoints](docs/guides/user-guide.md#periodic-checkpoints) save cumulative summaries while sampling continues. The [offline recovery check](docs/building.md#check-recording-recovery) reads the latest completed checkpoint and distinguishes saved data from a known recording end. [External Control](docs/building.md#check-replay-and-recovery) supports the seven recording actions, explicit Export, live queries, and read-only recovery. Choose [continuous recording or freeze-on-hitch](docs/building.md#check-continuous-recording) while idle. Arm starts a recording only when idle. Cancel and Discard require confirmation. Leave External Control off for ordinary play. [Mark](docs/guides/integrators.md#begin-and-end-investigation-phases) can open and close nested investigation phases during recording. Checkpoints and final recordings save [phase boundaries, notes, and statistics](docs/building.md#verify-saved-phases). Use [Capture and Phases](docs/guides/user-guide.md#name-a-recording-and-mark-phases) to name recordings, check the destination, and mark intervals. Graphical phase review, the client, and the CLI are planned. |
| Build from source | The [build guide](docs/building.md) covers the SDK, installed references, and offline package checks. Runtime changes also have [performance regression checks](docs/building.md#test-for-performance-regressions). |
| Build plan | The [implementation plan](docs/implementation-plan.md) lists the build phases, task prerequisites, and evidence required for each milestone. |
| Contributing | Everyone making a build follows the [contributor guide](AGENTS.md) to check the task list, keep the documentation in sync with the code, and validate the result. |
| Target | One optional Sea Power plugin. [Keel](https://github.com/SEARATS/RatsSeaPowerKeel) is the only required mod. The current development build requires [Keel 0.9.0 or newer](docs/building.md#check-keel-startup-and-teardown) for every in-game feature. Alternative Game Interface and Sea Power Pop-Out remain optional. |
| Questions | [R.A.T.S. Discord](https://discord.gg/CzuHd4f8Yf) |
| License | [R.A.T.S. Source License 1.0](LICENSE) |

## Start here

- [Record your first hitch](docs/guides/quick-start.md) with the overlay and recorder available in the Milestone 1 build.
- [User guide](docs/guides/user-guide.md) covers the views, keyboard controls, and planned CLI. [Integrator guide](docs/guides/integrators.md) covers automation and third-party analysis.
- [Preview schedule](docs/preview-schedule.md) and [preview quick start](docs/guides/preview.md) describe a planned invitation-only build after mod attribution is verified. The [illustrated PDF plan](docs/guides/pdf-editions.md) covers one preview guide and three guides for v1.0.0. No preview has shipped.
- [Design contracts](docs/design/README.md) describe the shared recorder, opt-in External Control, and planned complete package with Windows and Linux command-line tools. Manual use needs no CLI.

## Playing on Linux

Sea Power’s Steam release is a Windows game. On Linux, Proton runs that player. Phase 1.1 verified startup through Keel with the same Workshop DLL on Windows 11 and Ubuntu with GE-Proton11-16. Sounding now records frame intervals on the tested configuration. The panel, overlay, and recording indicator support in-game movement on the tested native configurations. The panel can export a frozen capture. Mod timing remains planned. With [Pop-Out Windows 2.1.0 and Alternative Game Interface 2.10.0](docs/building.md#check-window-close-transfer-and-recovery), the Ubuntu guest recovered the selected frame and an active recording in separate tests when a virtual second display disconnected. Available GPU and memory readings depend on the system, and second-monitor pop-outs depend on the desktop and UI mod. Release notes will identify the combinations that pass feature and performance testing. [Milestone 1 verification](docs/verification/milestone-1.md) · [Sea Power on Steam](https://store.steampowered.com/app/1286220/) · [Keel setup on Linux](https://github.com/SEARATS/SeaPowerTestRig/blob/main/docs/linux.md) · [Sounding’s platform design](docs/design/performance-analyzer-design.md#windows-and-linux-through-proton)

## What we plan to measure

- **Frame hitches.** Inspect the frames around a stutter. See how often each measured method ran, how long it took, and which methods the capture covered.
- **Simulation speed.** Compare the time compression you requested with the mission time that actually elapsed, even when the frame rate looks steady.
- **Memory growth.** Compare game-wide memory use at the same point after each mission unload. A rising trend gives you a starting point for a repeat run with a suspected mod disabled.
- **Regressions.** Run the same mission before and after a code change, compare frame times and hitch counts, and share the captures as JSON or CSV. Testers will also be able to record unattended runs on the [Sea Power Test Rig](https://github.com/SEARATS/SeaPowerTestRig).
