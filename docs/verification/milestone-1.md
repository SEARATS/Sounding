# Milestone 1 verification

The [implementation plan](../implementation-plan.md#milestone-1--capture-a-trustworthy-retail-baseline) defines the milestone exit criteria. This summary records accepted task results and links to their reproduction steps and evidence.

## 1.1a · Build the plugin, test assembly, and Workshop package

The clean checkout at `62612b5ae7bc1730b28d54703e7114ac094f30ef` built against installed Sea Power and loader references on a Windows host using .NET SDK `10.0.402` and an empty local NuGet feed. The Release build and package completed with zero warnings and zero errors. The package contained one `Sounding.dll`, and the offline fixture verified its metadata and package contents without launching Sea Power. [Task #4](https://github.com/SEARATS/Sounding/issues/4) · [PR #71 and reproduction commands](https://github.com/SEARATS/Sounding/pull/71)

`Sounding.dll` SHA-256 `22bd1a253bb175176ecd52f10a4afa51d2061a69b0eaf1057a7bc6adb9b27072`

## 1.1b · Integrate Keel startup and teardown

The package from `bb29a9f8b725d3ee3c19f283af1ec3e90b92c3f6` passed the offline lifecycle and package fixtures. Both retail rigs ran Sea Power `0.9.3-261116`, BepInEx `5.4.23.2`, and HarmonyX `2.9.0`. The Windows guest was Windows 11 Pro `10.0.26300` x64, and the Linux guest was Ubuntu `26.04.1` x86-64 with GE-Proton11-16.

On both rigs with Keel `0.9.0`, Sounding deferred discovery until startup completed and yielded shortcut input while the Keel report was open. Keel’s live disable released the controls once with zero patches removed. With Keel `0.8.0`, Sounding allowed manual arming at the main menu and denied it from Scenarios. A fresh start with Sounding omitted showed no running Sounding entry or shortcut response. [Task #5](https://github.com/SEARATS/Sounding/issues/5) · [PR #72 and retail evidence](https://github.com/SEARATS/Sounding/pull/72)

`Sounding.dll` SHA-256 `3c4e52a574b5715e27431c024772a236e46029d00de8d860886ac92a181bbe64`
