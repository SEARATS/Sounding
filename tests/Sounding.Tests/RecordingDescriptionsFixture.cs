// Sounding · Recording description fixture
//
// Purpose
//   Exercise manual description edits, scenario detection, and destination planning offline.
// Responsibilities
//   Check that skipped attempts leave names editable, failed writes preserve their
//   locks, and publication uses the previewed path for both recording formats.

using Sounding;
using static WriterFixture;

internal static class RecordingDescriptionsFixture
{
    /// <summary>Verifies detection preference changes, stale edit rejection, and name and format locks across retries.</summary>
    internal static void Run()
    {
        var host = SeapowerUI.WindowHostManager.Instance;
        var editor = new SeapowerUI.MissionEditorView { IsLoaded = true };
        var binding = Task.FromResult(MissionBinding.Bind(MissionBinding.QualifiedHash, null));
        host.CurrentHost = new SeapowerUI.WindowHostManager { AssociatedObject = editor };
        try
        {
            Check(RetailScenario.Read(binding).Kind == ScenarioKind.MissionEditor, "Missed the editor on the menu host.");
            editor.IsLoaded = false;
            Check(!RetailScenario.Read(binding).Confirmed, "Retained a detached editor.");
        }
        finally { host.CurrentHost = null; }

        string root = Scratch();
        try
        {
            long now = 0;
            var clock = new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch);
            var saved = new List<bool>();
            int detections = 0;
            using var session = new CaptureSession(clock, reserve: () => new SessionAllocation(42, null),
                detect: () => { detections++; throw new InvalidOperationException(); },
                submitCheckpoint: _ => throw new IOException())
            {
                InstallationRoot = root,
                SaveDetection = saved.Add
            };
            var panel = new CapturePanel();
            void Edit(string field, string text) => panel.Edit(session, CapturePanel.Identity(session), field, text);
            session.ToggleDetection();
            Edit("SessionName", "Air/Sea");
            Check(session.SessionName == "Air/Sea" && session.DescriptionError == null, "Lost an ordinary slash.");
            foreach (string text in new[] { "Log `/var/log/game`", "Log (/var/log/game)" })
            {
                Edit("SessionName", text);
                Check(session.DescriptionError != null && session.SessionName == "Air/Sea", "Accepted a path in the panel.");
            }
            Edit("SessionName", "Café");
            Edit("CaptureName", "Café");
            Edit("Scenario", "Briefing");
            session.StartCapture(RecordingMode.Continuous, new CheckpointOptions(30));
            var id = session.CaptureId!.Value;
            session.ToggleDetection();
            session.PollScenario();
            Check(detections == 0 && saved.SequenceEqual(new[] { false }) &&
                session.History!.Scenario == "Briefing", "Detection ignored the saved preference or manual override.");
            // Advance through one due checkpoint with invalid text and another after the edit is corrected.
            Edit("CaptureName", new string('a', 65));
            Check(session.DescriptionError != null && session.PreviewPath == null, "Preview advertised invalid input.");
            now = 30000;
            session.PollCheckpoints();
            Check(!session.NameLocked && !session.CaptureNameLocked && session.Checkpoints!.Skipped == 1,
                "A skipped checkpoint locked stale descriptions.");
            Edit("CaptureName", "Café");
            Edit("Scenario", @"C:\private\example");
            Check(session.DescriptionError != null && session.Scenario == "Briefing", "Accepted a path as a title.");
            Edit("Scenario", "");
            string? first = session.PreviewPath;
            Check(first != null && session.PlannedCheckpoints != null, "Missing checkpoint or final preview.");
            now = 60000;
            session.PollCheckpoints();
            Edit("SessionName", "Changed");
            Edit("CaptureName", "Changed");
            Check(session.NameLocked && session.CaptureNameLocked && session.Checkpoints!.Failed == 1 &&
                session.SessionName == "Café" && session.CaptureName == "Café" && session.PreviewPath == first,
                "A failed first checkpoint left descriptions editable.");
            Check(session.Stop() && session.Discard(id), "Cannot discard after a failed checkpoint.");
            session.Outcomes.Latest?.GetAwaiter().GetResult();
            panel.SyncDescriptions(session);
            Check(panel.SessionText == "Café" && panel.CaptureText == "" && session.NameLocked &&
                !session.CaptureNameLocked && session.PreviewPath == null, "Session and capture lifetimes leaked.");
            session.ToggleDetection();
            session.StartCapture();
            Check(detections == 1 && saved.SequenceEqual(new[] { false, true }) && session.IsSampling,
                "Detection failure blocked manual recording.");
            Check(session.Describe(session.CaptureId!.Value, "Café", "Café", "") &&
                !session.Describe(id, "Café", "Old", "") && session.PreviewPath != first,
                "A stale edit crossed captures or a repeated name reused the old path.");

            foreach (var format in new[] { CaptureFormat.Compressed, CaptureFormat.Uncompressed })
            {
                using var recording = new CaptureSession(clock, reserve: () => new SessionAllocation(51 + (int)format, null))
                {
                    InstallationRoot = root, Format = format
                };
                recording.StartCapture();
                var target = recording.CaptureId!.Value;
                Check(recording.PreviewPath != null && recording.Describe(target, "", "", ""),
                    "Default names required input.");
                recording.History!.RecordFrame(now, now += 20);
                Check(recording.Stop(), "Could not freeze for description changes.");
                string title = new string('界', 64);
                Check(recording.Describe(target, title, title, "Review") && recording.Shortened &&
                    recording.Frozen!.History.CaptureName == title, "Frozen review lost the full Unicode name.");
                string expected = recording.PreviewPath!;
                // Fail after the attempt locks the destination, then change the format before retrying.
                Throws<InvalidOperationException>(() => Save(recording, root, "Review",
                    new CaptureWriter(enqueue: _ => false), null));
                recording.Outcomes.Latest?.GetAwaiter().GetResult();
                recording.Format = format == CaptureFormat.Compressed ? CaptureFormat.Uncompressed : CaptureFormat.Compressed;
                Check(recording.NameLocked && recording.CaptureNameLocked && !recording.Describe(target, title, "", "") &&
                    recording.PreviewPath == expected, "Failed final publication changed the plan.");
                string destination = Save(recording, root, "Review", selection: null);
                Check(destination == expected && (format == CaptureFormat.Compressed ? File.Exists(expected) :
                    Directory.Exists(expected)) && !recording.MayDescribe && recording.Finish(target),
                    "Published path did not match the frozen preview.");
                recording.Outcomes.Latest?.GetAwaiter().GetResult();
            }
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS descriptions, detection, skipped and failed attempts, lock lifetimes, shortened ZIP and directory previews, and retries");
    }
}
