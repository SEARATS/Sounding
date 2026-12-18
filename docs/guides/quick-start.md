# Record your first hitch

Use the [Milestone 2 development build](../verification/milestone-2.md) to record a short investigation, check the saved file, and try again without restarting Sea Power. For the [Milestone 1 baseline](../verification/milestone-1.md), follow the hitch steps below. The [preview quick start](preview.md) is for a later invitation-only build.

## Open the overlay

1. [Install the complete mod](user-guide.md#set-up-and-find-the-controls), enable Keel and Sounding in Sea Power’s Mod Manager, and restart the game. The development build requires Keel 0.9.0 or newer. Check the [startup diagnostics](../building.md#check-keel-startup-and-teardown) if Sounding is missing.
2. Close Keel’s startup report. With the game focused, press **Ctrl+Shift+F9** to open Sounding. Choose **Show overlay**.
3. Choose **Move displays**, drag the overlay clear of the game controls, and select **Lock displays**. Clicks now pass through the compact displays. Use **Reset Sounding layout** to bring back a misplaced native view.
4. In a mission, pick a recording mode **before** you arm. For a short hitch, keep the default and follow the next section. To mark an entire sequence of events, [switch to Continuous](#record-a-longer-session-in-the-m2-development-build).

**Read the graph.** Game FPS covers the last second. The median describes a typical frame over the last five seconds. The peak is the slowest observed interval in that window. At 60 FPS the reference line represents about 16.7 ms. A 53 ms frame can produce a noticeable hitch even when the FPS looks normal. Changing the budget changes the reference line. Each graph has its own scale.

## Mark the event and save it

1. Choose **Arm** once. Look for the recording indicator and advancing frame numbers. Hide the panel to watch the game. Recording continues while the panel is hidden.
2. Just before you reproduce the slowdown, press **Ctrl+Shift+M** to leave a bookmark. In the default mode, a frame of 50 ms or longer triggers a two-second tail. **Freeze** requests the same tail manually. For an immediate cutoff, use **Stop now** or **Ctrl+Shift+S**. Wait for **Frozen**.
3. Open the panel again. Choose **Slowest** and step through **Previous** and **Next**. Note the frame number, segment, marker, and timing. **Latest** returns to the newest retained frame.
4. In the development build, [save and check the recording](#save-reopen-and-record-again). In M1, enter a short description without private details, choose **Export capture**, and wait for the saved path. Keep the entire folder and choose **Finish**. [Reopen the baseline recording offline](../building.md#reopen-a-capture-offline) to check the selected frame.

> **Protect an unsaved baseline recording.** In M1, pressing Arm again during sampling cancels it. Finish and Discard can release unsaved frozen data. Avoid **Ctrl+Shift+D** unless you intend to lose that recording. In M2, Arm works only when idle, Finish requires successful publication, and Cancel and Discard ask for confirmation.

## Record a longer session in the M2 development build

1. On **Capture**, click **Freeze on hitch** so the button reads **Continuous**. Enter a short **Capture name**, such as `Transit`. Choose **Arm** once and note the recording number. Hitches now leave markers while recording continues.
2. Leave the text field and hide the panel. With the game focused, press **Ctrl+Shift+B** to begin a phase, **Ctrl+Shift+M** to mark an event, and **Ctrl+Shift+E** to end the phase. Release the keys between shortcuts.
3. Press **Ctrl+Shift+S** and wait for **Frozen**. Reopen the panel, [select the completed phase](user-guide.md#review-a-phase) on **Phases**, and return to **Capture**. Check that the phase name appears above the recording names. In **Frame review**, choose **Slowest** to jump to the longest retained frame in that phase. Use [Notes](user-guide.md#annotate-a-recording) to describe the event.

For longer runs, set up [periodic checkpoints](user-guide.md#periodic-checkpoints) before launching the game. Each completed checkpoint holds a cumulative summary. Save the final recording to keep the available individual frames.

## Save, reopen, and record again

Choose **Export** and wait for the saved path. If saving fails, keep the game open, [correct the storage problem](user-guide.md#when-a-save-fails), and retry at the same destination. Keep the ZIP or entire exported folder beside its optional annotations file. Match them by recording number. For example, `S0001-C0005_channel.zip` pairs with `S0001-C0005.annotations.json`. Use **Save annotations** for later edits.

To check the saved copy, open a terminal in the [Sounding mod folder](user-guide.md#run-the-packaged-tools). Replace `PATH` with the full path to the ZIP or exported folder. These checks also work after the game closes.

**Windows PowerShell**

```powershell
.\CLI\Windows\sounding-cli.exe validate --path "PATH" --strict
.\CLI\Windows\sounding-cli.exe inspect --path "PATH"
```

**Linux with Proton**

```bash
./CLI/Linux/sounding-cli validate --path "PATH" --strict
./CLI/Linux/sounding-cli inspect --path "PATH"
```

Look for **Valid**, then match the recording number, name, frame counts, bookmarks, and phases. Add `--annotated` to Inspect to read saved edits. Check the heading for **original** or **annotated**. The `annotated True` row means edits are available in either view. If a check fails, keep the files and review the diagnostic before releasing the capture.

Once the recording and edits are safe, select **Finish**. At **Idle**, give the next recording a different name and choose **Arm**. The session number stays the same and the capture number advances. Mark, stop, save, and finish the second recording. Reopen both saved paths to compare them.

## Record with the panel closed

For automated tests, [enable External Control](user-guide.md#publish-recorder-state) before launch. Leave it off for ordinary play. Use the [step-by-step CLI commands](integrators.md#bracket-a-workload-yourself) with the native tool above. The Linux tool runs outside Proton.

1. Wait for **ready**, check the live version and session, and wait for **startable**. Start a named recording. Keep the returned session and capture IDs and use the same controller for each action.
2. Begin a phase, mark the event, end the phase, and use **Stop**. The CLI saves the recording and holds it Frozen. Resolve its returned destination under the active installation’s `BepInEx` folder.
3. Validate and inspect that exact path. Match both IDs and check the phase, bookmark, and coverage. Only then use **Finish** from the same controller. Confirm live **Idle** with no owner. Repeat with a new name and capture ID, then inspect both paths. If a reply goes missing, [check the original request](integrators.md#handle-failures-without-duplicating-work) before issuing another command.

## If something looks wrong

- **The panel stays closed.** Click back into the game, close the Keel report, release the keys, and try again. Check the configured Panel key if you changed it.
- **The graph stopped.** Check for Frozen or an automatic hitch trigger. Save before re-arming.
- **GPU is unavailable or unaligned.** Continue with frame timing. A missing reading is unknown. A GPU observation received near the hitch may describe a different frame.
- **You want to identify the mod.** M1 captures the slow frame. Method attribution is planned for M3. See [the investigation workflow](user-guide.md#investigate-a-slow-frame).

[User guide](user-guide.md) · [Automation and integration](integrators.md)
