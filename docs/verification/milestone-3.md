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
