# Milestone 1 verification

The [implementation plan](../implementation-plan.md#milestone-1--capture-a-trustworthy-retail-baseline) defines the milestone exit criteria. This summary records accepted task results and links to their reproduction steps and evidence.

## Milestone exit checks

| Phase | Result on the tested configurations | Evidence |
|---|---|---|
| 1.1 · Build and load | Keel loaded the same package on Windows and Ubuntu/Proton. | [Startup and package hashes](#11c--load-the-same-workshop-package-on-windows-and-proton) |
| 1.2 · Control capture | History stayed bounded. Sampling stopped in Frozen, and Finish released the recording. | [History limits](#12b--implement-bounded-frame-memory-and-trend-history) · [Lifecycle checks](#12c--implement-freeze-stop-cancel-finish-and-discard) · [Retail review](https://github.com/SEARATS/sp-sounding/pull/85) |
| 1.3 · Trust the measurements | Each rig kept one frame sequence across a marked fallback gap. An unknown game hash preserved 99 frames and a bookmark per rig. Both panels showed fallback. | [Boundary traces](https://github.com/SEARATS/sp-sounding/pull/77) · [Unknown hash](https://github.com/SEARATS/sp-sounding/pull/78) · [Counter limits by rig](#13c--qualify-counters-by-source-units-and-availability) · [Clock and panel retest](#clock-recovery-and-visible-fallback) |
| 1.4 · Export and reopen | A failed write allowed retry with the same recording. Both rigs and the host reopened the selected mission and fault events. | [Writer recovery](#14c--reopen-a-capture-offline-and-recover-a-failed-export) · [Retail selections](#15c--retail-baseline-and-reopen) |
| 1.5 · Review a real mission | The initial windows retained their identities through 34 transfers. Both rigs captured, froze, inspected, exported, and reopened a mission event. | [Window matrix](#15b--window-placement-input-and-recovery) · [Baseline and pacing](https://github.com/SEARATS/sp-sounding/pull/88) |

The remaining [release checks](planned-tests.md#phase-and-milestone-follow-through) include [bottleneck diagnosis](https://github.com/SEARATS/sp-sounding/issues/87), [sustained overhead](https://github.com/SEARATS/sp-sounding/issues/63), [Windows map reload](https://github.com/SEARATS/sp-sounding/issues/64), and [additional desktops and physical monitor loss](https://github.com/SEARATS/sp-sounding/issues/65).

## 1.1a · Build the plugin, test assembly, and Workshop package

The clean checkout at `62612b5ae7bc1730b28d54703e7114ac094f30ef` built against installed Sea Power and loader references on a Windows host using .NET SDK `10.0.402` and an empty local NuGet feed. The Release build and package completed with zero warnings and zero errors. The package contained one `Sounding.dll`, and the offline fixture verified its metadata and package contents without launching Sea Power. [Task #4](https://github.com/SEARATS/sp-sounding/issues/4) · [PR #71 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/71)

`Sounding.dll` SHA-256 `22bd1a253bb175176ecd52f10a4afa51d2061a69b0eaf1057a7bc6adb9b27072`

## 1.1b · Integrate Keel startup and teardown

The package from `bb29a9f8b725d3ee3c19f283af1ec3e90b92c3f6` passed the offline lifecycle and package fixtures. Both retail rigs ran Sea Power `0.9.3-261116`, BepInEx `5.4.23.2`, and HarmonyX `2.9.0`. The Windows guest was Windows 11 Pro `10.0.26300` x64, and the Linux guest was Ubuntu `26.04.1` x86-64 with GE-Proton11-16.

On both rigs with Keel `0.9.0`, Sounding deferred discovery until startup completed and yielded shortcut input while the Keel report was open. Keel’s live disable released the controls once with zero patches removed. With Keel `0.8.0`, Sounding allowed manual arming at the main menu and denied it from Scenarios. A fresh start with Sounding omitted showed no running Sounding entry or shortcut response. [Task #5](https://github.com/SEARATS/sp-sounding/issues/5) · [PR #72 and retail evidence](https://github.com/SEARATS/sp-sounding/pull/72)

`Sounding.dll` SHA-256 `3c4e52a574b5715e27431c024772a236e46029d00de8d860886ac92a181bbe64`

## 1.1c · Load the same Workshop package on Windows and Proton

At `b992a42c61ccc7bee42cc81527b6bef07e677ba3`, the Release build and packaging passed with .NET SDK `10.0.402`, zero warnings, and zero errors. All five offline checks passed. Across 10,000 settled idle frames, the fixture counted zero assembly searches, Keel snapshots, or focus queries.

The same three packaged files matched before launch and after exit on Windows 11 Pro build 26300 x64 and Ubuntu 26.04.1 x86-64 under GE-Proton11-16. Both ran the Windows x64 Sea Power `0.9.3-261116` player on a Windows 10 Pro build 19045 Hyper-V host, with Keel `0.9.0`, starter `1.0.0`, BepInEx `5.4.23.2`, and HarmonyX `2.9.0`. On each rig, Keel listed Sounding as running at the main menu, and Sounding logged discovery after Keel finished startup. Mission frame times, FPS, and input-to-display latency remain unmeasured. [Task #6](https://github.com/SEARATS/sp-sounding/issues/6) · [PR #73 and retail evidence](https://github.com/SEARATS/sp-sounding/pull/73)

- `Sounding.dll` SHA-256 `2a96711525d38fd661ff09183c5e255cee7363c7d463597e0e512e9bd5290032`
- `Seapower-Scripts.dll` SHA-256 `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`

## 1.2a · Define capture identities and the session clock

The Windows host built and packaged `851b957e62e49ad2cb8e25ae450714e02e0c75b3` with .NET SDK `10.0.402`, zero warnings, and zero errors. All six offline checks passed. A two-capture replay preserved the session-relative time base through a segment change and re-arm, and 10,000 idle updates added zero capture-clock reads. The packaged DLL passed 92,798 timestamp-conversion cases. On the host’s 10 MHz clock, 1,000 arm/disarm cycles produced 1,000 distinct capture IDs and 2,000 ordered segment starts. [Task #8](https://github.com/SEARATS/sp-sounding/issues/8) · [PR #74 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/74)

`Sounding.dll` SHA-256 `e2b418a64a0a61d51c76cfcf523a2c766b992a274a41ebb2bf9ce934ff7e3866`

## 1.2b · Implement bounded frame, memory, and trend history

On the Windows .NET 10.0.402 host, the clean Release build at `a6ded0bff22871ec06cb69c915eb1621cf6b467a` passed all seven offline checks. A synthetic run supplied 290,520 frames, 7,264 memory samples, and 122 minute buckets. The three histories retained the newest 4,096, 7,200, and 120 entries, respectively. The fixture verified the 50 ms trigger, ten-second prehistory, two-second tail, and separate accounting for overwrites and capacity drops. Ingestion allocated zero managed bytes on the recording thread. Reserving the buffers increased measured allocation per arm/disarm cycle from 72 to 404,248 bytes. [Task #9](https://github.com/SEARATS/sp-sounding/issues/9) · [PR #75 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/75)

`Sounding.dll` SHA-256 `00847b99fd6a08e88178225480f1b34bce1724fd017ad833db44c065bc95c692`

## 1.2c · Implement freeze, stop, cancel, finish, and discard

On the Windows host with .NET SDK 10.0.402, the Release build at `6543ec3b08eb05067f228944d1ef25bc6b1372d0` passed all eight offline checks. The manual tail kept 105 frames and three memory samples. Frozen and Idle added no sampling over 10,000 updates each. All seven failed-detachment paths passed, and none of 384 retired arrays survived 128 generations. A test publisher exercised nine filesystem faults and two process interruptions. Production writer checks remain in 1.4b and 1.4c. [Task #10](https://github.com/SEARATS/sp-sounding/issues/10) · [PR #76 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/76)

`Sounding.dll` SHA-256 `1b8c7861031a7146cc1865ff19432ccd09da6d7859f59253f6a5926eaa79c130`

## 1.3a · Qualify both frame-boundary sources

On the Windows host with .NET SDK 10.0.402, the standalone Release build at `fadc371b1ea568fb55e4902ced94547fe2183c9d` passed all nine offline checks. The heartbeat recorded 10,000 warmed intervals without managed allocations, duplicate samples, or repeated loop searches. Stop, Cancel, and unload preserved nested peer callbacks in order. The controls respected focus, Keel input ownership, and active writers. [Task #12](https://github.com/SEARATS/sp-sounding/issues/12) · [PR #77 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/77)

Standalone `Sounding.dll` SHA-256 `3f75f385e1717d0e46e9bf46272f1cc0a09bf892d126f5d270ce90068fc593e1`

The retail retest used the combined phase 1.3 tree `598267f5cbcdfd5c1d0881a80f9111b50f5c94b3` on Windows 11 Pro build 26300 and Ubuntu 26.04.1 with GE-Proton11-16. Both ran Sea Power 0.9.3-261116 x64 through Keel 0.9.0. Replacing the loop left seven primary intervals, one marked gap, and eight labeled fallback intervals. Frozen counts stayed fixed, and re-arming restored the primary source. All 192 peer calls per guest ran in order after Stop, Cancel, and disable across the menu and mission. [PR #77](https://github.com/SEARATS/sp-sounding/pull/77) also records the earlier keyboard run and its separate DLL hash.

Combined retest `Sounding.dll` SHA-256 `815f8ee847f26d1a574637cac07419b85d5be0dc19adf7fa69fb74931909693d`

## 1.3b · Bind the mission clock by scripts hash

On the Windows host with .NET SDK 10.0.402, the standalone Release build at `fb918648086ddddee08ae895339abed7a3e68a1c` passed all ten offline checks. The fixture measured 4× achieved at 5× requested and started a new segment on a backward clock step. It recorded 10,000 elapsed-time reads across 10,000 warmed pulses with zero managed bytes. Frame timing and manual markers remained available with a failed read or unknown hash. [Task #13](https://github.com/SEARATS/sp-sounding/issues/13) · [PR #78 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/78)

Standalone `Sounding.dll` SHA-256 `f3cd71f9e34241359fe6cf9b91451bdb63fb4770ed893839a4958fda60e89e74`

The combined phase 1.3 build ran Sea Power 0.9.3-261116 x64 through Keel 0.9.0 on Windows 11 Pro build 26300 and Ubuntu 26.04.1 with GE-Proton11-16. Neither rig reported an achieved rate while paused. At 1× and 2× requested, Windows recorded 1.00000× and 2.00000×, and Ubuntu recorded 0.99825× and 1.99855×. With an injected unknown scripts hash, each rig retained 99 frames and one manual bookmark. Ubuntu retained 12 frames with missing clock readings during an injected failure at exit. Windows exercised the fault and unload separately. Both rigs captured a second mission with a fresh baseline. [PR #78](https://github.com/SEARATS/sp-sounding/pull/78) includes the scripts hash, trace excerpt, and cleanup retest results.

Combined full run `Sounding.dll` SHA-256 `e2cd1222257f455876cd9fc1c558fafb216355ec95a829244d8549eaf951349e`

## 1.3c · Qualify counters by source, units, and availability

At `0044630841cae138aa95f275d1506793fca4c0aa`, all 11 package checks and six targeted modes passed on Windows x64 with .NET SDK 10.0.402. The fixture retained valid zeros, isolated three failing readers, and kept 4,096 GPU observations separate. The allocation test passed 100 fresh processes after isolating its measurement loop, and all 60 injected allocations failed the check as expected. [Task #14](https://github.com/SEARATS/sp-sounding/issues/14) · [PR #79 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/79)

Sea Power 0.9.3-261116 x64 ran through Keel 0.9.0 on Windows 11 Pro build 26300 and Ubuntu 26.04.1 with GE-Proton11-16. Across the combined run and cleanup retest, main and render CPU timing continued through 4,966 intervals, including 797 rows with an injected draw failure. Audio memory was zero, and graphics memory was unavailable. Windows private bytes matched four independent polls. Three working-set polls matched exactly, and one differed by 4,096 bytes. Proton process memory remained unverified and GPU timings were all sentinels.

In a follow-up, draw calls, batches, and triangles were absent together in 8 of 1,708 fallback intervals on Ubuntu and 1 of 1,708 on Windows. Each guest had 2,252 primary intervals without gaps. All four instrumented gaps showed empty running recorders followed by two arrivals per independent recorder. Keep `NoSample` for the missing interval. [Rendering evidence and limitations](../building.md#check-counter-availability)

- Combined run `Sounding.dll` SHA-256 `e2cd1222257f455876cd9fc1c558fafb216355ec95a829244d8549eaf951349e`
- Committed build, cleanup retest, and follow-up `Sounding.dll` SHA-256 `815f8ee847f26d1a574637cac07419b85d5be0dc19adf7fa69fb74931909693d`

## 1.4a · Reduce frames into reproducible statistics

On Windows x64 with .NET SDK 10.0.402, the Release build at `59b3b6ecb03b237391cf0a4092a5ff99b4f3a280` passed all 12 offline checks. At 3,000 Hz the live and frozen fixture agreed on 102 positive intervals totaling 5,351 ticks across a five-second gap. Median, p95, p99, and maximum were 51, 97, 150, and 151 ticks. Exactly 52 intervals exceeded the 60 FPS budget, and two met the inclusive 50 ms hitch threshold. Three checkpoints distinguished missing data and zero. Overwritten history stayed out of the ranks. One reduction read each retained row once. [Task #16](https://github.com/SEARATS/sp-sounding/issues/16) · [PR #80 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/80)

`Sounding.dll` SHA-256 `4741e0bc91bbb19a802244fd9e54397b98450f456b399ac9096c0dfdc4ef1ed1`

## 1.4b · Publish the versioned JSON and CSV capture

On Windows x64 with .NET SDK 10.0.402, the Release build at `38e7489dce4d0658d69cdc0e7491b8d5fb333eb3` passed all 13 offline checks. The writer closed seven streams before publishing by sibling rename. Quoting, UTF-8, invariant numbers, label filtering, and four spreadsheet formula prefixes passed. Queue rejection, pre-dispatch cancellation, and a canceled wait preserved ownership. Injected write, flush, and close failures returned the original recording for retry. A real staging lock preserved both the write and cleanup errors. [Task #17](https://github.com/SEARATS/sp-sounding/issues/17) · [PR #81 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/81)

`Sounding.dll` SHA-256 `2f2f1f4baf5d43265b917c641382ac5eb995b3ca6bc3b21c0003847d1ba9e7be`

## 1.4c · Reopen a capture offline and recover a failed export

On Windows x64 with .NET SDK 10.0.402, the Release build at `4e4a8edf656314986d26cfb114fefdfda74fa1eb` passed all 14 offline checks. The Windows and WSL Ubuntu x64 .NET 10.0.13 readers agreed on the selected frame, marker sequence, missing reasons, and original ticks. A new minor schema with additive fields opened, and an incompatible major was rejected. Windows exercised denied writes and a sharing violation. A disposable writer interrupted immediately before rename left only hidden staging data. A second interrupted after rename left a readable export. Conflicting names preserved the earlier files.

An actual 64 KiB tmpfs capacity limit returned error 28. Retry on larger storage kept the same ID, 4,096 frames, and selection 100. Windows reopened that Linux-written capture. One WSL Windows-mount staging attempt returned access denied. Six more writer and six reader runs on that mount passed. The cause of that single error remains unknown. [Task 1.5c](#15c--retail-baseline-and-reopen) later verified retail export and reopen on both rigs. [Task #18](https://github.com/SEARATS/sp-sounding/issues/18) · [PR #82 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/82)

`Sounding.dll` SHA-256 `d56af1047332fa1308541a5521f2d6fd72dbd6fe14b631ced13e3d29b32f19b3`

## 1.5a · Capture view model checkpoint

On Windows x64 with .NET SDK 10.0.402, the Release build at `020bb589e8f497cacd13f8acc4ae105085b337e7` passed all 15 offline checks and ten additional view runs. Four shared updates covered the first second. The first 20 intervals gave 80 FPS, and a 60 ms hitch survived a faster frame in the same column. Switching to fallback cleared the graph until a new interval yielded 50 FPS. The warmed model made 39 updates in 10,000 polls at 1,001 Hz with zero managed bytes on the calling thread. Hidden idle views skipped the clock.

Frame 2 stayed selected across hide, reopen, and a queued export. The offline reader agreed. After Finish and re-arm, all five histories became collectible with the model still reachable. This checkpoint covered the model only. The [native review case](planned-tests.md#open-cases-and-evidence) was completed in [the next check](#15a--native-views-and-frozen-review). [PR #83 and reproduction commands](https://github.com/SEARATS/sp-sounding/pull/83)

`Sounding.dll` SHA-256 `f84ead18ef805549307a7fde75a396daf7456ae7b62ed679307e2b33ba2da81d`

## 1.5a · Native views and frozen review

[Task #20](https://github.com/SEARATS/sp-sounding/issues/20) · [PR #85 and reproduction steps](https://github.com/SEARATS/sp-sounding/pull/85)

At `858037d7bcd6a2d52e246a6ac762117b3ffe89d1`, SDK 10.0.402 on Windows x64 passed 17 Release checks, five repeats each for the views, panel, and GPU clock, and eight offline reads. The shared model counted four updates in one second and zero managed bytes over 10,000 warmed polls. The markup fixture checked the final **Not implemented** label. This static wording was the only runtime change after the last paired guest run.

Both guests used Steam, Intro 01 Red Sea Breakout, Sea Power 0.9.3-261116 x64, D3D11, Keel 0.9.0, BepInEx 5.4.23.2, and Rigging 1.0.1 at 1920 × 1080. The configurations were Windows 11 Pro 26300 and Ubuntu 26.04.1 on Wayland with GE-Proton11-16, WineD3D, and Mesa 26.0.8 D3D12. The game scripts SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- On tree `e1fc20ce2e09ea3752853122c070b2657ed147fa`, closing and reopening review during a held export preserved frame 704 on Windows and 425 on Ubuntu through publication and offline reopen. Finish and Discard stayed disabled during the write. All five histories became collectible after Finish and re-arm with the old window still reachable. Both compact displays let clicks through during play.
- On tree `90c90bb0d5f020175bc6b0b7969e126196d4d1b5`, recording continued while the panel was hidden. Windows showed 59.9 FPS and 16.7 / 17.4 ms frame median / peak. Ubuntu showed 38.5 FPS and 24.2 / 75.6 ms. The valid five-second timing statistics matched the retained observations. The affected Wine clock showed a warning and blank GPU cells. Both UTC folder prefixes matched recording start, and frames 1,160 and 318 reopened respectively. These instrumented runs did not measure game pacing.

| Build | Sounding.dll SHA-256 |
|---|---|
| Held export and reopen | `8bb3945bf50487aea70a093358adba16a12a3de6d9223cb96bdcd306b2bbc684` |
| Grid, medians, and UTC folders | `260b4f61d47bcbcf5192b972cc5811d2f716d936a2b4ad2201c3ef60d693f01f` |
| Final offline build | `878448d6c3e7a9b1db75204472a881d2d5fa0fb99722f0339a5778e6a6472455` |

## 1.5b · Window placement, input, and recovery

[Task #21](https://github.com/SEARATS/sp-sounding/issues/21) · [PR #86 and reproduction steps](https://github.com/SEARATS/sp-sounding/pull/86) · [Window checks](../building.md#check-window-close-transfer-and-recovery)

At `73b03e56069c5f6836c4fb7feb3993e7829a3b56`, .NET SDK 10.0.402 on Windows x64 passed 17 Release checks and five additional runs each of the panel and view fixtures. The shared model refreshed four times in one second and allocated zero managed bytes in the warmed loop.

Both Hyper-V guests ran Intro 01 Red Sea Breakout at 1920 × 1080 with a partitioned RTX 3090, host driver 32.0.15.9579, Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, D3D11, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, Keel 0.9.0, and Rigging 1.0.1. Each guest ran native, Alternative Game Interface 2.10.0, and Pop-Out Windows 2.1.0 separately at 100% UI scale, both mods together at 110%, and a control without Sounding.

Across eight candidate starts, all 34 transfers preserved identity. Each view closed independently, locked displays passed clicks through, and the selected frame survived resizing to 1600 × 900 and back. AGI alone saved the managed overlay position. The 315 backed-up Steam files on each guest matched before and after re-enabling sync.

- Windows 11 Pro 26300 used one display. The export reopened at frame 767, and review retained that selection in mission two.
- Ubuntu 26.04.1 on GNOME 50 Wayland with GE-Proton11-16, WineD3D, and Mesa 26.0.8 D3D12 used a temporary virtual second display. Disconnecting it recovered frame 43. The export reopened on Windows at 43 with the GPU warning intact. Stepping back selected frame 42, which survived the mission change. A second disconnect recovered all three views during recording.

The 72% background trial lost contrast. The warmed brush loop measured zero managed bytes over 256 changes per guest. Rendering cost and pacing remain unmeasured by this trial. Keep the fixed background pending [4.3a](https://github.com/SEARATS/sp-sounding/issues/63). Physical monitor loss, Windows multi-monitor behavior, a failed transfer in the real mod, and cold restarts with each mod’s saved desktop remain for [4.3c](https://github.com/SEARATS/sp-sounding/issues/65).

- `Sounding.dll` SHA-256 `8c7a0744df9c0b327fbe10c19af0cb4638d0b14b22dcf405db0b881c105353c9`
- `Seapower-Scripts.dll` SHA-256 `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`

## 1.5c · Retail baseline and reopen

[Task #22](https://github.com/SEARATS/sp-sounding/issues/22) · [PR #88, reader results, and pacing tables](https://github.com/SEARATS/sp-sounding/pull/88) · [Baseline procedure](../building.md#qualify-the-retail-baseline)

The tested tree was `5fbf765c77a13b5b32102370571c8d7a48e33dfa` plus the five documentation edits in `3ab9d1e705ec4f1301ed4af92e2478d72acd0bde`. SDK 10.0.402 passed 17 Release checks and seven targeted modes. Both rigs used the [1.5b package, game hash, and configurations](#15b--window-placement-input-and-recovery) with native views, one display, a 60 FPS target, and VSync off. These results predate the mission clock recovery fix.

In Intro 01 Red Sea Breakout, both guests recorded pause, 1×, and 2× play. A separate recording failed the draw-call reader and started a new segment on the primary heartbeat. All four exports reopened on the originating guest and the host with matching capture IDs, UTC starts, markers, selected intervals, and segments. The overlay’s FPS, medians, and peaks agreed with the recorded observations.

| Guest | Mission frame / total | Fault frame / total in capture | Draws marked `ReadFailed` | GPU observations |
|---|---:|---:|---:|---|
| Windows 11 Pro 26300 | 336 / 439 | 338 / 451 | 407 | 880 positive receipts and 10 sentinels |
| Ubuntu 26.04.1, GE-Proton11-16 | 52 / 127 | 133 / 298 | 268 | 425 sentinels with the Wine clock warning |

The Ubuntu mission’s 59.5357 ms hitch triggered the automatic tail. Both fault recordings kept CPU timing, batches, and triangles, and retained the segment 2 selection into mission two. On Windows, the second load logged a null map texture and the Tactical Display lacked terrain in the retained screenshot. Review and exit worked. The control used different dwell times. The cause remains open under [#64](https://github.com/SEARATS/sp-sounding/issues/64).

Three matched sets per rig yielded 5,028 Windows DXGI intervals and 3,350 Ubuntu Mesa intervals. Each fresh process contributed seven measured seconds. On Ubuntu, hidden recording increased median paired p95 and p99 over idle by 0.70 and 1.00 ms. On Windows, showing the overlay increased median paired p99 by 0.3647 ms within run variation. [#63](https://github.com/SEARATS/sp-sounding/issues/63) owns the sustained, uncapped comparison.

## Clock recovery and visible fallback

[Task 1.3b · #13](https://github.com/SEARATS/sp-sounding/issues/13) · [PR #89, procedure, and trace excerpts](https://github.com/SEARATS/sp-sounding/pull/89) · [Offline regression](../building.md#check-the-mission-clock)

At `79c13d8baae0a029562d25031ba8df33fc42f173`, the Windows x64 build with SDK 10.0.402 passed 17 checks and seven targeted modes. The new fixture reproduced a missed rewind on the previous implementation. After the fix, only a same-scene rewind created a reset. A failed first read after a scene change cleared the old clock. Forward and backward recoveries survived export, Finish, and reopen. The warmed loop still made 10,000 reads over 10,000 pulses with zero measured managed allocations.

Each [1.5c rig](#15c--retail-baseline-and-reopen) ran Intro 01 once with the same new DLL and a separate observer. With the mission paused, the observer supplied controlled readings to Sounding, then removed its heartbeat. Each export kept frames 4 and 9 as failed readings with no time or rate. Forward recovery stayed in segment 1. Frame 10 started segment 2 at the rewind, and frame 17 started segment 3 at the fallback switch.

| Rig | Gap at reset | First complete rate after reset | Gap at fallback switch |
|---|---:|---:|---:|
| Windows 11 Pro 26300 | 16.6703 ms | 0.999994× | 17.6907 ms |
| Ubuntu 26.04.1, GE-Proton11-16 | 22.5045 ms | 1.000000× | 31.1998 ms |

Both panels displayed `UpdateFallback` for the latest segment. Frame review showed segment 2 and `ClockReset` at frame 16, then segment 3 and `BoundaryChanged` at frame 29. Both exports reopened on the host with 29 frames, five markers, the same capture ID, and frame 29 selected in segment 3. Ubuntu retained the Wine GPU clock warning. These short checks did not measure pacing.

- `Sounding.dll` SHA-256 `f856f945d1a80ac039d5d659a440bb736aa98f08ae0089fa3256aa17af0ef0a2`
- `Seapower-Scripts.dll` SHA-256 `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`
