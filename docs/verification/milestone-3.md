# Milestone 3 verification

[Milestone #36](https://github.com/SEARATS/sp-sounding/issues/36) · [Implementation plan](../implementation-plan.md#milestone-3--find-a-costly-mod-and-trace-its-methods) · [Test register](planned-tests.md#recording-and-integration)

## 3.1a · Startup catalog

[#38](https://github.com/SEARATS/sp-sounding/issues/38) · [PR #179](https://github.com/SEARATS/sp-sounding/pull/179) · **0.3.1.1** · [Merge 03d83b0](https://github.com/SEARATS/sp-sounding/commit/03d83b0c01aeaf5b5884ab9a89d06606fb9b13c1)

The full verification run used `9520cb5d53b1d7ba6acd61483a6775cc400371cd`. Its tree `28139033f589ff0af2aec6b4f1c8586e5562cd3a` matches [e450a8b](https://github.com/SEARATS/sp-sounding/commit/e450a8bac2e48f18722e50982b9fb51b7bf4dc1d) after the repository history changed. The documentation head `52a9c5a` reproduced the same DLL and passed the focused suite. The final integration head `2ff9ae7` incorporated the repository link changes from #180 with unchanged source and tests.

The [offline fixture](../building.md#check-the-method-catalog) preserved separate modules with the same token, merged duplicate discoveries, and retained both targets of a shared patch. The scan ran once per successful enable and never repeated over 10,000 idle and 1,000 armed frames. The Windows recorder, client, and CLI suites and the Ubuntu client and CLI suites under WSL passed. SDK 10.0.402 built without warnings or errors. Six XML files parsed.

Both retail guests used the same package at the main menu with External Control off, a BepInEx observer, and a patch-only Anchor Chain fixture. Each reported one scan, three registrations, five entry types, four observer callbacks, both generated steps, and one prefix linked to two targets. Neither scan reported errors or reached its limit.

| Guest | Distinct bodies | Keel starter evidence |
|---|---:|---|
| Windows 11 Pro 10.0.26300 x64 | 52 | FindFile and ReadLoadOrder iterators |
| Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64 | 51 | FindFile iterator |

Both used the Windows x64 player, Sea Power 0.9.3-261116, Unity 6000.0.85.11544624, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, Keel 0.9.0, and Anchor Chain library 1.3.2.0. Scripts SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

The starter modules advertised 1.0.0 with different MVIDs. All other observed rows matched. Both guests logged the existing BepInEx Unity log-writer error. Observer output completed. The running query returned false for a registered observer and an inactive library declaration. [#39](https://github.com/SEARATS/sp-sounding/issues/39) owns the attribution check. This run established discovery only. It did not measure startup latency or frame pacing.

| Package file | SHA-256 |
|---|---|
| Sounding.dll | `6cfa16fe25201271b0f89cf4fd658b7ddd5d4e05b1896effa67e8deb635c1cc1` |
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| CLI/Windows/sounding-cli.exe | `8f12c91bd0568a77cdf3ac4d15c4e518474cef280c1dfa511711b12351c061c6` |
| CLI/Linux/sounding-cli | `eec800be088767d2773adc151ba319c238d938201e3b37c6c6610c50af410d8b` |

## 3.1b · Loader ownership

[#39](https://github.com/SEARATS/sp-sounding/issues/39) · [PR #191](https://github.com/SEARATS/sp-sounding/pull/191) · **0.3.2.1** · [Merge a378f76](https://github.com/SEARATS/sp-sounding/commit/a378f76bccee118c2bd47cf5cabf11f659b27bd8)

Tested `d192f1aab2ec5bd696b47cee29b3ca37b08d849a`. The register-only head `f69b22cb34b140cf0cf2bef634538a82389e3113` rebuilt the same DLL. SDK 10.0.402 produced no warnings or errors. Six XML files parsed. Windows recorder, client, and CLI and native Ubuntu client and CLI under WSL passed. Discovery stayed at one scan per enable over 10,000 idle and 1,000 armed frames.

The first Windows run preserved the locked original and draft, then compressed Save and Finish remained Frozen with a dirty draft and replacement error `0x80070497`. The unchanged binaries passed a full retry. A clean rebuild matched all five hashes and passed. Targeted annotation runs passed 3/3 here and 2/3 on #38, which reproduced the replacement message. Cause unknown. [#63](planned-tests.md) retains the retry and content check.

The [fixture](../building.md#check-the-method-catalog) distinguished dual aliases, conflicting claims, foreign GUIDs, and ambiguous generated bodies. It simulated prepared images with the same published leaf, GUID, version, and token but different effective MVIDs. Only the registered image supported assembly inference. Four source lookups and zero report reads. Neither rig supplied a real prepared image.

Both guests used the same package and the 3.1a player, scripts hash, Unity, BepInEx, HarmonyX, Keel, and Anchor Chain versions above. Each main-menu run with External Control off found three registrations and seven entries in one scan without errors or limits. Both separated a registered BepInEx observer from an inactive declaration despite two false running queries. Both retained two targets, assigned the local helper, and left the conflicting helper shared.

| Guest | Bodies | Keel starter 1.0.0 MVID | Report ms for Sounding and the two fixture entries |
|---|---:|---|---|
| Windows 11 Pro 10.0.26300 x64 | 54 | `d47a0677-503d-4345-aebd-8122bfa2fe6c` | 11, 10, 8 |
| Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64 | 53 | `05645cf9-e7f9-41cf-92e0-b89daf878a8f` | 19, 17, 10 |

Only the starter and its iterator rows differed. Both observers completed despite the known Unity log-writer error. Keel combines preparation and startup in its human report. Catalog milliseconds remained null. Optional structured diagnostics could bind aliases, loaded modules, prepared sources, and startup state. No private loader reads, report parsing, upstream contact, or pacing measurement.

| Package file | SHA-256 |
|---|---|
| Sounding.dll | `0dd80a7a74898ab735263d2ab9529472fbdfbfe3f1be01c5a9f4f47cf964a42f` |
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| CLI/Windows/sounding-cli.exe | `0ad0009953c78e4a0acd5c61775622e12db01221b8afaea59e93b04ebddeb6a1` |
| CLI/Linux/sounding-cli | `8c15759b25953ee075daffdbdd0ac310eb646ac93a2a2eb31d0c0b5d84b392bc` |

## 3.1c · Catalog and coverage revisions

[#40](https://github.com/SEARATS/sp-sounding/issues/40) · [PR #192](https://github.com/SEARATS/sp-sounding/pull/192) · **0.3.3.1** · [Merge 0b6afcb](https://github.com/SEARATS/sp-sounding/commit/0b6afcb36c1dc843e99ce81813a4188c8793ae63)

Tested `c734acd54c23d26b2b2c8d2cfd77999286aab86e`. The merge preserved its tree. SDK 10.0.402 produced zero warnings or errors, and six XML files parsed. Windows recorder, client, and CLI passed, as did the native Ubuntu client and CLI under WSL. One startup scan, no further scans over 10,000 idle and 1,000 armed frames, and one registry read per explicit refresh.

The [offline fixture](../building.md#check-the-method-catalog) published four scans with coverage 1/2/2/3. Two earlier calls retained 11 ticks under one owner and one target, including a call completed after the rescan. Later rows retained 3 and 5 ticks under shared ownership with both targets. Live, frozen, directory, and ZIP results agreed despite slot reuse and an empty final selection. Invalid revisions, stale bodies, uncovered slots, and writes after seal were rejected.

Both guests used the same package and the 3.1a x64 player, scripts hash, Unity, BepInEx, Keel, and Anchor Chain versions above. The build referenced HarmonyX 2.9.0.0. A main-menu observer added a second patch claim in the loaded module and requested one rescan with External Control off. Each guest had seven entries, no scan errors or limits, and the same helper key before and after refresh. One earlier call retained 11 ticks for Anchor40 on TargetB at coverage 1. One later call retained 3 shared ticks on TargetA and TargetB at coverage 2, both live and sealed.

| Guest | Bodies | Keel starter MVID |
|---|---:|---|
| Windows 11 Pro 10.0.26300 x64 | 55 | `d47a0677-503d-4345-aebd-8122bfa2fe6c` |
| Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64 | 54 | `05645cf9-e7f9-41cf-92e0-b89daf878a8f` |

Only the starter and its iterator rows differed. Both logged the existing Unity log-writer error once and completed teardown. Both restored the original bytes and Cloud preference. Spans were synthetic. Only the offline fixture reopened recordings. No automatic refresh, rescan latency, or frame pacing result. [#50](https://github.com/SEARATS/sp-sounding/issues/50) repeats the test with real probes.

| Package file | SHA-256 |
|---|---|
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| Sounding.dll | `3cb2ad185f638e989a95d6831d098c89cb90ebfbf84fb0bb22fd5f3bdf0d39d7` |
| CLI/Linux/sounding-cli | `6ecc6187884a5c6369e069833358bcbc6af2773b1d8676cdd2d1c432a3cdf23a` |
| CLI/Windows/sounding-cli.exe | `48cc700b272faac3d10b4496b41678e60db3e001ffd368747e3f428b8d64bda1` |

## 3.2a · Calibrated probe lifecycle

[#42](https://github.com/SEARATS/sp-sounding/issues/42) · [PR #193](https://github.com/SEARATS/sp-sounding/pull/193) · **0.3.4.1** · [Merge 1cb1088](https://github.com/SEARATS/sp-sounding/commit/1cb108802a5d7ebad070d054cdeb9cff45f644e4)

Tested `916b63c7abe4ae547ca434cc854cfba49e34f6c9` on `0b6afcb36c1dc843e99ce81813a4188c8793ae63`. The merge preserved tree `dad29436df81b3837ba86da2b03443eff53a1556`. SDK 10.0.402 built without warnings or errors. Six XML files parsed. Windows recorder, client, and CLI passed with 56, nine, and 12 PASS lines. Ubuntu .NET 10.0.13 under WSL passed the client and CLI with nine and 13.

The [offline dispatcher](../building.md#check-probe-coexistence) simulated registration and exercised the production callbacks. Baseline captures installed no probes. A repeated finalizer counted once. Calibration, partial installation, rollback, and cleanup faults left successful hooks independent and blocked reuse until failed detachment succeeded. A delayed exit added no calls to a new arm. The tail counted 11,000 wrappers with zero managed bytes for 10,000 warmed callback pairs. The offline reader recovered calibration. A separate local .NET Framework experiment could not load Harmony under the file-origin policy.

Both main-menu runs used the same package, Windows x64 player, Sea Power 0.9.3-261116, Unity 6000.0.85.11544624, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, Keel 0.9.0, and Anchor Chain 1.3.2.0. Scripts SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`. External Control stayed off. Both players ran actual detours. All 12 checks preserved peer order, results 14 and 42 including a skip, and exception identity from the body, prefix, and postfix. Aborted setup returned to Idle. A deliberate rebuild failure left three healthy targets. Each log showed that failure and the known Unity log-writer error only.

| Observation | Windows 11 Pro 10.0.26300 x64 | Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64 |
|---|---:|---:|
| Natural tail calls / updates / frame intervals | 120 / 120 / 119 | 113 / 113 / 112 |
| First arm median bare, timed, and summed span ticks | 30, 1,427, 512 | 306, 3,803, 1,761 |
| First empty span floor in ns per call | 25.00 | 85.99 |
| Floor range across five arms in ns | 25.00–32.62 | 72.31–87.65 |
| First incremental wall ns per call | 68.21 | 170.75 |
| Separate paired wall delta before / with hooks in ns | −0.21 / 64.99 | −0.21 / 154.49 |
| Calls at or below the first floor out of 66,560 | 46,484 | 21,642 |

The 10 MHz stopwatch resolves 100 ns per tick. Each side used 256 warmup calls and five batches of 2,048. The floor divides the median summed span by 2,048. Wall cost divides the difference of batch medians by 2,048. The separate control warmed two methods for 1,024 calls each and alternated order over eight pairs of 8,192. Sub-tick averages describe batches only. Durations retain the measured cost.

Stop, cancellation, tail expiry, and component disable removed Sounding's hooks and heartbeat while retaining both peers. Re-arm recorded one call, including after re-enable. Both guests exited normally with sync disabled, restored 333 profile files, 17 custom files, and 315 Steam entries each, and shut down. Cloud stayed off on Windows and returned to on for Ubuntu. The checks covered explicit hooks and diagnostic counters. No mission, retail allocation, sustained-load, or matched frame pacing measurement. [#50](https://github.com/SEARATS/sp-sounding/issues/50) retains the 3.1c replay with real probes.

| Package file | SHA-256 |
|---|---|
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| Sounding.dll | `739deb145f7a045be8bdbc51c62500df7cc786a8aec508ba431f619be7a1efed` |
| CLI/Linux/sounding-cli | `fad5cc4d0c07885924423d54684840b7b2935cf2116da41eaa6748e39e53f41b` |
| CLI/Windows/sounding-cli.exe | `a233aa194dfcd16a96d81ac2f27e63c9f03550f12627b16a7b916cbaee1dfc60` |

## 3.2b · Per-thread invocation timing

[#43](https://github.com/SEARATS/sp-sounding/issues/43) · [PR #194](https://github.com/SEARATS/sp-sounding/pull/194) · **0.3.5.2** · [Merge 7cd4707](https://github.com/SEARATS/sp-sounding/commit/7cd4707266d6a690ecd6e3c75b84e33b24d7c959)

Tested [0ef4b56](https://github.com/SEARATS/sp-sounding/commit/0ef4b56ad923511100090fee26c93167ef063cc2) on `1cb108802a5d7ebad070d054cdeb9cff45f644e4`. The merge preserved tree `f0c2bf9fc8c9c0f4eddeb72478b89b7b25746481`. The first local **0.3.5.1** test (DLL SHA-256 `1c63d9646b020064a5167b4dd187992f380c4bbf87822c9dd0843ded91f9d710`) missed both workers' last millisecond in its expectations. Clearing simulated registrations before disposal masked the assertion. Moved cleanup after disposal, included [137,138) on both workers, and added heartbeat and grouped checks. Only the corrected build was packaged.

SDK 10.0.402 built without warnings or errors. Six XML files parsed. The Windows recorder, client, and CLI logged 62, nine, and 12 passes. The native Ubuntu client and CLI on .NET 10.0.13 under WSL logged nine and 13. Windows denied the optional disposable symlink. The [offline timing fixture](../building.md#check-per-thread-timing) used simulated Harmony dispatch, production callbacks, and a 1 kHz clock. No retail run.

- A measured parent around an unmeasured intermediary and measured child gave 8/5 and 3/3 ms inclusive/self. The same method kept direct ownership at revision 1 and shared ownership at revision 2. All 45 windows matched. Actual fixture heartbeats at 100, 104, and 108 split the parent into 4/2 and 4/3 ms and the child into 2/2 and 1/1 ms. Entries were two then zero, with no whole calls. Repeated disjoint slices retained 6 ms of work and two entries without duplication.
- Recursion gave 10/7/3 ms inclusive and 1/4/3 ms self plus a 2 ms sibling. A missing middle call invalidated outer self and left a missing parent. Neither another lane nor a new generation repaired a missing relationship. Two exceptional exits preserved the thrown object, then a zero-tick call started a new root.
- Main self was 8 ms. The workers contributed 3 + 5 and 4 + 4 ms. The trace had 14 entries and completions. A separate tick oracle with seed 4302 found zero differences across 5,000 three-lane traces, 527,442 invocations, and 39,360 contributing groups.

The focused run retained 11,000 intervals and allocated zero managed bytes in 10,000 warmed callback pairs, matching 3.2a. Arming with capture setup and calibration allocated 17,693,056 bytes. Reduction of already materialized entries allocated 3,897,336 bytes (3,897,160 in the full suite). These are cumulative calling-thread allocations. No retained-heap, maximum-capacity, retail overhead, or pacing claim. [#44](https://github.com/SEARATS/sp-sounding/issues/44) owns saturation, loss, drain, and late exits. [#50](https://github.com/SEARATS/sp-sounding/issues/50) retains real-probe revision replay. Invocation persistence and caller analysis remain with [#185–#187](../design/later-milestones.md#167--method-and-caller-analysis).

| Package file | SHA-256 |
|---|---|
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| Sounding.dll | `56edc9866503b1cfe31adc13cd866bc50112ee9d0775c35c1bff46470be4d733` |
| CLI/Linux/sounding-cli | `f879d9246982c5c1a0d328bca8a1d48eef0ed4c680ac2e4fec1a35449d059972` |
| CLI/Windows/sounding-cli.exe | `eb5a7e0f7184c3e5860692a692c8fc179497f06815cd47333c9d19497b0abf51` |

## 3.2c · Detail limits and late exits

[#44](https://github.com/SEARATS/sp-sounding/issues/44) · [PR #195](https://github.com/SEARATS/sp-sounding/pull/195) · **0.3.6.2** · [Merge 28f6b14](https://github.com/SEARATS/sp-sounding/commit/28f6b14ae5d24e66fb9698eeed09c9eb5625f838)

Tested [288a63d](https://github.com/SEARATS/sp-sounding/commit/288a63d7fcc4703ae7cb5f666e3d7fb8a64b2ca3) on `7cd4707266d6a690ecd6e3c75b84e33b24d7c959`. The merge preserved tree `0bb821f85ad5c433a240edd87c49a2d1dbf40921`. Local **0.3.6.1** passed the [focused checks](../building.md#check-detail-limits-and-late-exits) with DLL SHA-256 `26bf69c3e0492bb3d34bb540e610878a728c2bb92656ed0501754883b5a824b8`. Added concurrent wrap coverage for **0.3.6.2**, the only packaged build. Five development runs and both committed runs agreed on counts. SDK 10.0.402 produced zero warnings or errors. Six XML files parsed. Windows recorder, client, and CLI logged 68, nine, and 12 passes. Windows denied the optional disposable symlink. Native Ubuntu .NET 10.0.13 under WSL logged nine client and 13 CLI passes.

- Of 262,150 calls, four overwrote completed slots, one hit a live reservation, and one descendant was suppressed. All 262,144 retained calls had inclusive durations. Only 262,143 had valid self durations. The damaged parent lost self time, 262,142 of its children survived, the overwritten ancestor stayed missing, and the next root was valid.
- At depth 66 with 32 additional workers after main, 32 lanes and 64 levels retained 96 of 99 calls with 95 valid self durations. One thread drop, one depth drop, and one suppressed descendant preceded recovery. Eight concurrent writers pinned roots through two wraps. 524,296 calls reconciled to 262,144 unique records, 262,136 overwrites, and 16 drops without a torn observation.
- Stop closed admission and drained for 10 ms. Two nested worker calls remained truncated. One returned during Frozen. After Finish and re-arm, the outer call threw the original exception while the new root occupied lane zero. The old review and 23,303 serialized bytes stayed identical. Two new calls gave 8/5 and 3/3 inclusive/self ticks, 11 counter ticks, and no losses. A finalizer paused inside the clock could write to neither generation. A separate held writer deferred Frozen and barred new writes until release. The next update published once.

The 16 MiB pool holds 262,144 × 64 bytes, plus 32,768 bytes of stack elements outside it. As in 3.2b, 10,000 warmed callback pairs allocated zero managed bytes. Filling from slot four also allocated zero. Explicit arm with calibration rose from 17,693,056 to 18,954,832 bytes. Reducing 11,000 materialized entries rose from 3,897,336 to 4,117,344 bytes. Full-pool read and reduction over one interval allocated 143,625,744 bytes focused and 143,625,840 in the suite. These are cumulative fixture-thread allocations outside callbacks. Retained heap and retail allocation remain unmeasured.

One main-menu launch per guest with External Control off used Sea Power 0.9.3-261116, the Windows x64 player, Unity 6000.0.85.11544624, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, Keel 0.9.0, and Anchor Chain 1.3.2.0. Scripts SHA-256 `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`. Both matched saturation, ancestry loss, stack and lane limits, and recovery. Both preserved the frozen review, published ZIP, exception identity, new stack, and 262,255 peer callbacks. Both returned to Idle without hooks or heartbeat. Only the known Unity log-writer error appeared.

| Retail guest | 262,141 fill calls at 10 MHz | New parent + child ticks | Strictly validated ZIP SHA-256 |
|---|---|---|---|
| Windows 11 Pro 10.0.26300 | 501,386 ticks, 5,228,327 calls/s | 11,636 + 48 = 11,684 | `87cfe81ba34b9392b4010644ee463c2a03915e03e5b0ab56e31376c1cb374b08` |
| Ubuntu 26.04.1 LTS, GE-Proton11-16-x86_64 | 805,867 ticks, 3,252,906 calls/s | 22,505 + 57 = 22,562 | `f097afa9d6ae0c380b15e8f32cb8235326bf9bc61fc7ed5537fc6bb542ad6ba3` |

Both ZIPs carry calibration. Invocation history stays in memory. The fill rates cover one method with one peer. No sustained overhead or pacing claim. [#48](https://github.com/SEARATS/sp-sounding/issues/48) retains batch coverage, [#52](https://github.com/SEARATS/sp-sounding/issues/52) retains maximum-instrumentation writes, [#50](https://github.com/SEARATS/sp-sounding/issues/50) retains real-probe revision replay, and [#185–#187](../design/later-milestones.md#167--method-and-caller-analysis) retain persistence and analysis.

| Package file | SHA-256 |
|---|---|
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| Sounding.dll | `dceb031ca1d7983a455cae5621dec99e3b5e9501839f1b2e1edf7ff1dce985d5` |
| CLI/Linux/sounding-cli | `bcda71a6de0a0c3712ddf4ae0bc1b4825704b1e3ae38e70fcb26a85c558fc08e` |
| CLI/Windows/sounding-cli.exe | `41bc5630d38f8e5fd840c316da00e34ca7b3e4fc85613873fe4619237f8db851` |

## 3.2d · Long-phase percentile study

[#115](https://github.com/SEARATS/sp-sounding/issues/115) · [PR #196](https://github.com/SEARATS/sp-sounding/pull/196) · **0.3.7.1** · [Merge 12b4c6c](https://github.com/SEARATS/sp-sounding/commit/12b4c6ca53cfe54aacec5e179e5ce372ab897d59)

One package built at `a3967b4cf899cdef511c7a7ef431fbca78095f13` from base `28f6b14ae5d24e66fb9698eeed09c9eb5625f838`. A real segment corrected the fixture's nullable warning at `1e03c9a`. A standalone run exposed a first-use allocation. Timer initialization alone did not resolve it. At `6e82a2b3bd2e0e01dc04858b0bc096ada012b6bf`, the fixture recorded warm-up separately and retained the strict allocation check on each measured pass. Three fresh processes reported 24 bytes in the first baseline warm-up and zero in the measured loops. The final [tested head](https://github.com/SEARATS/sp-sounding/commit/241912967054ebf6502310934b6a5ac3ac175bd5) changed only documentation and the merge preserved tree `f6beca1579c6f7e3c1ba9e2716742b0102f0ad3a`. Product files stayed identical after packaging.

Release SDK 10.0.402, six parsed XML files, zero warnings or errors after the fixture correction, 69 recorder, nine Windows client, and 12 Windows CLI passes. Optional Windows symlink creation was denied. Native Ubuntu .NET 10.0.13 under WSL produced nine client and 13 CLI passes. All 1,261 relative links passed. [PR #196](https://github.com/SEARATS/sp-sounding/pull/196) records the commands and exact results.

The production reducer agreed with exact sorting of 32,768 samples. An independent calculation verified the exact full and 4,096-frame retained ranks and all 12 signed errors offline and on both guests. Each group is p50 / p95 / p99 in µs.

| Input | Exact full | Retained | Error at 1 ms | Error at 0.25 ms |
|---|---|---|---|---|
| Steady | 16543 / 17315 / 17383 | 12050 / 12096 / 12100 | −43 / +185 / +117 | +82 / +60 / −8 |
| Hitch-heavy | 16631 / 81308 / 193995 | 12050 / 12096 / 12100 | −131 / +192 / −495 | −6 / +67 / −120 |

A separate boundary check placed 255.999 ms inside the last finite bin and withheld the midpoint at 256 ms. At 256 exclusive rows the counter storage cost was 526,336 or 2,099,200 bytes. The flat .NET table including the capture row allocated 528,416 or 2,107,424 bytes. Nine alternating pairs of 262,144 updates per variant compared two baseline frame totals against the same work plus one lookup and two histogram increments. Cells show median baseline / candidate / paired difference in ns per frame.

| Input and width | Windows .NET | Windows 11 Pro 10.0.26300 | Ubuntu 26.04.1 LTS, GE-Proton11-16-x86_64 |
|---|---|---|---|
| Steady 1 ms | 3.51 / 5.80 / +2.26 | 37.09 / 39.42 / +2.47 | 38.17 / 41.46 / +1.90 |
| Steady 0.25 ms | 3.45 / 5.73 / +2.25 | 37.40 / 39.76 / +2.83 | 37.40 / 45.59 / +5.10 |
| Hitch-heavy 1 ms | 5.63 / 9.60 / +4.05 | 38.11 / 40.37 / +2.12 | 38.73 / 42.19 / +2.86 |
| Hitch-heavy 0.25 ms | 3.54 / 5.79 / +2.27 | 38.11 / 40.20 / +2.27 | 38.70 / 42.66 / +4.14 |

One main-menu launch per guest used Sea Power 0.9.3-261116, the Windows x64 player, Unity 6000.0.85.11544624, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, and Keel 0.9.0. Scripts SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`. Observer SHA-256 was `707c170dcc5b0b2bfd8a5015fa98978bee61c7234333a86e206f56fa102ffae6`. Both matched rank scope, counts, and errors. Only the known Unity log-writer error appeared. **Retail allocation was unavailable** because both guests' counters read zero even during array allocation. Individual retail timing deltas spanned −6.22 to +11.83 ns/frame. The synthetic menu runs exclude setup, queries, descendant rollups, snapshots, persistence, mission load, sustained overhead, and game pacing. Original inventories and sync preferences were restored and both guests were shut down normally.

**Decision.** Keep the existing exact reporting and label the actual retained window and sample count when full-phase ranks are unavailable. Both histogram layouts lose a finite estimate at overflow, and the narrower layout costs roughly four times as much storage. [Decision and labeling rules](../design/later-milestones.md#long-phase-percentile-decision)

| Package file | SHA-256 |
|---|---|
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| Sounding.dll | `70af3c606d030d35c24ec8bf0474dc6501e5e6dddb72b3cf6dc9e95a2a39e93c` |
| CLI/Linux/sounding-cli | `c2f5278b825ecb055a7da9c79aa4ddbb152b7e9118a7a2f496fc423b95f1d800` |
| CLI/Windows/sounding-cli.exe | `b83a262aa6b8ff74daac6b68a1f7855e800554d10cc98c17364fc3d915178af8` |

## 3.3a · Deterministic broad discovery

[#46](https://github.com/SEARATS/sp-sounding/issues/46) · [PR #197](https://github.com/SEARATS/sp-sounding/pull/197) · **0.3.8.1** · [Merge d833df6](https://github.com/SEARATS/sp-sounding/commit/d833df66b55d05695771e5aeb01eafab90de2d2a)

Base `12b4c6ca53cfe54aacec5e179e5ce372ab897d59`. The first product compile at `df4d4c6` caught C# 9 syntax in the C# 8 plugin and produced no package. The successful package used revision `0379e298cd83c50189e1d754c4e736688e35b1be` and tree `e39ecc33b2a6dc3c397c9956c4c8a377889989e4`. The final head `cb6bd1fe2ff8838c64e7c19e968c3b8b0b7e58b2` changed two Markdown files after packaging. The merge preserved its tree `c2225af7ac7b7d05b1ebc1f2214372e4dafbc66c`.

The [broad discovery fixture](../building.md#check-broad-discovery) preserved round order and membership over 100 shuffles at budgets 0, 2, 6, and 256. At the cap it counted 257 eligible bodies, 256 attempts, one budget exclusion, one failed installation, 255 installed probes, two observed probes including one truncated entry, and 253 installed probes with zero calls. It retained zero-eligible groups and the original plan through rescan, skipped calibration for an empty plan, and left no hooks after Stop or Cancel. A late exit preserved the frozen result. Baseline and candidate each allocated zero bytes over 10,000 warmed wrapper pairs.

SDK 10.0.402 built and packaged with zero warnings or errors. Six XML files parsed. Windows recorder, client, and CLI suites recorded 71, nine, and 12 passes. Ubuntu .NET 10.0.13 under WSL recorded nine client and 13 CLI passes. Both standalone tools and the package assembly reported 0.3.8.1. The staged and Release DLLs matched. Final documentation passed 1,269 relative link checks and the cumulative whitespace check. The probes used simulated dispatch. Real detours, broad Arm cost, retail display, and game pacing were outside this offline verification. [Commands and exact results](https://github.com/SEARATS/sp-sounding/pull/197#verification)

| Package file | SHA-256 |
|---|---|
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| Sounding.dll | `82af796cdb5b7078cd1e9459d8b582dcdf05c93630a12063b6d7496bca1c83b1` |
| CLI/Linux/sounding-cli | `41e058c111f3070170c7602afc755300acac3836be98743a385bb03d215eafb1` |
| CLI/Windows/sounding-cli.exe | `3a68c7eabcf5f8a20cc49d36c8185a6d6ea6d8af91b123f868d36bcbeea45cf2` |


## 3.3b · Focused next-run preset

[#47](https://github.com/SEARATS/sp-sounding/issues/47) · [PR #198](https://github.com/SEARATS/sp-sounding/pull/198) · **0.3.9.1** · [Merge a1efaac](https://github.com/SEARATS/sp-sounding/commit/a1efaacd32c35e37fc2e1c8f274480fb417dfcb1)

Base `d833df66b55d05695771e5aeb01eafab90de2d2a`. The accepted package was built at `397911973ba8075421c896c7e68251ab7c333977` (tree `3313e556b385fd975df931d8d7b693b50190a692`). The reviewed head `7ac0a8be262a4da46c0317a7f6acc68389416e8b` changed three Markdown files after packaging.

The local helper used isolated output and equivalent Release DLL invocations. SDK 10.0.402 built with zero warnings or errors and parsed six generated XML files. Windows reported 72 recorder, nine client, and 12 CLI passes. The first Windows CLI run hit a sharing violation opening the synthetic control request. The unchanged binaries passed the full suite on retry. Native Ubuntu .NET 10.0.13 under WSL reported nine client and 13 CLI passes. Both packaged standalone tools and the matching plugin and Release assemblies reported 0.3.9.1. The final documentation passed 1,278 relative links across 32 Markdown files and the cumulative whitespace check.

```text
PASS focused next-run: 2 matched, 1 installed, 1 failed, 2 stale after module change; pinned checkpoint manifest and reopened finals
```

The fixture saved and reloaded two keys. It rejected a foreign GUID and duplicate selection, failed one selected installation, and verified the actual subset in the checkpoint manifest and reopened final after rescan. A second image reused the original tokens with a different effective MVID. It left both keys stale and the next Arm performed zero calibration or probe installs. The fixture exercised simulated Harmony dispatch. The retail witness below exercised real callback detours.

| Package file | SHA-256 |
|---|---|
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| Sounding.dll | `6cce2dffa15e1c0752820fa15cfb8f0f8863ad8c14dc5c68a595ee1699bcd83e` |
| CLI/Linux/sounding-cli | `b0c0e9d4ae0e6df95bfbc258512851abc16108ec36129a3b8aac0011a5122eaf` |
| CLI/Windows/sounding-cli.exe | `1619c3b5d2e08b9fa393be51954370e55eedc9b3cfab15d60df3d2dfb20d2030` |

Used the same package serially on Windows 11 Pro 10.0.26300 and Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64. Both ran the Windows x64 Sea Power 0.9.3-261116 player, Unity 6000.0.85.11544624, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, and Keel 0.9.0. Game scripts SHA-256 was `5e9d1a19fb48fefdc1647eeab028021085dc3f34d6151591ec2c6865503a8b44`.

With External Control off and only the main menu open, the first process saved `local.test.focus47` and `06000003` under effective MVID `895ef925-f531-49d8-a110-e0753d66b5eb`. The second process verified one exact match, armed the normal manual recorder path, and exported after four seconds of real `LateUpdate` calls. In the third process, the witness image changed to MVID `f633579f-399b-4bde-b383-29825eecbaa5`, with the same GUID, signature, and token. The preview showed the key as stale and the new key as a current candidate. The published manifest kept the saved request and an empty installed subset. The preset file stayed byte-identical through all three runs on each guest. The original and changed witness DLL hashes were `376c9fe7d0acf9149ea498d82a0f16bb76d544e1c2fdcd12f0b2a7be0ebf5094` and `af73e44a7b8b136a4357ccaa6a0b2d1cdfe6e556f03e2d15055987a5262559c6`.

Each guest’s native packaged CLI ran `sounding-cli validate --path CAPTURE.zip --strict --json` successfully on both finals. Independent manifest checks compared the preset, log, and exported key sets. The preset SHA-256 was `bcab0ea7dcac098f8f5ba067ce91e16d4591a3d88c53c971bd598618a851a685` on both guests.

| Guest | Image | Frames | Observed callback entries | Installed keys | ZIP SHA-256 |
|---|---|---:|---:|---|---|
| Windows | Original | 234 | 235 | `06000003` | `5ed34f24f7bd3cb4810269c5d84359d59e1045e6bd4f8b0d5c8449d2a6a49096` |
| Windows | Changed | 234 | 0 | Empty | `2c70bedd13e7cd5228b82e9e90aa53312eac5965d7b39689e09c1e6b887e6434` |
| Ubuntu/Proton | Original | 227 | 228 | `06000003` | `937f51b505141c35222f71f4f2ddd266aecc5340f58b36c7291369693c06c99b` |
| Ubuntu/Proton | Changed | 162 | 0 | Empty | `93f28a35d952342660b3cf743ba8e38f7afde6d1adcc7982920c1a015a6eebf4` |

The changed-image Proton run froze on a hitch before the witness requested Stop. Export from the Sounding panel then published the same frozen `TailElapsed` capture. Both guests logged the known BepInEx Unity log-writer error. The retail scenario covers startup, real detours, and final export in the main menu. Checkpoint membership and a deliberately failed installation were verified offline. Game pacing and sustained workload overhead were unmeasured.

Steam Cloud was disabled for all six launches and exits. Original settings, 333 profile files, 17 custom content files, and 315 Steam entries matched on each guest after restoration. Windows retained its original off setting. Ubuntu returned to its original on setting and reported current sync. Both guests shut down normally after transfer verification and scratch cleanup. [Commands and exact results](https://github.com/SEARATS/sp-sounding/pull/198#verification)

## 3.3c · Reproducible whole-mod batches

[#48](https://github.com/SEARATS/sp-sounding/issues/48) · [PR #199](https://github.com/SEARATS/sp-sounding/pull/199) · **0.3.10.1** · [Merge 5592807](https://github.com/SEARATS/sp-sounding/commit/5592807f762c7b7adf23b3e10f51af27427c5283)

Base `a1efaacd32c35e37fc2e1c8f274480fb417dfcb1`. The package was built at the reviewed head `72fb9c8b8e706d1115623d78f8f086538d7b6f4a`. The merge preserved tree `6593423882a1d69d32fd0d57452c645f66f01d35`. The `Sounding.dll` SHA-256 was `0db1d30abce440947803a1653a4e2563c714d074426ec0a61364826d3c459a83`. The first Windows recorder pass encountered a preset replacement error. The unchanged build passed all 73 recorder checks on retry and both selection fixtures independently. [Commands, package hashes, and exact results](https://github.com/SEARATS/sp-sounding/pull/199#verification)

The [offline fixture](../building.md#check-whole-mod-batches) verified stable order and disjoint membership across 100 catalog shuffles. It covered all 300 eligible definitions across two effective modules, including reused tokens, in batches of 256 and 44. The fixture induced one failure per batch. Checkpoints and reopened finals retained the exact requested, installed, and failed identities, with 255 and 43 successful installs and independent totals of 3 and 7 frames. Each batch retired its hooks before re-arm.

The same package ran on Windows 11 Pro 10.0.26300 and Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64. Both used the Windows x64 Sea Power 0.9.3-261116 player, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, and Keel 0.9.0. Fresh processes previewed matching presets, armed through the ordinary manual path in the main menu, and published schema 2.2 finals. Both packaged CLIs accepted their two finals with `validate --strict --json`.

| Configuration | Batch | Requested / installed / failed / observed | Frames | Final ZIP SHA-256 |
|---|---:|---|---:|---|
| Windows | 1 | 256 / 256 / 0 / 256 | 96 | `25eb42b6633cc5883fd6a9fd7be0b8d73896bdd5081699cffb2fd9c2928a2ad1` |
| Windows | 2 | 44 / 44 / 0 / 44 | 144 | `873b69bfd18a028d775645aefec6abbba0f7058d8ccbe37fdb443eee69acbe25` |
| Ubuntu/Proton | 1 | 256 / 256 / 0 / 256 | 96 | `afea5547d48f813b0cb1bd1538164cf14f298945a1111ac9b7da88804efd5ca2` |
| Ubuntu/Proton | 2 | 44 / 44 / 0 / 44 | 144 | `82cf46a8140c6fb1f2689b77f327eee1ed09e82c937931a384333ff946309872` |

For [#52](https://github.com/SEARATS/sp-sounding/issues/52), each platform recorded 24,832 and 6,379 admitted entries in the two batches. The retained `artifacts/task-48/windows-coverage.csv` and `artifacts/task-48/linux-coverage.csv` give all 300 ordered keys, install outcomes, call counts, and per-batch frame totals. Both files have SHA-256 `aa4497571afcc24353220ce4a987e9ef925955622c313b99d15ac5d9d7bde111`. Use them with #44's capacity and truncation evidence for the separate §166 stress run. The retail evidence covers real detours during short main-menu captures. Deliberate failures and checkpoint membership were exercised offline. Sustained overhead, game pacing, and maximum-instrumentation I/O remain unmeasured here. [Membership, presets, and coverage](https://github.com/SEARATS/sp-sounding/pull/199#coverage-for-52)

### Phase 3.3 acceptance

The combined evidence meets [#45](https://github.com/SEARATS/sp-sounding/issues/45) at the supported 256-probe cap. Broad discovery repeats stable one-per-mod rounds and reports distinct exclusion, failure, and zero-call outcomes. Focused presets preserve exact identity through restart and report stale keys after a binary change. Whole-mod batches cover the eligible fixture methods once, with each capture recording its own actual subset and frame total. [#116](https://github.com/SEARATS/sp-sounding/issues/116) inherits the [phase-entry Keel controls finding](../design/later-milestones.md#phase-33-entry-finding).

## 3.3.1a · Keel controls assessment

[#116](https://github.com/SEARATS/sp-sounding/issues/116) · [PR #201](https://github.com/SEARATS/sp-sounding/pull/201) · **0.3.11.1** · [Merge 95c825d](https://github.com/SEARATS/sp-sounding/commit/95c825d17ce4da7b164947c16dfb3ca850e6acd9)

The tested revision was `f7116070e410fbf0ff22d8c8ea2cfa0bb3a846bf`. Only documentation changed through head `9c1820174d8699c93fccb9d8960c68f2f38685a2`. Keel 0.9.0 exposed startup and report state but no public widgets. [The original decision](../design/later-milestones.md#331a-decision--keep-noesis) retained the existing Noesis UI. These results cover the five-file package without Controls.

All 73 Windows recorder checks passed. Client and CLI checks passed on Windows and Ubuntu under WSL. The [controlled comparison](../building.md#check-the-capture-view-model) recorded 39 updates and zero warmed bytes in all 12 pairs with tiered compilation off. Both builds intermittently counted 6,192 bytes with default settings.

Windows 11 Pro 10.0.26300 and Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64 ran the same package on Sea Power 0.9.3-261116 x64 with Keel 0.9.0, BepInEx 5.4.23.2, and HarmonyX 2.9.0.0. With neither optional UI mod and External Control off, Ctrl+Shift+F9 opened Capture at the main menu. Hiding the panel left the overlay visible, and reopening restored Phases. Both runs logged the existing Unity log-writer error and exited normally. This check did not measure game pacing or window transfer.

| Package file | SHA-256 |
|---|---|
| Sounding.dll | `5230fb9d987378bcb48a5b9536b62ccb9c3ed69aafe9163a032e06bb601f9a0a` |
| _info.ini | `79b4e7d07205cf148664196bcbb836e91b01ec42178aae253706060f4cdaec15` |
| LICENSE.txt | `09838f8811f1d573daaf71a9ca579061a0371b876922a32b920e921bd6690012` |
| CLI/Linux/sounding-cli | `fb47d13c2fe0fddf759a97910c661499f91e96dfa6b8b7868bc2e00b7143418f` |
| CLI/Windows/sounding-cli.exe | `37312b8d6ce98d15d7e4a284a742f2423713e317a271b9a2b34e3c5eeb1d22dc` |

## 3.3.1a.1 · Controls qualification

[#202](https://github.com/SEARATS/sp-sounding/issues/202) · [PR #204](https://github.com/SEARATS/sp-sounding/pull/204) · [Reviewed head 37ed2dc](https://github.com/SEARATS/sp-sounding/commit/37ed2dcf3c3fcecf55f247b8ce436939162f3a0f) · [Merge a54317e](https://github.com/SEARATS/sp-sounding/commit/a54317e00f2207002608f830ad97e106f6b9442d)

**Original qualification.** The isolated **0.3.12.1** build used base `c075a11`, a startup guard, and one Hide button from the unchanged sp-controls v0.4.0 DLL. Introducing Controls increased median package startup to [28.91–37.85 times the direct baseline](../design/later-milestones.md#using-sp-controls-in-sounding). The selected **0.3.12.2** five-file package reproduced at the reviewed head. Keel 0.9.0 remains the only separately required mod. [PR #205](https://github.com/SEARATS/sp-sounding/pull/205) confirmed permission to use and redistribute the DLL.

The original Release build, package checks, and fixtures for the recorder, client, and CLI passed, including standalone CLIs on Windows and Linux. Keel fixtures covered version selection, inactive dependencies, and failure handling. Late startup failures remain a limitation. The original tests covered 17 launches per platform. In both duplicate orders, Keel selected one image, the second mod applied its settings once, and Hide preserved the selected tab on reopening. All 132 exports passed ZIP checks. Both direct and bundled builds showed slow feedback. See #204 for per-file hashes, timings, and probe coverage.

| File | SHA-256 |
|---|---|
| Trial Sounding.dll | `825e6a227fdfd1eff00f0447cbed484edcfbbc6fbe5cdb54d2a48bb38415921e` |
| Released Controls.dll | `3d24a34a08ab0688f711721a533708c248095b29f065def8d4800e93283bf15f` |
| Selected Sounding.dll | `4f0ea9a87c4832e1f322068811d2a612ecec7d41ac41317b18b0508315631758` |

### When another mod loads Controls first

On 19 December 2026 we repeated the [preview measurements](recording-checks.md#measuring-the-preview-ui) with the same [0.3.11.1 direct baseline](#331a--keel-controls-assessment) and 0.3.12.1 trial. The rigs ran Windows 11 Pro 10.0.26300 and Ubuntu 26.04.1 LTS with GE-Proton11-16-x86_64, Sea Power 0.9.3-261116 x64, BepInEx 5.4.23.2, HarmonyX 2.9.0.0, and Keel 0.9.0. The main menu ran at 1920×1080 with unchanged UI scale, neither optional UI mod, and External Control off.

In each of 24 launches, a separate test mod supplied the released DLL and a settings provider. The trial retained its bundled copy. Keel loaded only the external image, the provider applied settings once, and Sounding started last. Startup includes both Keel rows and active Sounding callbacks through readiness. It counts Controls once on each side and excludes the provider’s own startup and unrelated game loading.

Each row compares medians of three launches per build with alternating order across pairs. Cold starts used a fresh deployment, BepInEx cache, Sounding configuration, and recordings. Each had an immediate warm restart. OS and shader caches stayed in place.

| Platform | Direct with Controls | Trial with Controls | Difference | Ratio | Sounding alone, direct → trial |
|---|---:|---:|---:|---:|---:|
| Windows cold | 3,643.93 ms | 3,647.27 ms | +3.34 ms | 1.001× | 986.93 → 1,052.12 ms |
| Windows warm | 3,579.51 ms | 3,837.29 ms | +257.78 ms | 1.072× | 967.02 → 1,124.88 ms |
| Proton cold | 3,892.44 ms | 3,826.79 ms | −65.65 ms | 0.983× | 1,086.99 → 1,121.79 ms |
| Proton warm | 3,775.07 ms | 3,849.13 ms | +74.06 ms | 1.020× | 1,059.07 → 1,159.88 ms |

**Startup passed all four shared comparisons.** Each paired increase was under one second. Individual differences ranged from −200 to +594 ms. With three pairs, the lower Proton cold median does not establish a speedup. Excluding the common Controls row, Sounding’s median work increased by 35–158 ms. This comparison covers one external consumer and one converted button.

Each platform ran 22 warm cycles per build including first use. The test harness held measured mouse presses for at least 60 ms and sampled the guest display on the dispatch clock. All 88 exports passed ZIP checks. Observed median and p95 ratios were below 1.5×, and routine completion p95 stayed below 435 ms. Sampling left some comparisons uncertain.

**Panel opening passed the relative check.** [PR #206](https://github.com/SEARATS/sp-sounding/pull/206) applied the former 100 ms cutoff. On Proton, opening p95 was 148.9 ms on direct Noesis and 143.9 ms on the trial. Both missed the [revised feedback target](../design/later-milestones.md#preview-decision-for-bundled-controls). Windows measured 125.1 and 114.9 ms with uncertainty spanning the target. The trial’s median and p95 opening times stayed within 1.5× on both platforms even allowing for sampling uncertainty. These observations include guest display latency and do not isolate Noesis rendering time.

We [rechecked](recording-checks.md#measuring-the-preview-ui) the medians and p95s for feedback and completion across nine measurements per platform. Export acceptance and publication share a click. Of 72 comparisons, 43 passed and 29 need finer timing. None established a regression. The shared feedback delay no longer blocks the trial.

**Decision after review.** [#202](https://github.com/SEARATS/sp-sounding/issues/202) approves sp-controls v0.4.0 for #117 using the shared comparison and the [revised feedback rule](https://github.com/SEARATS/sp-sounding/pull/207). On installations without Controls, the measured additional package work of 3.58–3.99 seconds per launch is an accepted tradeoff. The original ratios remain recorded above. The trial covered one button. The complete UI and six-file package still need verification. Recheck feedback after styling in [#117](https://github.com/SEARATS/sp-sounding/issues/117), across the UI configurations in [#118](https://github.com/SEARATS/sp-sounding/issues/118), and on the preview package in [#52](https://github.com/SEARATS/sp-sounding/issues/52).

## 3.3.1b · Styled development package

[#117](https://github.com/SEARATS/sp-sounding/issues/117) · **0.3.13.1** · Tested implementation `824514e4da1b2fb20de2817696003372b88161cb` from `318f4fb0f63553bfafe8570b028140fb49fca90d` · **Qualification open**

The candidate uses Controls buttons, text editors, and tooltips in the existing UI. The staged six-file package verified the released Controls.dll digest and the two independent executables. Sounding.dll SHA-256 was `938810a82841d698267772e5b7a69a1eb494476ac823e21f36ac13cf0c385954`. The clean rebuild at the implementation revision reproduced all six file hashes. Offline checks included 74 recorder and package groups, nine client groups per platform, and 12 Windows and 13 Ubuntu CLI groups. Both builds met the controlled allocation check with 39 updates and zero warmed bytes in all six paired runs per platform. Windows with default tiering reproduced occasional 6,192-byte results on both versions. All default runs on Ubuntu under WSL counted zero warmed bytes. These fixtures exercise the shared model independently of the retail renderer.

In the main menu, all four **shared Controls startup** medians met the 2× limit against the accepted 0.3.11.1 baseline. Windows cold and warm measured 1.067× and 0.992×. Ubuntu/Proton measured 1.077× and 1.042×. Starting from Keel alone, the added medians were 3.53 seconds cold and 3.57 seconds warm on Windows, and 3.67 seconds cold and 3.66 seconds warm on Ubuntu/Proton. The separately accepted historical cost from #202 was 3.58–3.99 seconds. Both load orders selected one Controls image and applied the external settings provider once on each platform. One Ubuntu player hung after Sounding logged teardown. The replacement cold/warm pair exited normally, and both rigs passed the protected inventory checks after restoration.

The 22 matched cycles per build and platform exercised tabs, editing, overlay, frame and bookmark selection, and export. All 88 exports passed ZIP validation. The corrected frame review resolved 16 of 36 relative comparisons on Windows and 20 of 36 on Proton within 1.5×. The other 36 comparisons remain inconclusive. Routine completion p95 was under 477 ms on both builds and platforms. Proton opening feedback exceeded the advisory 100 ms p95 target on both versions. The initial Proton tab outliers used the later tab-content change as feedback. The raw frames showed the pressed state at 124.5 and 131.9 ms, after the host recorded release. The corrected tab p95 upper estimate is 124.5 ms against 108.3 ms, with sampling bounds crossing the relative limit. The comparison uses the [preview timing procedure](recording-checks.md#measuring-the-preview-ui). The main-menu workload covers the default UI configuration. The compatibility matrix remains assigned to [#118](https://github.com/SEARATS/sp-sounding/issues/118).
