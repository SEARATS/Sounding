# Milestone 2 verification

This summary links the accepted results to the [recording checks](planned-tests.md#recording-and-integration), [code documentation checks](planned-tests.md#milestone-2-code-documentation), and [implementation plan](../implementation-plan.md). Each PR includes reproduction steps and limits on the claims.

## 2.1 prerequisite · Keel compatibility and versioning

[Task #90](https://github.com/SEARATS/sp-sounding/issues/90) · [PR #132 and evidence](https://github.com/SEARATS/sp-sounding/pull/132) · Tested [09bce9f](https://github.com/SEARATS/sp-sounding/commit/09bce9f224a4cfcadbd1dbae821510a3244dfde2) · Build `0.2.1.1`

| Artifact | SHA-256 |
|---|---|
| Sounding.dll on the build host and both guests | `7f305ad1bc29266bfd1518419f5cfad7d85350e6f42ba9e1bb79dd5ad126d663` |
| Seapower-Scripts.dll on both guests | `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44` |

- **Offline.** On Windows 10 Pro 19045 x64 with .NET SDK 10.0.402, the Release build and package completed without warnings or errors. All 17 checks passed twice. Unsupported Keel versions and APIs blocked startup or released active hooks. Pending startup and report ownership blocked input. Compatible 0.9.0 and simulated 0.10.0 passed. The fixture observed no additional searches, snapshots, or focus reads in 10,000 settled idle frames. Metadata and manifests retained all four version components. Isolated version mismatches failed as expected. Both historical 0.1.0 recordings from #89 reopened unchanged.
- **Retail.** Both rigs ran Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, and starter 1.0.0 at the native 1920 × 1080 main menu on a partitioned RTX 3090. Windows 11 Pro 26300 used D3D11. Ubuntu 26.04.1 used Wayland, GE-Proton11-16, and WineD3D.
- **Outcome.** Both rigs showed 0.2.1.1 in the visible and text reports. Discovery ran once. The shortcut was ignored during the report and then armed, disarmed, and re-armed. Exiting armed released the session once. Keel alone reached the menu without Sounding activity. File restoration and Steam Cloud sync passed. These startup checks leave whole-game pacing and startup latency unmeasured.

## 2.1 prerequisite · Session and capture identities

[Task #91](https://github.com/SEARATS/sp-sounding/issues/91) · [PR #133 and evidence](https://github.com/SEARATS/sp-sounding/pull/133) · Tested [51efaa2](https://github.com/SEARATS/sp-sounding/commit/51efaa27f365a9dac96f4b98385dae2359dde42e) · Build `0.2.2.1`

Sounding.dll SHA-256 was `38ab1b7f53a0f03f26fc6f7379954724fc8614177a51188c286417e07ffbc5ae`. On Windows 10 Pro 19045 x64 with .NET SDK 10.0.402, the Release build and package completed without warnings or errors. All 18 offline checks passed twice, and all 30 standalone identity runs passed.

- **Recorder.** A fresh GUID on enable consumed no number. Four arms, 10,000 idle polls, and 10,000 samples required one session reservation. Segment changes, freeze, failed export, retry, and reopening retained both GUIDs. Finish, Cancel, and Discard cleared the current capture. The counters grew past 9999 and refused to wrap.
- **Persistence.** Conflicting primary, backup, directory, and manifest evidence of 142, 147, 150, and 120 yielded 151. Loose, checkpoint, and ZIP evidence advanced numbering. Recovery retained damaged originals, compatible additions, and gaps. The second process lost contention. Exiting with primary 42 and backup 41 led to 43 on restart. A failed backup replacement consumed 44, and the next arm received 45.
- **Failure and compatibility.** Protected state remained intact. Manual recording retained the temporary identity after storage recovered. Automated recording refused unsafe allocation. Both #89 retail captures reopened unchanged. First-arm latency, physical power loss, and game pacing remain unmeasured. [#25](https://github.com/SEARATS/sp-sounding/issues/25) covers player integration.

## 2.1a · External Control handshake

[Task #25](https://github.com/SEARATS/sp-sounding/issues/25) · [PR #134 and evidence](https://github.com/SEARATS/sp-sounding/pull/134) · Tested [d76c758](https://github.com/SEARATS/sp-sounding/commit/d76c7587ff0a67b0f76c72c798e042a97d58e5ad) · Build `0.2.3.1`

Sounding.dll SHA-256 was `8343185ae361eeab1fb5f8e30dd35d95a7910e2e3410552681c19a8fe508b5b0` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Windows 10 Pro 19045 x64, .NET SDK 10.0.402, and Release. All 19 checks passed twice, and all 20 repeated handshake runs passed. Both #89 captures reopened unchanged. Disabled control made zero attempts in 10,000 ticks. Protected files survived, transient failures recovered at five-second intervals, and a competing process could still record manually.
- **Retail.** Sea Power 0.9.3-261116 x64, BepInEx 5.4.23.2, and Keel 0.9.0 on Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D. Steam used a separate library with mixed case and spaces under Proton. On each guest, three launches verified forced enable, forced disable, and saved enable with protected numbering state. Snapshot and panel references matched. A second recorder process lost the lock, made one attempt, and retained manual numbering. The handshake reported no command readiness in this build.
- **Restoration.** Both guests released the owned snapshots, matched 315 Steam files, and returned to synced, powered-off state. The Unity log writer warning also appeared in #90 omission controls. Live commands start with [#26](https://github.com/SEARATS/sp-sounding/issues/26).

## 2.1b · Shared recorder commands

[Task #26](https://github.com/SEARATS/sp-sounding/issues/26) · [PR #135 and evidence](https://github.com/SEARATS/sp-sounding/pull/135) · Tested [25c8fd2](https://github.com/SEARATS/sp-sounding/commit/25c8fd2f129135a13b19f8e03cd54222339868d5) and [final fixtures](https://github.com/SEARATS/sp-sounding/commit/56a432e3bcd01bf62ef9f319bde9865922113db2) · Build `0.2.4.1`

Sounding.dll SHA-256 was `e8ca7f6f9a6097f94bc05a221e6e55353f66beb17f9a6c38cb9bdb63018cc944` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Release on Windows 10 Pro 19045 x64 with .NET SDK 10.0.402 passed all 20 checks twice and 15 standalone command runs. Disabled, 100 ms, and 200 ms control made 0, 100, and 50 polls in ten simulated seconds. Pending publication preceded execution. Observers completed during Stop. Export failure, retry, and takeover preserved the named capture. Both #89 recordings reopened unchanged.
- **Retail.** The same Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, and Keel 0.9.0 ran on Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D. Each rig returned 26 matching replies and six exports that reopened across three launches. The menu and paused Intro 01 tests covered explicit freeze-on-hitch, focus changes, live queries, ownership, confirmed takeover, release, and bookmark metadata. Both guests restored settings and matched 315 Steam files.
- **Pacing.** None of six manual menu windows had a 50 ms hitch. Proton p95 was 17.160 ms disabled, 18.555 ms at 100 ms, and 17.356 ms at 200 ms. [#34](https://github.com/SEARATS/sp-sounding/issues/34) owns fixed-scene repetition before drawing a pacing conclusion.

## 2.1c · Deterministic replay and recovery

[Task #27](https://github.com/SEARATS/sp-sounding/issues/27) · [PR #136 and evidence](https://github.com/SEARATS/sp-sounding/pull/136) · Tested [b96915c](https://github.com/SEARATS/sp-sounding/commit/b96915c9c17e41f724187778ef78b8b0f3d5d608) and [final fixtures](https://github.com/SEARATS/sp-sounding/commit/abe2e4c7e9181c025ce1fde6f60feb20c3eab92c) · Build `0.2.5.1`

Sounding.dll SHA-256 was `c6663a73a58f9620c322b26c38078d0fb5a9211267f4be4356d9b66a6f9cd992` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Release on Windows 10 Pro 19045 x64 with .NET SDK 10.0.402 passed all 22 checks twice, plus ten standalone runs each for replay and housekeeping. The fixtures covered lost replies, admission during a publication outage, conflicting requests, competing observers, quarantine, and bounded cleanup. Both #89 recordings reopened unchanged.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, and Keel 0.9.0 ran on Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D. At 100 ms each rig returned 59 matching replies, six identical replays, and six matching lookups. Status and Capabilities completed before the deliberately delayed Stop, which took 6.257 s on Windows and 6.270 s under Proton. The Windows and Proton exports reopened with 230 and 235 frames, respectively, and one bookmark each. Both rigs matched 315 Steam files after restoration.
- **Limits.** A real hitch during the first Windows round advanced the revision while the test observer expected a constant value. The corrected observer accepted that transition on the same plugin. [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains native Linux client contention and the matched pacing comparison.

## 2.1d · Freeze, Cancel, Discard, and Export

[Task #95](https://github.com/SEARATS/sp-sounding/issues/95) · [PR #137 and evidence](https://github.com/SEARATS/sp-sounding/pull/137) · Tested [bf38707](https://github.com/SEARATS/sp-sounding/commit/bf387074a7cdf16b2952df7526741d1b1554e7db) · Build `0.2.6.1`

Sounding.dll SHA-256 was `8b605e880120e218c9b5e85a15bc12cb7c79a7e7a40494f1f38ed00679cae265` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Release on Windows 10 Pro 19045 x64 with .NET SDK 10.0.402 passed 22 checks twice and 50 focused repetitions. Tests covered the two-second cutoff without a heartbeat, confirmation, stale input, ownership, failed publication, retry, and replay. Both #89 captures reopened unchanged.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D each completed 62 matching replies, seven exact replays, and seven recovery lookups. Status and Capabilities completed during a deliberately delayed Export. External and manual exports reopened with 131 and 207 frames on Windows and 130 and 206 under Proton. All four had two-second tails and zero tail drops. Each rig matched 315 Steam files after restoration.
- **Limits.** The first Windows observer hit a sharing violation during snapshot replacement. Sharing reads, writes, and deletes with bounded retries let the helper complete the repeat on the same package. [#104](https://github.com/SEARATS/sp-sounding/issues/104) covers client handling. [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains matched pacing and native Linux contention.

## 2.2a · Continuous recording and scenario tracking

[Task #29](https://github.com/SEARATS/sp-sounding/issues/29) · [PR #138 and evidence](https://github.com/SEARATS/sp-sounding/pull/138) · Tested [026f809](https://github.com/SEARATS/sp-sounding/commit/026f80947b74b4deff56af4780e875b574d56415) · Build `0.2.7.1`

Sounding.dll SHA-256 was `70303a42b72d8df3f87edc8daf23a58a153a2a22bcc26a9f7d625af848efcacc` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Release on Windows 10 Pro 19045 x64 with .NET SDK 10.0.402 passed 23 checks twice and 50 focused repetitions. The tests covered both defaults, the exact 50 ms threshold, replay, takeover, separate event and bookmark loss, and five transitions through rollover. Both #89 captures reopened unchanged.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D each returned 21 matching replies. The closed panel, open panel, and unfocused game each recorded all three injected stalls while sampling continued. The Windows and Proton runs recorded 8,908 and 8,942 frames, respectively, with five transitions and two bookmarks each. All six exports reopened. Both rigs matched 315 Steam files after restoration.
- **Limits.** The larger history added 135,336 bytes per recording. The warmed rollover loop allocated zero bytes. A development replacement error and a Cancel timeout did not recur in package verification. [#101](https://github.com/SEARATS/sp-sounding/issues/101) retains campaign and editor verification. [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains matched pacing checks.

## 2.2b · Periodic checkpoints

[Task #30](https://github.com/SEARATS/sp-sounding/issues/30) · [PR #139 and evidence](https://github.com/SEARATS/sp-sounding/pull/139) · Tested [271224b](https://github.com/SEARATS/sp-sounding/commit/271224ba610f2711f734e5b7a879a0ff506644b5) · Build `0.2.8.1`

Sounding.dll SHA-256 was `882dc551b2fc1f7feb6b574d4ec690e0c2fb84527cb94148f5939fcd6e29009c` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Release on Windows 10 Pro 19045 x64 with .NET SDK 10.0.402 passed 26 checks twice and 50 focused repetitions. The expanded [delayed failure fixture](https://github.com/SEARATS/sp-sounding/commit/7ca0f908843947178239c6f20fdd088a9ca9e063) passed the full suite and ten more checkpoint repetitions. Across 9,000 frames it preserved `0001`, skipped three deadlines, and recovered at `0006`. The 3,200,243-byte synthetic publication took 36.690 seconds including pacing. Both #89 captures reopened unchanged.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D each returned 18 matching replies. After a collision at `0002`, both published `0003` and kept sampling at the two-save limit. All 24 digests matched across eight checkpoints. All four finals reopened. Both rigs matched 315 Steam files after restoration.
- **Limits.** The 33-second menu comparisons recorded no intervals at or above 50 ms. Logical write peaks sampled over one second were 572,472 bytes on Windows and 582,110 on Proton. Physical I/O, broader workload pacing, and storage failure qualification remain open under [#34](https://github.com/SEARATS/sp-sounding/issues/34) and [#114](https://github.com/SEARATS/sp-sounding/issues/114).

## 2.2c · Interrupted recording recovery

[Task #31](https://github.com/SEARATS/sp-sounding/issues/31) · [PR #140 and evidence](https://github.com/SEARATS/sp-sounding/pull/140) · Tested [80b0855](https://github.com/SEARATS/sp-sounding/commit/80b085555205bac334672a3a5d14a31589e5d998) as `0.2.9.1` and [0b581dc](https://github.com/SEARATS/sp-sounding/commit/0b581dcacacb9b0e2efd668c7a693682dbc324be) as `0.2.9.2`

Sounding.dll SHA-256 matched across the host and both guests for each build. The hashes were `fa85c762adcad8a515beb9c0fce9fe63ebba5934f020956a551e58450c0f9558` and `8b67c423533b92ca06df2a4046b979175c78ddf8c3e1e3f42ba3ca8329c69466`, respectively. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Release on Windows 10 Pro 19045 x64 with .NET SDK 10.0.402 passed 29 checks twice per build. Interruption before and after publication, isolated recovery, unknown tails, a known 120-second gap, replay, access denial, and explicit retry passed. Both #89 recordings and six #30 collections reopened. The second build reproduced all ten first-round collection reports without changing the files.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D each completed three starts on the first build. Interrupting the second checkpoint preserved only the first, with 1,798 frames on Windows and 1,793 on Proton. Interrupting the first left no completed checkpoint. Both tails were unknown. On each rig, a new request after a failed export published once, Discard preserved the final, and normal close during recording confirmed interruption.
- **Correction and limits.** One more start per rig on `0.2.9.2` verified the panel showed the previous warning beside the new counts. All 13 replies and nine digests per rig matched. Both rigs matched 315 Steam files after restoration. Broader interruption, pacing, and storage qualification remain under [#35](https://github.com/SEARATS/sp-sounding/issues/35), [#34](https://github.com/SEARATS/sp-sounding/issues/34), and [#114](https://github.com/SEARATS/sp-sounding/issues/114).

## 2.2d · Final capture schema and integrity

[Task #96](https://github.com/SEARATS/sp-sounding/issues/96) · [PR #141 and evidence](https://github.com/SEARATS/sp-sounding/pull/141) · Tested [82e89be](https://github.com/SEARATS/sp-sounding/commit/82e89beabd698c770d6e82ac310dbb6394df796a) as `0.2.10.1` and [28a4ae0](https://github.com/SEARATS/sp-sounding/commit/28a4ae0b7a28f539557b6bd1f80250393f6e68dd) as `0.2.10.2`

Sounding.dll SHA-256 was `15dcb00b4dc1297c0d44f53df70f6ec44b874ab3980f9ba54e3cbaa473d7488a` for the first build and `bdb0b071ccd68ef2233749a7c4395a6fcaf07d2e364a69ac68c327f21528a332` for the second on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Release on Windows 10 Pro 19045 x64 with .NET SDK 10.0.402 passed 32 checks on the first build. Additional damage cases prompted checks of provider evidence and trend totals even after recomputing hashes. The second build passed all 32 checks twice, 25 focused repetitions, and the documentation rebuild. Six historical schema 1.0 and 1.1 recordings reopened unchanged.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D each returned 13 matching replies and 22 verified digests. Explicit retry published once after a destination conflict. The long recordings retained 720 frames each from 4,570 and 4,566 total, respectively. All four finals validated. All ten damage cases on copies matched expectations. Both rigs matched 315 Steam files after restoration.
- **Limits.** Relative to #140, median simulated update time increased 17.5 ns with checkpoints off and 4.3 ns with them on. Steady sampling allocated zero managed bytes. Matched game pacing remains under [#34](https://github.com/SEARATS/sp-sounding/issues/34). The Windows host rejected a linked directory but could not create a file symlink. [#97](https://github.com/SEARATS/sp-sounding/issues/97) carries the file-link case.

## 2.2e · Compressed capture packaging

[Task #97](https://github.com/SEARATS/sp-sounding/issues/97) · [PR #142 and evidence](https://github.com/SEARATS/sp-sounding/pull/142) · Tested [92c3db5](https://github.com/SEARATS/sp-sounding/commit/92c3db568d4a56d9bf6436e74668981534e66a40) and [43d26c3](https://github.com/SEARATS/sp-sounding/commit/43d26c36253945d72be796be8394047e0f506d13) · Build `0.2.11.1`

Sounding.dll SHA-256 was `294fb1328c4c7b00365f93959f9ddc4391975fad6f757864c3323f53efb0ef4c` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Release on Windows 10 Pro 19045 x64 with .NET SDK 10.0.402 passed 35 checks twice, 25 focused repetitions, and the documentation rebuild. Ubuntu under WSL with .NET 10.0.13 passed ten checks, including rejection of a file symlink and a linked ZIP entry. Frozen data produced identical originals in both formats. Mixed libraries, locked retries, and interruption around rename passed. Six schema 1.0 and 1.1 recordings reopened unchanged.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and two runs on Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D each returned 13 matching replies, two independent checkpoints, one ZIP on retry, and a plain second recording. All 22 digests per run matched. All 18 damage cases on copies behaved as expected. Both guests matched 315 Steam files after restoration.
- **Limits.** Estimated combined application writes stayed below 137,000 bytes in one second and 240,000 in ten seconds for this workload. The first Proton game process stalled after Sounding released its controls and required termination. The repeat exited normally. The cause is unknown. [#35](https://github.com/SEARATS/sp-sounding/issues/35) retains the exit check, and [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains matched pacing.

## 2.2.1a · Investigation phase hierarchy and lifecycle

[Task #98](https://github.com/SEARATS/sp-sounding/issues/98) · [PR #143 and evidence](https://github.com/SEARATS/sp-sounding/pull/143) · Tested [4ff52e5](https://github.com/SEARATS/sp-sounding/commit/4ff52e51ee788589cbd24aa0da7d02e499c4a67a), [c7946fd](https://github.com/SEARATS/sp-sounding/commit/c7946fd199d13e1c7a76123707a7aed13b0a5629), and [7b7c56d](https://github.com/SEARATS/sp-sounding/commit/7b7c56d34471eab694c8262934b5d1e73fa6e4d4) · Build `0.2.12.1`

Sounding.dll SHA-256 was `16f628007a6474cb31362af372edd6036b4d1c60a1e49ae3b4f6b08d156b184d` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Windows x64 and .NET SDK 10.0.402 passed all 37 checks on the rebuilt head and 20 focused repetitions. Ubuntu under WSL with .NET 10.0.13 passed both portable checks. Eight levels, 256 records, pinned closes, replay, takeover, early Stop, Tail cutoff, and independent retention passed. At capacity, 100,000 warmed frame samples allocated zero managed bytes and requested no snapshot updates.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D each returned 44 matching replies, including two exact retries and six expected refusals. The root survived focus loss, pause, and five scenario transitions. All 23 bookmarks matched on each rig. Both ZIPs reopened unchanged. Both games exited normally.
- **Limits.** The second briefing repeated the previous paused reading on each rig. [#101](https://github.com/SEARATS/sp-sounding/issues/101) tracks the display check. An early session reservation failure did not recur in isolated repetitions. [#114](https://github.com/SEARATS/sp-sounding/issues/114) tracks that investigation. An early combined allocation and rollover assertion passed after separating the checks and warming the full path. With checkpoints enabled, the 12-pair median rose by 2.25 ns per fixture update. [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains game pacing qualification.

## 2.2.1b · Phase measurement and statistical accounting

[Task #99](https://github.com/SEARATS/sp-sounding/issues/99) · [PR #144 and evidence](https://github.com/SEARATS/sp-sounding/pull/144) · Tested [ed63b5c](https://github.com/SEARATS/sp-sounding/commit/ed63b5ccd92a99991e56e9f0c39474850b705d17) and [ec469d9](https://github.com/SEARATS/sp-sounding/commit/ec469d981cb14faca5b540b9678a1eb3106d99df) · Build `0.2.13.1`

Sounding.dll SHA-256 was `9244f92c534f661e5490b08bf4589fb5952966dda7dcd10b75792cffaaf36669` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Windows x64 with .NET SDK 10.0.402 passed all 39 checks and five repetitions of each of five focused commands. Ubuntu under WSL with .NET 10.0.13 passed four portable checks. The fixtures verified end-tick attribution, exact budgets, gaps, retained ranks, memory, and sealed cutoffs. At 256 records, each warmed 500,000-frame run allocated zero bytes at depths zero, one, and eight.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D completed six launches comparing #98 and #99 in both recording modes. All 24 ZIPs passed strict validation. Independent calculations matched all 204 candidate scopes, including nine memory metrics each.
- **Pacing remains open.** Proton p99 rose by 1.8899 ms in continuous mode and 1.3945 ms in freeze-on-hitch. In reverse order the increases were 0.9347 ms and 0.5217 ms. The animated menu and differing draw counts limit attribution. No interval reached 50 ms. Windows p99 fell in both modes. [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains fixed-scene qualification.

## 2.2.1c · Phase export, checkpointing, and recovery

[Task #100](https://github.com/SEARATS/sp-sounding/issues/100) · [PR #145 and evidence](https://github.com/SEARATS/sp-sounding/pull/145) · Tested [6b0ba73](https://github.com/SEARATS/sp-sounding/commit/6b0ba73ca755a154e7330ba07949afcc81a7998f) and [0d2e1cd](https://github.com/SEARATS/sp-sounding/commit/0d2e1cdfbe3e0bd24a942255483337f2fc61e431) · Build `0.2.14.1`

Sounding.dll SHA-256 was `40f4886701f42de69ffebf22abde40115012b13f3946cd66ce47d361ed23533f` on the host and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** Windows x64 with .NET SDK 10.0.402 passed 42 checks on each revision. Windows denied disposable symlink creation. Ubuntu under WSL with .NET 10.0.13 passed 17 focused checks. Directory and ZIP contents matched for all nine entries. The fixtures verified cutoff isolation, rollovers, interrupted recovery, retries, and damage detection.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 with Wayland, GE-Proton11-16, and WineD3D each returned 523 successful replies. The second isolated checkpoint held 248 completed and eight active phases. Both final ZIPs passed strict validation with 248 completed and eight truncated phases.
- **Limits.** Post-publication snapshot bursts reached 11.8306 ms on Windows and 18.7076 ms on Proton. [#34](https://github.com/SEARATS/sp-sounding/issues/34) covers naturally scheduled seals and pacing. [#35](https://github.com/SEARATS/sp-sounding/issues/35) covers guest interruption.

## 2.2.1d · Tabbed navigation and investigation controls

[Task #101](https://github.com/SEARATS/sp-sounding/issues/101) · [PR #146 and evidence](https://github.com/SEARATS/sp-sounding/pull/146) · Tested [7cb46aa](https://github.com/SEARATS/sp-sounding/commit/7cb46aabd1d46ba5441db461d1af85c5f2bedd5e) · Build `0.2.15.3`

Sounding.dll SHA-256 was `48ea1de898ab191eb985beda8bccf7383123e360596464816c7be28e8597910f` on the clean rebuild and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** SDK 10.0.402 on Windows x64 passed 44 checks. Ubuntu under WSL with .NET 10.0.13 passed 22 focused checks. Naming, shortened destinations, lock lifetimes, shortcut guards, takeover, and nested notes passed. Six alternating checkpoint pairs measured zero warmed managed bytes before a checkpoint was due.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, Pop-Out 2.1.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 on Wayland with GE-Proton11-16 and WineD3D exercised both modes, in-game controls, and Pop-Out. All nine ZIPs passed strict validation with ten completed phases and one truncated phase. Both second briefings showed **Waiting for clock** in the panel until play resumed.
- **Follow-up.** [#64](https://github.com/SEARATS/sp-sounding/issues/64) tracks a Windows map texture exception and an invisible Proton fallback after pausing the campaign during a floating transfer. The helper exported that recording. Drafts reappeared in the next mission. [#114](https://github.com/SEARATS/sp-sounding/issues/114) retains a Windows replacement failure that passed five retries. [#34](https://github.com/SEARATS/sp-sounding/issues/34) owns matched pacing checks.

## 2.2.1e · Phase review, frame navigation, and overlay

[Task #102](https://github.com/SEARATS/sp-sounding/issues/102) · [PR #147 and evidence](https://github.com/SEARATS/sp-sounding/pull/147) · Tested [f4323cf](https://github.com/SEARATS/sp-sounding/commit/f4323cf59d86935c59dccd024e894dfa3eca8a8c) · Build `0.2.16.2`

Sounding.dll SHA-256 was `5e3cdd702d7b0ad3b8d27bab60b63860f869612318bd1d8b75035345bc765169` on the clean rebuild and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** SDK 10.0.402 on Windows x64 passed 46 checks. Ubuntu under WSL with .NET 10.0.13 passed 23 focused checks. Exclusive skipped frames 301–600 in both directions. Tests covered retained ties, missing targets, rollover, checkpoint recovery, and review under External Control.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, Pop-Out 2.1.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 on Wayland with GE-Proton11-16 and WineD3D exercised both modes, the overlay, and transfer. All eight ZIPs across both builds passed strict validation. [Build 0.2.16.1](https://github.com/SEARATS/sp-sounding/commit/1735901420af0b8b7cbce456308e470785b2309b) (`917f990de8dce36e7367fc0fc7bb2b405a144d5c30a486c42dc982a0726c188c`) clipped the floating footer on Proton. The corrected build kept the controls visible and matched independent frame, budget, and percentile calculations in all four recordings.
- **Follow-up.** At capacity, live review added about 240–244 µs per model refresh at 4 Hz over #101 with zero warmed loop allocations. [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains matched pacing and the separate native .NET control contention discrepancy under WSL. [#64](https://github.com/SEARATS/sp-sounding/issues/64) tracks the footer regression, the Windows map texture exception, and wider UI coverage.

## 2.2.1f · Recording annotations and retrospective bookmarks

[Task #103](https://github.com/SEARATS/sp-sounding/issues/103) · [PR #148 and evidence](https://github.com/SEARATS/sp-sounding/pull/148) · Tested [9487de6](https://github.com/SEARATS/sp-sounding/commit/9487de629a923cd998bf819356224294d4b52a1e) · Build `0.2.17.1`

Sounding.dll SHA-256 was `4113889962af048c2e2ff223aff7239109ce4f5267f3d6b043d46e730f607bcc` on the tested rebuild and both guests. Seapower-Scripts.dll SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

- **Offline.** SDK 10.0.402 on Windows x64 passed 49 checks. Ubuntu under WSL with .NET 10.0.13 passed 26 focused checks. Matching ZIP and directory copies shared one annotation file. Conflicts, changed GUIDs, and interrupted saves preserved the original data. Adding 512 retrospective bookmarks wrote no draft bytes. The first save charged 196,395 bytes to the shared budget. An unchanged save and reopen charged zero.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, Pop-Out 2.1.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 reopened A0001 at frame 413. Ubuntu 26.04.1 on Wayland with GE-Proton11-16 and WineD3D reopened it at frame 290. Both rigs preserved Original and Annotated views across transfer, recovered from an interrupted save, and exercised Cancel, Save and Finish, and Discard Changes and Finish. Paths of 239 and 240 UTF-16 units succeeded, and 241 was refused. All four ZIPs passed strict validation, and all 32 file digests matched.
- **Follow-up.** Formatting four review labels allocated 72 additional bytes per refresh over #102. The warmed model loop allocated zero. [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains matched pacing and save measurements. The [CLI tasks](../implementation-plan.md#222--deliver-soundingclient-and-sounding-cli) from #109 through #112 cover inspection, Finish, export, and timed release. [#114](https://github.com/SEARATS/sp-sounding/issues/114) retains combined storage faults.

## Code documentation standard

[Task #149](https://github.com/SEARATS/sp-sounding/issues/149) · [PR #154 and evidence](https://github.com/SEARATS/sp-sounding/pull/154) · Tested [4a37f96](https://github.com/SEARATS/sp-sounding/commit/4a37f969fc51e881fef6bd3a7806e8d88806096b) · Build `0.2.17.1`

Windows x64 with SDK 10.0.402 built both projects without warnings, generated two well-formed XML files, and passed all 49 offline checks. The isolated fixture reported CS1570, CS1572, CS1573, and CS1574. The shared settings retained the SDK exclusions and added only CS1591. [Five project and build files](../implementation-plan.md#milestone-2-code-documentation) received headers and review.

The three Workshop files matched a fresh build of [a8e36cb](https://github.com/SEARATS/sp-sounding/commit/a8e36cbcc59f3fd495861f3f1b1f472a8486da5d). Sounding.dll SHA-256 was `69c0263475f378bed80185289546265379507220f2a9c4a7e6063b36f13d4a00`. Restoring only the earlier line endings in the embedded Panel.xaml reproduced the retail hash from #103. This offline task introduced no runtime change.

## Independent client and External Control communication

[Task #104](https://github.com/SEARATS/sp-sounding/issues/104) · [PR #155 and evidence](https://github.com/SEARATS/sp-sounding/pull/155) · Tested [81c046e](https://github.com/SEARATS/sp-sounding/commit/81c046e5f474b11f5fd8fe56bd80254edc9a0a7c) · Build `0.2.18.2`

Sounding.dll SHA-256 was `42a63becf327d6aebe5f5af43048e7d2c0282f9642b0583908f260eb6fdf3f60`. Sounding.Client.dll SHA-256 was `d9bbea01827bb413a831b52da80723bcedd213164e490c1593b817b58c8207f2` at the tested output path.

- **Offline.** Windows x64 with SDK 10.0.402 passed 49 existing checks and five independent client groups. Native .NET 10.0.13 on Ubuntu under WSL and in the guest passed all five groups. The Windows guest read 249 complete generations during 250 overlapping reads, reported one bounded failure, and obtained final revision 256 without submitting a mutation. The corrected build checked native and player paths separately at 239, 240, and 241 UTF-16 units.
- **Retail.** Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 on Wayland with GE-Proton11-16 and WineD3D matched the active installation, including a custom Steam library under Proton. Status 43 and Capabilities 44 completed during Export 42. Finish 45 was rejected, lookup 46 retrieved the retained result, and Finish 47 alone released ownership. One worker produced one strictly valid ZIP per run. Both builds passed on both rigs.
- **Follow-up.** [#105](#persistent-controllers-and-request-recovery) verified durable recovery after a lost acknowledgement. [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains matched pacing and integrated contention checks.

## Persistent controllers and request recovery

[Task #105](https://github.com/SEARATS/sp-sounding/issues/105) · [PR #156 and evidence](https://github.com/SEARATS/sp-sounding/pull/156) · Retail [337d786](https://github.com/SEARATS/sp-sounding/commit/337d786038bb323bc4e902fef902d3b5413dec42) · Final offline checks [9a76d8c](https://github.com/SEARATS/sp-sounding/commit/9a76d8cc64f97c605d57d522d8c77cf52d10fd64) · Build `0.2.19.3`

Only the simulated test peer changed after retail verification. Rebuilding at the tested output path reproduced both deployed SHA-256 hashes.

| Artifact | SHA-256 |
| --- | --- |
| Sounding.dll | `7a8dc4d8069a8391f76ae56ef9fa680ef87e0f0468d3635475315da41cc465ae` |
| Sounding.Client.dll | `8d0fd275afce5587a8a7dbdc02ef9412cf7655f44d500bd0368f1497132bf975` |

- **Offline.** Windows x64 with SDK 10.0.402 passed 49 recorder checks and eight client groups. Native .NET 10.0.13 on Ubuntu under WSL and in the guest passed all eight groups. Competing callers adopted one controller identity. Process exit released the request lock. Sequence refresh discarded a stale stage before publication. Exact retries kept the original bytes and deadline. Recovery never ran an unpublished mutation. Distinct OS users were outside this test.
- **Retail.** Two launches per rig on Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, Keel 0.9.0, 1920 × 1080, and 100 ms polling. Windows 11 Pro 26300 with D3D11 and Ubuntu 26.04.1 on Wayland with GE-Proton11-16 and WineD3D in a custom Steam library recovered lost Start, Mark, Export, Finish, and Stop replies. An exact Export retry used one sequence and one worker. All six ZIPs passed strict validation. On restart, a saved Finish reply resolved locally, an unrelated request stayed pending, and the new session still expected sequence 1.
- **Limits.** Client and player writes totaled 224,601 bytes on Windows and 227,507 bytes on Ubuntu across both launches per rig. These are payload counts. [#34](https://github.com/SEARATS/sp-sounding/issues/34) retains integrated qualification. Both rigs reported a Unity log writer error, with separate loader logs available. [#114](https://github.com/SEARATS/sp-sounding/issues/114) retains Windows outcome replacement under contention after an earlier intermittent failure.

## External Control and identity documentation

[Task #150](https://github.com/SEARATS/sp-sounding/issues/150) · [PR #157 and evidence](https://github.com/SEARATS/sp-sounding/pull/157) · [adbb46f](https://github.com/SEARATS/sp-sounding/commit/adbb46f2a3485f3870e993611aebb64bae49c4fd) · Build `0.2.19.3`

- **Coverage.** Reviewed the 20 original files and 25 additions against the [documentation standard](../code-documentation.md). All 391 explicit methods and constructors had summaries. Eight integration methods had full contracts. The 43 C# files retained their tokens and directives.
- **Checks.** Windows SDK 10.0.402 built both revisions without warnings or errors. Four XML outputs parsed. All 49 recorder checks and eight client groups passed. Ubuntu under WSL repeated the eight groups and covered link creation skipped on Windows. Documentation alone added no runtime work. No retail run was needed.
- **Artifacts.** The three Workshop files matched the baseline byte for byte. Sounding.dll SHA-256 was `7a8dc4d8069a8391f76ae56ef9fa680ef87e0f0468d3635475315da41cc465ae`. Sounding.Client.dll SHA-256 was `f3302dc6b182d57ff3a94d99399302814434f107526f4956d2ef872727cd24d2` at the tested path. Client assembly bytes varied by build directory. Method bodies matched.
- **Follow-up.** The [register](planned-tests.md#recording-and-integration) assigns three reproduced baseline findings to [#107](https://github.com/SEARATS/sp-sounding/issues/107) for Cancel replay, [#108](https://github.com/SEARATS/sp-sounding/issues/108) for stale handshakes, and [#110](https://github.com/SEARATS/sp-sounding/issues/110) for backticks in paths.

## CLI foundations and offline discovery

[Task #106](https://github.com/SEARATS/sp-sounding/issues/106) · [PR #158 and evidence](https://github.com/SEARATS/sp-sounding/pull/158) · [81a2e0f](https://github.com/SEARATS/sp-sounding/commit/81a2e0fe3b212d5f3c16f585d3586575d36713de) · Build `0.2.20.2`

- Windows 11 Pro and native Ubuntu 26.04.1 passed the copied standalone Help checks with the game stopped. Windows and Ubuntu under WSL also passed the framework-dependent and standalone suites. The corrected candidate preserved SIGINT (2) and SIGQUIT (3), returned 16 on failed Help output, and preserved established outcomes on failed reports. Controlled commands covered confirmation, interruption, diagnostics, JSON, and precedence.
- Windows SDK 10.0.402 built six projects with no warnings or errors. All 49 recorder checks and eight client groups passed. WSL covered directory links skipped on Windows. The committed rebuild matched the deployed executables and three Workshop files. Live observation follows in [#107](https://github.com/SEARATS/sp-sounding/issues/107).

| Artifact | SHA-256 |
|---|---|
| Windows x64 CLI | `ffdecb2454936dbf127871f191711743ad34828b837a452446a6773bc46b8e42` |
| Linux x64 CLI | `9cebafdbab8113a192aaaf33b06a61e4a9a43d7a4c23d9f85bf86886347c2b67` |
| Sounding.dll | `237015f89c187f0b0deb3ec40a108e8ca571be086222f6cce57cdd7d7d4459e6` |

## Live inspection, waiting, and request recovery

[Task #107](https://github.com/SEARATS/sp-sounding/issues/107) · [PR #159 and evidence](https://github.com/SEARATS/sp-sounding/pull/159) · [6db9cac](https://github.com/SEARATS/sp-sounding/commit/6db9cac881f885321a01af0ec70839faddeb64cf) · Build `0.2.21.3`

- Windows 11 Pro and Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64 used default libraries, native clients, Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, and Keel 0.9.0. Game scripts SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.
- Both controlled runs observed Armed, Tail, Frozen, and Writing. A negative two-second wait made eight reads and zero queries per rig. Checkpoint and export waits each confirmed once. A held export, a lost acknowledgement, and retained recovery produced one worker, a return to Idle, and a strictly validated ZIP on each rig. The existing Unity log-writer error recurred. Frame pacing remains unmeasured.
- The Release build, 49 recorder checks, eight client groups, and standalone suites passed. Ubuntu under WSL covered directory links skipped on Windows. Fixtures covered seven wait conditions, five recovery sources, and recovery of Cancel C9999 after the path rejection for C10000. An initial command-suite stop had no retained error. Three full repeats and five targeted repeats passed.

| Artifact | SHA-256 |
|---|---|
| Windows x64 CLI | `e16d57a007795c2646da803bd21570d2a89dd8bfab67000796030d0d8e1791cd` |
| Linux x64 CLI | `9182db1ceed4048497da81b28fa5dbc570deb66b06cf3657cd68b1cdfa2211d9` |
| Sounding.dll | `188ee63ad290e92cf780b057d94de188b72671df2b6361893371165da96c3e62` |

## Installation diagnostics and version reporting

[Task #108](https://github.com/SEARATS/sp-sounding/issues/108) · [PR #160 and evidence](https://github.com/SEARATS/sp-sounding/pull/160) · [114c0d5](https://github.com/SEARATS/sp-sounding/commit/114c0d5661d7a6c943578c295cd8463d001e268a) · Build `0.2.22.3`

- Windows 11 Pro used the default Steam library. Ubuntu 26.04.1 LTS used a registered custom library with spaces, the native CLI, and GE-Proton11-16-x86_64. Both ran Sea Power 0.9.3-261116 x64, Unity 6000.0.85f2, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, and Keel 0.9.0. Game scripts SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.
- Version distinguished client-only and installed evidence. Doctor used the selected library’s Keel. Default checks preserved the session. Two live responses advanced the sequence from 1 to 3 with the recorder idle. All 49 recorder checks, eight client groups per OS, and both standalone suites passed. Diagnostics covered malformed handshakes, owner and pending state, blocked requests, storage, and numbering without reserving an ID or attempting repairs.
- The committed rebuild matched both native executables and the package. Settings, libraries, and original files were restored on both rigs. No game pacing measurement.

| Artifact | SHA-256 |
|---|---|
| Sounding.dll | `8b8fe071a230c95076fcd95ff868f0aaf24e9a8adb479f5de7c57c7b303c64de` |
| Windows x64 CLI | `d8724001d55aaaf0b66ab4b9d6230c6e7850525682fbe32e69e341c4593fd48a` |
| Linux x64 CLI | `f80b126a89da1b53e8813b2b8214922aff7aa446601eb0a3455468906f79b6ac` |

## Saved recording discovery, inspection, and validation

[Task #109](https://github.com/SEARATS/sp-sounding/issues/109) · [PR #161 and evidence](https://github.com/SEARATS/sp-sounding/pull/161) · [82eaf39](https://github.com/SEARATS/sp-sounding/commit/82eaf393d58bc1236fb96f5bfe35f0aa352a2dd8) · Build `0.2.23.4`

- Release passed 49 recorder checks, eight client groups per OS, and both standalone suites. The isolated matrix passed 118 Windows and 122 Ubuntu under WSL invocations. Linux covered the directory link probe skipped on Windows. Checks included recorded local dates, pinned selection, conflicting copies, historical formats, phase scopes, and explicit checkpoint recovery after final damage.
- Validation rejected altered measurements even with recomputed digests when the recorded totals disagreed. Supplementary damage alone gave Valid with warnings in both modes. Strict mode changed the exit from 0 to 1. A selected checkpoint retained only its own coverage.
- Native clients on Windows 11 Pro and Ubuntu 26.04.1 LTS cross-read both [#107 retail recordings](#live-inspection-waiting-and-request-recovery) with the players closed. Both finals and both checkpoints passed strict validation. All 14 JSON results agreed, and all 12 input hashes stayed unchanged on each guest. Windows and Proton finals covered 1,959 and 1,933 frames, respectively. Their checkpoints covered 1,798 and 1,768.
- The committed rebuild reproduced the executables and Workshop package. Game pacing and publication overhead remain unmeasured. Configurable capture roots and automatic Run validation remain with M4 and [#112](https://github.com/SEARATS/sp-sounding/issues/112), respectively.

| Artifact | SHA-256 |
|---|---|
| Sounding.dll | `6d58871fb61829e6f891c470035fec59f8d6033771508f97d199e04a6e1c4644` |
| Windows x64 CLI | `fe8e8a4b4956f4e5ab69621784a518d5c22fc8b4728cfa0f530e00df3e0b38b5` |
| Linux x64 CLI | `519ba39867358ba14b704e6c53bf841256db9b2379dfc6e75381f4680ba03c66` |

## Storage and publication documentation

[Task #151](https://github.com/SEARATS/sp-sounding/issues/151) · [PR #162 and evidence](https://github.com/SEARATS/sp-sounding/pull/162) · [caee1c8](https://github.com/SEARATS/sp-sounding/commit/caee1c818d7dc9b2df4d3c7f2f026962f56d66d4) against [f043abb](https://github.com/SEARATS/sp-sounding/commit/f043abb51eeadeab7dd35347777b3a851feef96c) · Build `0.2.23.4`

- SDK 10.0.402 built Release and staged the package without warnings or errors. Six XML outputs parsed. All 401 methods and constructors in 43 reviewed files had summaries. Both reader configurations preserved tokens and directives. All 7,900 compiled methods matched in name, signature, and body across six assemblies.
- Both revisions passed 49 Windows recorder checks, eight client groups per OS, and the framework-dependent CLI suites on Windows and Ubuntu under WSL. Linux exercised the directory link probe skipped on Windows. The ZIP reopened directly with two frames, one hitch, selected frame 2, and four markers. Damage to required data failed validation. Damage to the supplementary capability report warned.
- Exiting before the checkpoint rename recovered 0003. Exiting after it recovered 0004. The missing tail and outcome stayed unknown without independent evidence. A separate known end established 120 missing seconds. Simulated writes peaked at 4,821,440 bytes in one second and 13,078,976 bytes over ten seconds.
- All three Workshop files matched. Sounding.dll SHA-256 was `6d58871fb61829e6f891c470035fec59f8d6033771508f97d199e04a6e1c4644`. This documentation pass required no standalone publication, new retail run, or pacing qualification.

## Primary recording commands

[Task #110](https://github.com/SEARATS/sp-sounding/issues/110) · [PR #163 and evidence](https://github.com/SEARATS/sp-sounding/pull/163) · [fb10ff0](https://github.com/SEARATS/sp-sounding/commit/fb10ff0f6f592e8096c937a6abfc0527820814e4) against [fd20118](https://github.com/SEARATS/sp-sounding/commit/fd201185ef534370ed5e301c9a772f3d0b79b804) · Build `0.2.24.1`

- SDK 10.0.402 built Release and staged the package with zero warnings and errors. Six XML outputs, 1,049 relative links, 49 Windows recorder checks, and eight client groups per OS passed. Framework-dependent and standalone CLI suites each passed nine groups on Windows and ten on Ubuntu under WSL. Linux covered the directory link probe skipped on Windows. Manual and automated text checks rejected absolute paths in backticks and parentheses while preserving `Air/Sea`.
- On Windows 11 Pro build 26300 and Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64, each native client ran 51 invocations in one paused Red Sea Breakout process with the panel closed. The same package ran with the x64 player, Sea Power 0.9.3-261116, BepInEx 5.4.23.2, and Keel 0.9.0. Keel logged startup and release despite the known Unity log-writer error on both guests.
- Windows recorded 2,145 and 340 frames. Ubuntu recorded 1,274 and 170. Each first recording had nine markers, three completed phases, one truncated phase, and a checkpoint. Each second recording had five markers and two completed phases. All 28 external labels and timestamp triples matched the CSVs. Four ZIPs and two checkpoints passed strict validation.
- Repeated Stop preserved hashes and timestamps. Recovery returned the first Finish reply while the second recording remained Armed. Each guest ran two publication workers and ended with zero pending requests. Polling counts and allocation checks matched the baseline. Game pacing was unmeasured.

| Artifact | SHA-256 |
|---|---|
| Sounding.dll | `3e6e235941539921647f3faafc627cae37678582e86dac1b4f0917b4175279a5` |
| Windows x64 CLI | `ef913daad7dc6f368f4eaa31eb061f1819a1d711d758c4de7d151ecb60b4044b` |
| Linux x64 CLI | `5eaf93a45616dc7716aeef14271a9a9904d4fc300969163071188e906e0ccd13` |
| Seapower-Scripts.dll | `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44` |

## Freeze, Cancel, Discard, and Export

[#111](https://github.com/SEARATS/sp-sounding/issues/111) · [PR #164](https://github.com/SEARATS/sp-sounding/pull/164) · [c6015fd](https://github.com/SEARATS/sp-sounding/commit/c6015fdaa4e4f35122d055613b8024ef25531e4f) against [f18ab1b](https://github.com/SEARATS/sp-sounding/commit/f18ab1b287dc86135908172e55de373049592d91) · **0.2.25.2**

- After correcting the optional annotation fixture, SDK 10.0.402 built Release and staged the Workshop package with zero warnings and errors. Six XML outputs, 1,058 relative links, 49 Windows recorder checks, and eight client groups per OS passed. Framework-dependent and standalone CLI runs each passed ten Windows and eleven Ubuntu groups under WSL for Linux. Ubuntu covered the Windows directory-link skip.
- Windows 11 Pro build 26300 and Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64 used the same package, x64 player, Sea Power 0.9.3-261116, BepInEx 5.4.23.2, and Keel 0.9.0. Each native client ran 58 times in one paused Red Sea Breakout session with the panel closed and focus moved away after startup. Windows retained 57 reports because the harness treated verbose Freeze stderr as fatal. Live Status and the manifest confirmed C3 cutoff, ownership, and phase truncation without a repeated request. Ubuntu retained all 58.
- Cancel preserved one checkpoint. Repeated Freeze kept the same cutoff, and confirmed Discard left no final. Recovery resolved delayed Export. Repeated Export and Stop left the original files unchanged. Both guests recovered earlier Cancel and Discard replies after rearming. The last capture used manual Freeze in freeze-on-hitch mode, Export, validation, and Finish.
- Windows recorded 1,798 checkpoint frames and ZIP finals of 286 and 158 frames. Ubuntu recorded 1,273 checkpoint frames and directory finals of 113 and 106 frames. Strict validation and independent SHA-256 checks passed for all six publications. All final tails lasted two seconds. Each guest ended Idle with two final workers and no pending requests. Keel logged startup and release alongside the known Unity log-writer error. Polling, allocations, and aggregate writes matched #110. Game pacing was unmeasured.

| Artifact | SHA-256 |
|---|---|
| Sounding.dll | `a16d9520e499460a04beaeba22be75f496c0db5f828a878aefcca0fe374d7da1` |
| Windows x64 CLI | `010233c70ca10c83bb243393e6ed8b9ba922cc34fd0413c76f57a4628e1854ae` |
| Linux x64 CLI | `a2039e911d19fdb7037602ddc5610c0f949c68f10391c2f3205fca3fd81afd0d` |
| Seapower-Scripts.dll | `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44` |
| Separate delay probe | `066d48bdf1c21051c0e66a0db05a6ed0e4009407275d7f2d0d65b84c9f986f98` |

## Timed recording and automated completion

[#112](https://github.com/SEARATS/sp-sounding/issues/112) · [PR #165](https://github.com/SEARATS/sp-sounding/pull/165) · [8cbe4ba](https://github.com/SEARATS/sp-sounding/commit/8cbe4ba8c4554da068a3934ad146d6978a8bdfd9) against [9a51151](https://github.com/SEARATS/sp-sounding/commit/9a5115196b47a87cada24e3034e7ceda4ab51850) · **0.2.26.2**

- SDK 10.0.402 built Release and the three-file Workshop stage with zero warnings and errors. The final head reproduced the retail binaries from [e506d24](https://github.com/SEARATS/sp-sounding/commit/e506d24ba614443c21b420c3b1f68a115d0fe468). Six XML files, 1,074 relative links, 49 Windows recorder checks, and eight client groups per OS passed. Framework-dependent and isolated standalone CLI suites each passed 11 Windows and 12 WSL Ubuntu groups.
- Corrected the first build’s Help expectation and a fixture race that hid a busy request read behind a cleanup error. The peer retries only before admission and drains the invocation on failure. All 21 Run scenarios passed with 26 forced conflicts. The 60-second recording checkpointed once at 30 seconds. An update delayed from 59.5 to 62 seconds produced two seconds of overshoot and no cutoff checkpoint. Both Run examples matched complete Windows JSON results.
- Windows 11 Pro build 26300 and Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64 ran Sea Power 0.9.3-261116 x64, BepInEx 5.4.23.2, and Keel 0.9.0 with 100 ms polling. With Red Sea Breakout paused, focus elsewhere, and the panel closed, Windows ZIP and Ubuntu directory recordings lasted 35.008997 and 35.0038072 seconds with one checkpoint each. Ctrl+C and SIGINT saved 3.1837916 and 2.3925509 seconds with exit 9.
- Forced client exits left owned Frozen recordings at 8.0003324 and 8.0129534 seconds. Explicit Export, strict Validate, Finish, and live Idle passed. The opposite formats at the menu took 1.0093373 and 1.0135969 seconds. Across both rigs, eight finals, two checkpoints, 70 independent digest checks, and no pending requests. Keel logged startup and release alongside the known Unity log-writer error.
- Compared with #111, Arm allocated 40 B more, and maximum cutoff and dispatch allocated 24 B more. Warmed steady sampling allocated zero bytes. Simulated aggregate write peaks stayed unchanged. Retail pacing was unmeasured.

| Artifact | SHA-256 |
|---|---|
| Sounding.dll | `8f9e4792b2006d32b07cc044a8c9ee617ec1f74fe72e1abc3c215a01cf406ee1` |
| Windows x64 CLI | `04ea018e9486e5db5b30d51590cac1d73dbf25c5cfd33c957c226b1b9150d335` |
| Linux x64 CLI | `1b28cbb2a7f67330292feacf4f2dae507095c85449bd377c845ec979f7ebb3fd` |
| Seapower-Scripts.dll | `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44` |

## Complete package and independent client verification

[#113](https://github.com/SEARATS/sp-sounding/issues/113) · [PR #166](https://github.com/SEARATS/sp-sounding/pull/166) · [9e8447f](https://github.com/SEARATS/sp-sounding/commit/9e8447f1b21f1f138af450008b44979a3d01bb0f) against [455c460](https://github.com/SEARATS/sp-sounding/commit/455c4600c63bb79a1e90a3e9eb52e60deda83076) · **0.2.27.9**

- SDK 10.0.402 built Release and the five-file Workshop package with zero warnings and errors. Six XML files parsed, and 1,107 relative links resolved. All 49 Windows recorder checks and nine client groups per OS passed. The framework-dependent CLI, packaged executable, and executable copied alone each passed 12 Windows and 13 WSL Ubuntu groups. An unexpected nested XML file blocked staging.
- Trimming, ReadyToRun, and compression reduced the package from 148,944,502 bytes at 0.2.27.2 to 44,379,556 bytes, down 70.2%. Generated JSON contracts restored trimmed Help and request serialization. The schema 1.x reader retained eight contracts with a local IL2026 exception. After restoring missing start and end ticks to the historical fixture, both executables read schema 1.0 and 1.1. Corrected long-option Help spacing and the historical Idle example's missing `controller_name`.
- Across 12 alternating warm launches per build and command on Windows and WSL Ubuntu, median JSON Help time fell from 118.0 to 110.5 ms and from 123.8 to 97.5 ms, respectively. Median Version time rose from 60.1 to 92.3 ms and from 31.9 to 73.5 ms. First Windows guest launches exceeded one second. Startup observations leave peak memory, sustained pacing, and cache effects unmeasured.
- Windows 11 Pro build 26300 and Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64 ran Sea Power 0.9.3-261116 x64, Keel 0.9.0, BepInEx 5.4.23.2, and HarmonyX 2.9.0. Keel discovered one plugin with and without the tools. With control off and no CLI running, manual recording returned to Idle after a valid 821-frame Windows ZIP and a 137-frame Ubuntu directory. The known Unity log-writer error remained.
- All 20 commands passed in text and JSON on both rigs, in place and copied alone. The Linux executable ran outside Proton. Eight short Mark waits recovered the original requests. The runs left no pending requests and returned to unowned Idle. The combined results included 27 finals, one checkpoint from the 60-second guide run, and 219 independently verified file digests.
- The independent library consumer read Idle on both rigs. Guide examples, offline reads without a discoverable game, single-file replacement, and restoring Linux execute permission passed. The library and XML stayed outside the package.

| Artifact | SHA-256 |
|---|---|
| Sounding.dll | `c3b2e10b78d224b32d91f774b3e78fbf0256e2eb65a286cc2bd5ab51c492d485` |
| \_info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| Windows x64 CLI | `6457fd82b6203ed22fe66998587715412d6a13016308c4aba676c52827b7f67b` |
| Linux x64 CLI | `d7edfb27d1804dcfff9aaf3bb58591e86ea5bd59de1bb217d2957978c1aa46fb` |
| Independent consumer's Sounding.Client.dll | `a8db49c69b0ab8b3077e64cfec966c6dab99d2062b618c46d0ad0da993e104d3` |
| Seapower-Scripts.dll | `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44` |

## Run snapshot loss after Start

[#167](https://github.com/SEARATS/sp-sounding/issues/167) · [PR #168](https://github.com/SEARATS/sp-sounding/pull/168) · [83e2336](https://github.com/SEARATS/sp-sounding/commit/83e2336ef4783525d1bad86497d61174b2cb1b5a) against [ed1ca80](https://github.com/SEARATS/sp-sounding/commit/ed1ca800364f520583bef714d99116efaf43f181) · **0.2.27.11**

- Removing the snapshot between the path check and the open originally returned 16 in all 20 trials. Windows could also deny the open while deletion was pending. The corrected CLI returned 7 in all 60 focused trials with zero or one checkpoint. Windows and Ubuntu under WSL each ran 20 portable cases. Windows also ran 20 cases with real deletion or pending deletion.
- Run retained the native read error, recording identity, and available checkpoints. The recorder continued sampling under its original owner after one Start. No mutation remained pending. Confirmed disk-full failure returned 16, and a verified player exit returned 17.
- SDK 10.0.402 built the five-file package with zero warnings and errors. All 49 Windows recorder checks and nine client groups per OS passed. The framework-dependent, packaged, and copied CLI suites each passed 12 Windows and 13 Ubuntu groups. Ubuntu covered a directory-link check skipped on Windows. Verification was offline.

| Artifact | SHA-256 |
|---|---|
| Sounding.dll | `64d81e8affe3f142cf3387dec5fbbd2ba2a5df483cfa5493c5bf5c91cf4f7a12` |
| Windows x64 CLI | `de70b01b0024ed13c3dfa18283dbe0f1b572640859a6a7b571b812f0e8beb0e2` |
| Linux x64 CLI | `124ba492df5f1f9e6a20fe220024f56ea04f7b6a6efe3f6cd3c5fe0a257101f9` |

## Recorder and UI documentation

[#152](https://github.com/SEARATS/sp-sounding/issues/152) · [PR #169](https://github.com/SEARATS/sp-sounding/pull/169) · [1cebdb6](https://github.com/SEARATS/sp-sounding/commit/1cebdb6e81fd2a949b7be02ea18c881bed87dfe0) against [172e4a7](https://github.com/SEARATS/sp-sounding/commit/172e4a7fd2a690daea0bf2c796d29f789bab672b) · **0.2.27.11**

- All 10,551 compiled method bodies and 271 shared plugin and client XML entries matched. Comment headers in six embedded XAML views changed the plugin hash. Restoring the original views reproduced the baseline hash. Both executables, the metadata, and the license were byte-identical to the [preceding build](#run-snapshot-loss-after-start).
- Offline verification with SDK 10.0.402 and .NET 10.0.13 produced zero warnings or errors. Six XML files parsed, and 1,110 relative links and 116 issue targets passed. Windows passed 49 recorder checks. Windows and Ubuntu under WSL each passed nine client groups. Ubuntu covered directory links skipped on Windows.
- The packaged and copied executables passed 12 Windows and 13 Ubuntu CLI groups each. The shared-runtime suite passed 13 groups on Ubuntu. Its first Windows run stopped on a sharing violation opening `request.json` in the simulated peer. An isolated rerun of the same assembly passed all 12 groups. Contention can recur. This pass did not retest retail behavior.

| Artifact | SHA-256 |
|---|---|
| Sounding.dll | `0ec0b2db05ae3e7dda292eea896c985c0869d93d1c10deb0faf45ba621732836` |
| Windows x64 CLI | `de70b01b0024ed13c3dfa18283dbe0f1b572640859a6a7b571b812f0e8beb0e2` |
| Linux x64 CLI | `124ba492df5f1f9e6a20fe220024f56ea04f7b6a6efe3f6cd3c5fe0a257101f9` |

## 2.3a · Repeatable unattended recording

[#33](https://github.com/SEARATS/sp-sounding/issues/33) · [PR #170](https://github.com/SEARATS/sp-sounding/pull/170) · [c59de0f](https://github.com/SEARATS/sp-sounding/commit/c59de0fc10c72c069033827ec1c1ed926abadf89) against [9b7e04e](https://github.com/SEARATS/sp-sounding/commit/9b7e04ea3ad47933dcdd482011c33ca3b908acf6) · **0.2.28.1**

- One Sea Power launch each on Windows 11 Pro 26300 and Ubuntu 26.04.1 with GE-Proton11-16-x86_64. Both used the Windows x64 player 0.9.3-261116, Unity 6000.0.85f2, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, and Keel 0.9.0. Game scripts SHA-256 `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.
- Intro 01 was paused at ×0, Steam had focus, and the Sounding panel stayed closed. Continuous baseline recording used 100 ms control polling, compressed output, and checkpoints off. Transit and Survey contained 980 and 675 samples on Windows, and 258 and 154 on Proton. An independent observer matched all 2,067 eligible frame intervals after the seed. The remaining gaps were at the capture boundaries.
- Each guest reported 35 successful CLI exits and 27 consecutive live request sequences in one session. The same action controller used independent marks and phases for each recording, validated each output before Finish, and returned the recorder to unowned Idle. Both ZIPs on each guest retained their hashes. All 18 walkthrough commands matched both sets of recorded arguments.
- SDK 10.0.402 and runtime 10.0.13 produced zero warnings or errors and six XML documents. Windows passed 49 recorder checks. Windows and Ubuntu under WSL both passed nine client groups. The shared-runtime, packaged, and copied CLI suites each passed 12 Windows and 13 Ubuntu groups. Ubuntu covered the directory-link check skipped on Windows. The [reviewed head](https://github.com/SEARATS/sp-sounding/commit/9cb93687cf47d628e388d5430658d6a5767c9165) added the walkthrough and reproduced all five package hashes.
- The existing Unity log writer error, limited optional measurements, and unverified Wine D3D12 GPU clock persisted. The run established successful unattended operation. [#34](https://github.com/SEARATS/sp-sounding/issues/34) owns acknowledgement loss and matched pacing.

| Package file | SHA-256 |
|---|---|
| Sounding.dll | `6e82b3f3a80e0d1c75288b9249a136f08e8198728adfa6aae079296f7a25c659` |
| CLI/Windows/sounding-cli.exe | `1c899f270f836cb3e08467428d7e66a58137edb2eef3a6a4f88cd87014bb77af` |
| CLI/Linux/sounding-cli | `655bd726ffc77b86bc80c08b15acd5867886335a55bc35b68975329015747066` |
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |

## 2.3b · Command failures, interference, and client recovery

[#34](https://github.com/SEARATS/sp-sounding/issues/34) · [PR #171](https://github.com/SEARATS/sp-sounding/pull/171) · [faf2791](https://github.com/SEARATS/sp-sounding/commit/faf2791efe0b1435e90ceb089b25fa18ea90a7fa) against [fe5fe27](https://github.com/SEARATS/sp-sounding/commit/fe5fe279873ffcd98d00d8b0f457a85ef7c2ad09) · **0.2.29.1**

- Windows 11 Pro 26300 and Ubuntu 26.04.1 with GE-Proton11-16-x86_64 used the [2.3a player, game scripts, and loaders](#23a--repeatable-unattended-recording). With Intro 01 paused, Steam in focus, and the panel closed, both native CLIs missed acknowledgements after successful Stop and Finish. Exact Stop replay returned identical bytes. Recover confirmed one publication and one release. Replaying the first Finish against the second recording left its owner, target, and samples intact.
- All four ZIPs passed strict validation and retained their hashes after transfer. Both rigs verified interrupted client recovery, uncertainty before expiry, and one-way manual takeover. On Proton, two native publishers racing with atomic no-replacement rename produced one bookmark. The original two-link test input correctly failed the slot guard.
- The clean rebuild reproduced all five hashes with no warnings or errors. Windows passed 49 recorder checks. Windows and WSL Ubuntu each passed nine client groups covering all five recovery sources. The shared-runtime, packaged, and copied CLI suites passed 12 Windows and 13 Ubuntu groups each. The first Windows housekeeping assertion failed. Isolated, identical, and split-assertion reruns passed. The original failing condition remains unknown.
- **Open cases.** The fixed-scene 100 ms comparison recorded a 584.9574 ms Windows frame with checkpoints off and a 612.6361 ms Proton frame with checkpoints on. Independent observations confirmed both. Neither recurred on its targeted repeat, and both causes remain unknown. The [register](planned-tests.md#open-cases-and-evidence) retains additional pacing and latency checks, the WSL ext4 contention diagnostic and 9p held-reader failure, live ownership across an outage and owner exit, and housekeeping during a natural Tail. The Proton follow-up observed no Tail in 35 seconds.

| Package file | SHA-256 |
|---|---|
| Sounding.dll | `c2b02b048a18ccdf17edda30fddf816cb450a241ecd168a4e09dc63423f6f786` |
| CLI/Windows/sounding-cli.exe | `826ce0a9be257a5fa09f4cd35443bb79f036bf3db54725cd919fdfa195761a6c` |
| CLI/Linux/sounding-cli | `587a2df18eb5f2c1d56dcdd97537995c22a014850a689ce92584432174f8abc2` |
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |

## 2.3d · Storage failures and recording recovery

[#114](https://github.com/SEARATS/sp-sounding/issues/114) · [PR #172](https://github.com/SEARATS/sp-sounding/pull/172) · [af2edee](https://github.com/SEARATS/sp-sounding/commit/af2edee92bd6f37c761a02a9a31bc2123dda217a) against [4462e81](https://github.com/SEARATS/sp-sounding/commit/4462e817951c3bea3063767673c08a7a9ab12b09) · **0.2.30.3**

- **Storage and recovery.** The first build was `0.2.30.1`. Build `.2` preserved the capture reference, native error, and supplementary outcome warning through the recorder and CLI. Build `.3` checked destination access before Start and Run, warned on manual Arm, and preserved reservations. In the [155-second fixture](../design/qualification.md#157--task-23d--storage-failures-publication-and-recording-recovery), both formats published 0001 and 0004, skipped one busy interval, and failed one seal. Stop returned `disk_full` (16). The owned Frozen recording retained 35 seconds beyond 0004. Finish was blocked. Exact Stop replay made no new attempt. A fresh Export used the original destination and format. Strict validation, both checkpoint hash comparisons, Finish, and unowned Idle passed.
- **Integrity and I/O.** A held Windows reader preserved the original outcome and the primary result for both failed Export and successful Discard. A private 64 KiB tmpfs returned OS error 28. Forty-eight packaged CLI checks distinguished all five validation classifications. With full tables and the tested payloads, directory and ZIP normal recording traffic averaged 64,142 and 65,407 B/s. Observed one-second upper totals were 4,566,774 and 1,611,616 B, respectively. The PR separates application, process, and host counters. Maximum instrumentation, slow storage, and concurrent UI remain on the [§31 schedule](../design/cli.md#31--exported-capability-reports-and-v1-io-acceptance).
- **Offline checks.** The clean rebuild reproduced the five files below. Windows passed 49 recorder checks. Windows and Ubuntu under WSL each passed nine client groups. Shared, packaged, and copied CLIs passed 12 Windows and 13 Ubuntu groups apiece. The intermittent Windows Status timeout and Save and Finish assertion remain unexplained. Instrumented repeats and forced sharing contention verified one Status execution and preservation of the draft and original annotation bytes through explicit retry in both formats. The earlier #98 and #101 failures also remain unattributed.
- **Retail.** Windows 11 Pro 26300 and Ubuntu 26.04.1 with GE-Proton11-16-x86_64 used the [same player, scripts, and loaders as 2.3a](#23a--repeatable-unattended-recording) in standard Steam libraries. One launch each, Red Sea Breakout paused and focused, panel closed, and 100 ms polling. With checkpoints off and on, Windows recorded 2,327 and 2,414 frames, and Proton recorded 1,515 and 1,513. An occupied ZIP target after the checkpoint kept the recording Frozen and owned. Both rigs blocked Finish, accepted a fresh Export after the obstruction was removed, validated the result, preserved the checkpoint and earlier ZIP, and returned to unowned Idle. Both restored protected files and Cloud settings and shut down normally. The known Unity log-writer error persisted. Neither run interrupted a game or guest.
- **Pacing.** The Proton checkpoint-on trace included 51.285 ms at 23.5185 s and 51.901 ms at 31.3346 s. The interval spanning 30 s was 24.313 ms. One pair cannot establish cause. The [open cases](planned-tests.md#open-cases-and-evidence) from #34 still apply.

| Package file | SHA-256 |
|---|---|
| Sounding.dll | `b7379a0934ecef81cc21994ec2316ad4a19349d4d8db547859adccea29f5f93b` |
| CLI/Windows/sounding-cli.exe | `323dc827c495df1b433ba140fd2e8ea1c7647a931752c2b705cd4f38b8693cae` |
| CLI/Linux/sounding-cli | `0de16c71755bac889870f360b59e111ce1b3fd4465c97a7d204247fb63e4095b` |
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |

## 2.3c · Cross-platform recording and recovery

[#35](https://github.com/SEARATS/sp-sounding/issues/35) · [PR #173](https://github.com/SEARATS/sp-sounding/pull/173) · [15a1c48](https://github.com/SEARATS/sp-sounding/commit/15a1c4897336cb040f348c8e059082f4f9cf28bb) against [a064f62](https://github.com/SEARATS/sp-sounding/commit/a064f6235d08fb9c6de99d36a7745319712de87f) · **0.2.31.1**

The [ten exit conditions](../design/qualification.md#milestone-2-exit-criteria) draw on all five phases. Both rigs used the [2.3a player, game scripts, and loaders](#23a--repeatable-unattended-recording) and the five files below. The clean rebuild reproduced every hash. Windows 11 Pro 26300 used the standard library. Ubuntu 26.04.1 with GE-Proton11-16-x86_64 used a registered secondary Steam library with spaces in its path. Each native CLI found the running installation.

- **Unattended recording.** In Red Sea Breakout at ×0, with Steam focused, the panel closed, and 100 ms polling, Transit and Survey recorded 1,002 and 652 frames on Windows and 246 and 172 on Proton. Each pair used one session, one controller, and 27 consecutive live requests. The independent trace matched every eligible frame. Both readers strictly validated all four ZIPs, including after transfer.
- **Ownership and persistence.** An occupied ZIP target left each recording Frozen and owned. Finish was refused until fresh Export succeeded. Validation, checkpoint preservation, Finish, and reuse passed. Every successful sequence ended in unowned Idle. [Command recovery](#23b--command-failures-interference-and-client-recovery) and [storage faults](#23d--storage-failures-and-recording-recovery) cover lost replies, interference, and explicit retries.
- **Player walkthrough.** Both rigs exercised Continuous, Freeze on hitch, annotations, and reopening. Whole-capture navigation worked live on Windows. The phase-specific Slowest click missed the shifted row there. The corrected click worked live on Proton. Replaying the review commands on the saved files selected frame 165 on Windows and 143 on Proton. Independent calculations agreed for 116 and 81 phase intervals. Normal Proton exit returned to Play in about two seconds. The [earlier stall](#22e--compressed-capture-packaging) remains unexplained, and the Unity log-writer error persisted.

### Interruptions and restart

In all three tests, readers selected 0002 and ignored unfinished 0003. Phase A was complete, Beacon survived, and phase B was **Active on disk**. Only the independent interruption witness supports reporting B as **Interrupted** through the last valid cutoff. The missing intervals below extend to the unpublished seal. Exact terminal durations remain unknown.

| Interruption | Last valid cutoff and samples | Missing through seal | Restart evidence |
|---|---|---|---|
| Windows player before rename | 60.0081810 s, 3,597 | 30.0008653 s | Fresh session at sequence 1, two stale requests rejected, and 174 fresh frames validated. |
| Proton player before rename | 60.0243764 s, 2,559 | 29.9789943 s | Fresh session at sequence 1, two stale requests rejected, and 68 fresh frames validated. |
| Separate Ubuntu guest during a marker write | 60 s, 3,000 | At least 30 s | Same-volume journal replay preserved eight published files and two empty staging files. A fresh session rejected the stale request, validated a new recording, and released it. |

The player tests terminated just the game process. The guest OS trial used a controlled native .NET 10.0.13 workload at 50 Hz on Ubuntu 26.04.1 with ordered ext4 on a fixed 2 GiB scratch VHDX. Its durability result applies only to that configuration.

**Limits.** Only the measured [I/O workloads](../design/cli.md#31--exported-capability-reports-and-v1-io-acceptance) passed. Neither new storage run recorded a frame interval of 50 ms or longer. The [open cases](planned-tests.md#open-cases-and-evidence) retain #34’s unexplained Windows and Proton outliers, including the separate 70 ms observation, and #114’s 51.285 and 51.901 ms Proton intervals. Matched polling, nested phase, seal, overlay, Notes, and command latency comparisons remain outstanding. Keep the WSL ext4 contention diagnostic, the 9p held-reader failure, ownership through an outage and owner exit, and housekeeping during natural Tail open. Passing repeats did not explain the original housekeeping, Status, Save and Finish, annotation, #98 reservation, or #101 replacement failures. Broader performance and UI qualification remain on the [existing schedule](../implementation-plan.md#43--qualify-overhead-accuracy-and-every-v1-view).

| Package file | SHA-256 |
|---|---|
| Sounding.dll | `3c2ad3683c52a684a6fc7bf8c09e1dbe96a6517ce3106e62a87e2db59d87f37a` |
| CLI/Windows/sounding-cli.exe | `98320e63054b3f6f745241bd457720cb9abec3b48392b00a450ccc51a0ab545a` |
| CLI/Linux/sounding-cli | `26180e82f359fe865ded103ca2b4e6d9cbd99bbb859515210955c240699c8270` |
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |

## Milestone 2 code documentation audit

[#153](https://github.com/SEARATS/sp-sounding/issues/153) · [PR #174 and final evidence](https://github.com/SEARATS/sp-sounding/pull/174) · [Audited source 17f3ae5](https://github.com/SEARATS/sp-sounding/commit/17f3ae5afb3c005f2b0011d9171975c787b2d4ce) against [04696e3](https://github.com/SEARATS/sp-sounding/commit/04696e3a3bbf73c846382b1bb31a3d1dc56ab3b6) · **0.2.31.1**

The [standard](#code-documentation-standard), [External Control and identity](#external-control-and-identity-documentation), [storage and publication](#storage-and-publication-documentation), and [recorder and UI](#recorder-and-ui-documentation) passes cover the original assignments. The [final checklist](planned-tests.md#milestone-2-code-documentation) reconciles later additions and the workflow exception.

- All 184 C# files passed the header and method review in both reader configurations. The 1,573 distinct method and constructor declarations had summaries. All 23 public client contracts, including the two options records, matched their parameters and return types. Three [client examples](../guides/integrators.md#read-a-session-from-net) compiled independently. The stored examples retain their original build numbers.
- The [recorder runner](../../tests/Sounding.Tests/Program.cs) separates child processes, focused checks, and the full package run. The fixture exercised the five-file layout, both native host formats, version metadata, and the plugin entry point. The offline client probe checked implicit phase selection, cancellation before release, and recovery after a published request timed out.
- Release and staging produced zero warnings or errors. Six generated XML files parsed. All 10,600 compiled method definitions matched the baseline, as did the six embedded views in the plugin and the test assembly. All six assemblies were byte-identical in builds without debug symbols. Every package hash matched [2.3c](#23c--cross-platform-recording-and-recovery). Windows passed 49 recorder checks, and Ubuntu under WSL passed 12 focused recorder checks. Both passed nine client groups. The shared-runtime, packaged, and copied CLI each passed 12 groups on Windows and 13 on Ubuntu. The [register](planned-tests.md#open-cases-and-evidence) records a diagnostic issue with oversized checkpoint collections on both revisions. This offline review adds no retail or pacing claims.

## Checkpoint drain and lost replies

[#175](https://github.com/SEARATS/sp-sounding/issues/175) · [PR #176](https://github.com/SEARATS/sp-sounding/pull/176) · Tested [87c3e4f](https://github.com/SEARATS/sp-sounding/commit/87c3e4f6cf93bf7f43f3784890b0a3849d461a9b) against [ff321b8](https://github.com/SEARATS/sp-sounding/commit/ff321b8bf4d74cb13c0c3384388eafbafb836bb3) · **0.2.31.2** · Windows x64 offline

The [§31](../design/cli.md#31--exported-capability-reports-and-v1-io-acceptance) workload filled the retained tables, 512 bookmarks, and 256 phases with dense Unicode text. With a 9,306,346-byte checkpoint in progress, the original Stop timed out before final publication began. Recovery found one successful publication in each format. The corrected writer keeps the sampling limit until cutoff, then drains the sealed checkpoint under the aggregate limit. Stop still waits up to 120 seconds.

| Format | Original timeout and later publication | Corrected Stop during checkpoint | Corrected Stop after checkpoint |
|---|---|---|---|
| ZIP | 120.045 s and 140.082 s | 4.709 s | 1.450 s |
| Directory | 120.040 s and 141.955 s | 6.631 s | 3.358 s |

- With simulated sampling and real file writes, all four corrected runs published once, passed strict validation, and returned to unowned Idle with unchanged checkpoint and final hashes. The two overlap runs peaked at 4,936,129 B in one second and 20,266,436 B in ten seconds across recorder and client writes. With 24 live queries during each uninterrupted checkpoint, the 30-second peak was 2,801,419 B. Client reads were counted separately.
- The [limiter fixture](../../tests/Sounding.Tests/CheckpointFilesFixture.cs) simulated 107.469 seconds of waiting for a full checkpoint, final, and sidecars at conservative byte limits. The simulation excludes serialization and storage latency. The [retail evidence](#23c--cross-platform-recording-and-recovery) remains specific to `0.2.31.1`. This offline run establishes no new physical disk, frame-pacing, or interruption result.
- For [§156](../design/qualification.md#156--task-23b--command-failures-interference-and-client-recovery), preventing Stop and Finish response creation produced unconfirmed results on both formats. [Replay](../../tests/Sounding.Tests/ReplayFixture.cs) recovered the saved Stop result before retry. An independent client check reproduced the exact reply bytes, recovered Finish from retained state, and confirmed that a stale Finish could not release the next capture.
- Windows passed 49 recorder checks, nine client groups, and 12 CLI groups for each of the shared-runtime, packaged, and copied tools. Six focused replay repeats passed after synchronizing the fixture with its release outcome worker. One separate permission-restoration check missed checkpoint 0002. The full suite and four focused repeats passed on the same binaries. The original failure remains unexplained.

| Staged file | SHA-256 |
|---|---|
| Sounding.dll | `b6f49134c23d48d54bff8882bf0898fef0b8dc1bfac54398d5112940dc74924b` |
| CLI/Windows/sounding-cli.exe | `6de285f1168709272cfedb36a5382ef2d79ef7d0de3d41dea5ba5b0d5ce107b9` |
| CLI/Linux/sounding-cli | `93a8d6fb4955be3be6c24c24c180813d9530aea09fa3761d2b00b616b085e155` |
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
