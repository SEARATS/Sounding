# Sea Power: Sounding

Sounding is a planned performance profiler for Sea Power mod authors and testers. When a mission stutters, the aim is to let you pause the capture, inspect the slow frame, and see which measured mod methods took the most time.

| Project | Details |
|---|---|
| Status | The [verified baseline](docs/verification/milestone-1.md) includes Keel startup, frame and mission timing, optional counters, and bounded capture history. The [offline reader](docs/building.md#reopen-a-capture-offline) reopens published JSON and CSV recordings. Use **Ctrl+Shift+F9** to open the [in-game panel](docs/building.md#check-the-in-game-views), show the overlay, review frames, and export a frozen recording. Use **Move displays** to drag or close a compact view. [Both test rigs reopened retail recordings](docs/verification/milestone-1.md#15c--retail-baseline-and-reopen). |
| Build from source | The [build guide](docs/building.md) covers the SDK, installed references, and offline package checks. Runtime changes also have [performance regression checks](docs/building.md#test-for-performance-regressions). |
| Build plan | The [implementation plan](docs/implementation-plan.md) lists the build phases, task prerequisites, and evidence required for each milestone. |
| Contributing | Everyone making a build follows the [contributor guide](AGENTS.md) to check the task list, keep the documentation in sync with the code, and validate the result. |
| Target | One optional BepInEx plugin for Sea Power and [Keel](https://github.com/SEARATS/RatsSeaPowerKeel). Windows is the reference environment. Linux through Steam Proton is a planned v1 test target. |
| Questions | [R.A.T.S. Discord](https://discord.gg/CzuHd4f8Yf) |
| License | [R.A.T.S. Source License 1.0](LICENSE) |

## Playing on Linux

Sea Power’s Steam release is a Windows game. On Linux, Proton runs that player. Phase 1.1 verified startup through Keel with the same Workshop DLL on Windows 11 and Ubuntu with GE-Proton11-16. Sounding now records frame intervals on the tested configuration. The panel, overlay, and recording indicator support in-game movement on the tested native configurations. The panel can export a frozen capture. Mod timing remains planned. With [Pop-Out Windows 2.1.0 and Alternative Game Interface 2.10.0](docs/building.md#check-window-close-transfer-and-recovery), the Ubuntu guest recovered the selected frame and an active recording in separate tests when a virtual second display disconnected. Available GPU and memory readings depend on the system, and second-monitor pop-outs depend on the desktop and UI mod. Release notes will identify the combinations that pass feature and performance testing. [Milestone 1 verification](docs/verification/milestone-1.md) · [Sea Power on Steam](https://store.steampowered.com/app/1286220/) · [Keel setup on Linux](https://github.com/SEARATS/SeaPowerTestRig/blob/main/docs/linux.md) · [Sounding’s platform design](docs/design/performance-analyzer-design.md#windows-and-linux-through-proton)

## What we plan to measure

- **Frame hitches.** Inspect the frames around a stutter. See how often each measured method ran, how long it took, and which methods the capture covered.
- **Simulation speed.** Compare the time compression you requested with the mission time that actually elapsed, even when the frame rate looks steady.
- **Memory growth.** Compare game-wide memory use at the same point after each mission unload. A rising trend gives you a starting point for a repeat run with a suspected mod disabled.
- **Regressions.** Run the same mission before and after a code change, compare frame times and hitch counts, and share the captures as JSON or CSV. Testers will also be able to record unattended runs on the [Sea Power Test Rig](https://github.com/SEARATS/SeaPowerTestRig).
