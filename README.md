# Sea Power: Sounding

Sounding is a planned performance profiler for Sea Power mod authors and testers. When a mission stutters, the aim is to let you pause the capture, inspect the slow frame, and see which measured mod methods took the most time.

| Project | Details |
|---|---|
| Status | In design. The [profiler design](docs/design/performance-analyzer-design.md) describes the planned measurements and milestones. |
| Target | The Windows retail build of Sea Power, as an optional BepInEx plugin for use with [Keel](https://github.com/SEARATS/RatsSeaPowerKeel). |
| Questions | [R.A.T.S. Discord](https://discord.gg/CzuHd4f8Yf) |
| License | [R.A.T.S. Source License 1.0](LICENSE) |

## What we plan to measure

- **Frame hitches.** Inspect the frames around a stutter. See how often each measured method ran, how long it took, and which methods the capture covered.
- **Simulation speed.** Compare the time compression you requested with the mission time that actually elapsed, even when the frame rate looks steady.
- **Memory growth.** Compare game-wide memory use at the same point after each mission unload. A rising trend gives you a starting point for a repeat run with a suspected mod disabled.
- **Regressions.** Run the same mission before and after a code change, compare frame times and hitch counts, and share the captures as JSON or CSV. Testers will also be able to record unattended runs on the [Sea Power Test Rig](https://github.com/SEARATS/SeaPowerTestRig).
