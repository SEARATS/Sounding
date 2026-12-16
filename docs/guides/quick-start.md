# Record your first hitch

Use this walkthrough with the [verified Milestone 1 build](../verification/milestone-1.md) on Windows or the tested Ubuntu/Proton configuration. If you have an invitation to test a later build, use the [preview quick start](preview.md) for its additional controls.

## Open the overlay

1. Enable Keel and Sounding in Sea Power’s Mod Manager and restart the game. For a local development build, follow the [installation steps](../building.md#check-keel-startup-and-teardown). The current development build requires Keel 0.9.0 or newer. If the controls do not respond, check the [startup diagnostics](../building.md#check-keel-startup-and-teardown).
2. Close Keel’s startup report. With the game focused, press **Ctrl+Shift+F9** to open Sounding. Choose **Show overlay**.
3. Choose **Move displays**, drag the overlay clear of the game controls, and select **Lock displays**. During play, clicks pass through the compact displays. Use **Reset Sounding layout** to bring back a misplaced native view.
4. In a mission, choose **Arm** once. Look for the recording indicator and advancing frame numbers. Hide the panel to watch the game. Hiding a display leaves the recorder running.

**Read the graph.** Game FPS covers the last second. The median describes a typical frame over the last five seconds. The peak is the slowest observed interval in that window. At 60 FPS the reference line represents about 16.7 ms. A 53 ms frame can produce a noticeable hitch even when the FPS looks normal. Changing the budget changes the reference line. Each graph has its own scale.

## Mark the event and save it

1. Just before you reproduce the slowdown, press **Ctrl+Shift+M** to leave a bookmark.
2. In Milestone 1 and the default manual mode, a frame of 50 ms or longer triggers a two-second tail. In builds from `0.2.7.1`, you can [choose Continuous](user-guide.md#choose-a-recording-mode) before arming to keep recording through hitches. **Freeze** requests the same tail manually. For an immediate cutoff, use **Stop now** or **Ctrl+Shift+S**. Wait for **Frozen**.
3. Open the panel again. Choose **Slowest** and step through **Previous** and **Next**. Note the frame number, segment, marker, and timing. **Latest** returns to the newest retained frame. The top of the panel still summarizes the most recent intervals.
4. Enter a short description without private details, or check the detected scenario in builds from `0.2.7.1`. Choose **Export capture** (**Export** in current development builds) and wait for the saved path. If export fails, keep the game open, correct the storage issue, and retry while the recording is Frozen.
5. Keep the whole exported folder. Choose **Finish** after saving. You can now arm again in the same game session. [Reopen the baseline recording offline](../building.md#reopen-a-capture-offline) to check that the selected frame survived.

> **Protect an unsaved baseline recording.** In M1, pressing Arm again during sampling cancels it. Finish and Discard can release unsaved frozen data. Avoid **Ctrl+Shift+D** unless you intend to lose that recording. In the [Milestone 2 development build](../building.md#check-shared-command-execution), Arm works only when idle, Finish requires successful publication, and Cancel and Discard always ask for confirmation.

## Record a longer session in the M2 development build

On **Capture**, select **continuous** so hitches leave markers while recording continues. Name the recording and arm once. Use **Ctrl+Shift+B** to begin an interval, **Ctrl+Shift+M** to note a hitch, and **Ctrl+Shift+E** to end the interval. Stop near the event. To inspect a specific interval, [select a phase](user-guide.md#review-a-phase) and choose **Slowest** on **Capture**. Use [Notes](user-guide.md#annotate-a-recording) to describe what you found. Check the destination, export, and select **Finish** when the recording and any edits are saved. The CLI remains planned. Arm again for another attempt in this session.

For a long investigation, enable checkpoints before arming. They preserve summaries if the process ends unexpectedly. Save the final recording to retain available individual frames. [Complete recorder instructions](user-guide.md#record-a-session)

## If something looks wrong

- **The panel stays closed.** Click back into the game, close the Keel report, release the keys, and try again. Check the configured Panel key if you changed it.
- **The graph stopped.** Check for Frozen or an automatic hitch trigger. Save before re-arming.
- **GPU is unavailable or unaligned.** Continue with frame timing. A missing reading is unknown. A GPU observation received near the hitch may describe a different frame.
- **You want to identify the mod.** M1 captures the slow frame. Method attribution is planned for M3. See [the investigation workflow](user-guide.md#investigate-a-slow-frame).

[User guide](user-guide.md) · [Automation and integration](integrators.md)
