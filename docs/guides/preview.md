# Preview quick start

**For invited testers once a preview is issued.** This is a draft for the first attribution build. If you have the Milestone 1 build, use [Record your first hitch](quick-start.md) instead. The [schedule](../preview-schedule.md) lists what each round covers.

## Before you start

Check the four-part build number, file hashes, game version, and supported setup on your invitation’s build sheet. Keep your prior mod folder, configuration, and recordings backed up outside the game. Include `BepInEx/Sounding/`, any custom capture folder, and older `BepInEx/PerformanceAnalyzer/Captures/` recordings.

With the game closed, install the supplied complete `Sounding` folder under `Sea Power_Data/StreamingAssets/` in the active Steam library. Keep the files on the build sheet together, including the supplied Controls.dll when listed. Use the listed Keel version (at least 0.9.0), the only separately required mod. Enable Sounding, restart, and check Keel’s report. On Linux, the game runs through Proton. Use the native Linux executable for optional automation. Start with the in-game controls.

## Find a slowdown

1. Load a repeatable mission. Close Keel’s report and press **Ctrl+Shift+F9**. Show the overlay. Use **Move displays** and **Lock displays** to place it clear of your controls. Watch the frame-time graph as you repeat the action.
2. Open **Capture**, choose continuous recording and the discovery preset, and arm. Note the recording ID and the indicator. A continuous recording keeps running after a hitch. Hide the panel to play.
3. Press **Ctrl+Shift+B** as you begin the action. Press **Ctrl+Shift+M** at the hitch, then **Ctrl+Shift+E** as the action ends. Stop promptly to retain nearby frames. Wait for **Frozen**.
4. In **Phases**, select the interval. Pick the slowest available frame and look at **Mods**. Write down the leading measured contributor, its observed self time, call count, coverage, and any unexplained time. A mod with no probes could still matter.
5. Export, wait for publication, save any notes, and choose **Finish**. Keep the ZIP or directory and any notes file. If writing fails, keep the game open, correct the problem, and retry the same recording.

## Check the suspected mod

Save a focused selection for the suspected mod. Start a fresh game process with the same mission, speed, camera, and mod set. Confirm the selected methods still match. Repeat the action with the focused preset. Use **Freeze** near a hitch for a short tail or **Stop now** for an immediate cutoff.

In **Methods**, compare the worst call with the number of calls. A single long call and many small calls can cost the same total. Compare inclusive and observed self time on the main thread. Keep worker times separate. Save the result and check the selected frame again after reopening. [Interpret the numbers](user-guide.md#investigate-a-slow-frame)

Follow **Hot path** from the hitch into the measured call tree. Check **Callers** and **Callees** for a change of mod owner, then open one retained call in **Invocations**. Save and reopen the recording. Check the same frame, parent, duration, and coverage. An unmeasured method can sit between two measured calls.

## Send useful feedback

Use the feedback route in your invitation. Include the build, platform, mission, reproduction steps, mod versions, capture reference, frame, suspected method, and any missing coverage. Explain whether it happened again. Report installation or data loss problems immediately. Review names and notes before sharing, and send captures only when needed.

**To go back**, finish saving, exit the game, set the preview folder aside, and restore your previous installation and matching settings. Keep newer recording data separately. Never overwrite your only copy or ask an older reader to rewrite newer files. If Keel reports a failure, keep the preview disabled and include the relevant report excerpt with your feedback.

[Known scope by round](../preview-schedule.md) · [Recording and recovery](user-guide.md) · [Automation](integrators.md)
