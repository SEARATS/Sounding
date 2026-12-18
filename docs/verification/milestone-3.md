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
