// Sounding · Annotation lifecycle tests
//
// Purpose
//   Catch loss of unsaved edits or measured data when an annotation write fails.
// Responsibilities
//   Exercise export, retry, stale prompts, and the manual choices for leaving frozen review.

using Sounding;
using static WriterFixture;

// Exercise the actual panel commands with a deterministic capture writer. Only
// the supplementary save uses a worker, so every release can be checked at its boundary.
internal static class AnnotationLifecycleFixture
{
    /// <summary>Runs draft and release scenarios for both final recording formats.</summary>
    internal static void Run()
    {
        var root = Scratch();
        try
        {
            foreach (var format in new[] { CaptureFormat.Compressed, CaptureFormat.Uncompressed })
                Exercise(root, format);
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS draft export, independent save failures, retries, stale prompts, all Finish choices, and Discard");
    }

    /// <summary>Checks independent save failure, retry, Finish choices, and Discard against the original capture.</summary>
    private static void Exercise(string root, CaptureFormat format)
    {
        long now = 0;
        using var startup = new StartupSession(() => { }, new SessionClock(() => now, 1_000, DateTimeOffset.UnixEpoch),
            reserve: () => new SessionAllocation(format == CaptureFormat.Compressed ? 12 : 13, null));
        var session = startup.Captures;
        session.InstallationRoot = root;
        session.Format = format;
        WaitCallback? queued = null;
        var panel = new CapturePanel(new CaptureWriter(enqueue: callback => { queued = callback; return true; }));
        void Paint() { now += 251; panel.Refresh(session); }
        void Click(ViewCommand action) => panel.Apply(action, action is ViewCommand.Confirm or ViewCommand.Dismiss or
            ViewCommand.DropChanges ? panel.ConfirmationId : CapturePanel.Identity(session), startup, StartupGate.Ready, root);
        void Edit(string field, string value) => panel.EditNote(session, panel.Target, panel.NoteId, field, value);
        Click(ViewCommand.Panel);
        Paint();
        foreach (var choice in new[] { ViewCommand.Confirm, ViewCommand.DropChanges, ViewCommand.Discard })
        {
            session.StartCapture(RecordingMode.Continuous);
            var id = session.CaptureId!.Value;
            Check(session.MarkPhase(null, id, PhaseAction.Begin, null, "Original", null, "Opening", out _, out _) == null,
                "Missing phase.");
            session.History!.RecordFrame(now, now += 20);
            Click(ViewCommand.Stop);
            Paint();
            var frozen = session.Frozen!;
            var book = frozen.Annotations;
            panel.Apply(ViewCommand.SelectPhase, id, startup, StartupGate.Ready, root, "P0001");
            Click(ViewCommand.NotesTab);
            Edit("label", "Revised");
            Edit("note", "New");
            Click(ViewCommand.RestoreNote);
            Edit("investigation", "First");
            Click(ViewCommand.AddRetrospective);
            Edit("label", "Afterwards");
            Check(panel.NoteId == "A0001" && book.Get("P0001", "label") == "Revised" && book.Get("P0001", "note") == null &&
                book.Get("A0001", "label") == "Afterwards" && book.Dirty, "Draft updates were lost.");
            Click(ViewCommand.AnnotationView);
            Edit("label", "Forbidden");
            Check(!panel.Review.Annotated && book.Get("A0001", "label") == "Afterwards", "Original allowed changes.");
            Click(ViewCommand.AnnotationView);
            Click(ViewCommand.Finish);
            Check(panel.Confirmation == ViewCommand.None && session.Frozen == frozen, "Finish released unpublished data.");

            Click(ViewCommand.Export);
            var parent = frozen.Destination!.SessionDirectory;
            Directory.CreateDirectory(parent);
            var stage = Path.Combine(parent, session.CaptureRef + ".notes.tmp");
            var path = Path.Combine(parent, session.CaptureRef + ".annotations.json");
            File.WriteAllText(stage, "interruption");
            Edit("investigation", "Writing");
            queued!(null);
            Paint();
            var final = frozen.PublishedPath!;
            Check(session.Frozen == frozen && frozen.ExportError == null && !File.Exists(path) && book.Dirty &&
                panel.Message.Contains("not saved") && book.Get("", "note") == "First" &&
                CaptureReader.Validate(final) == RecordingValidity.Valid, "A note failure replaced the recording result.");
            Click(ViewCommand.Finish);
            Click(ViewCommand.Dismiss);
            Check(panel.Confirmation == ViewCommand.None && session.Frozen == frozen && book.Dirty, "Cancel lost edits.");
            Click(ViewCommand.Finish);
            Click(ViewCommand.Confirm);
            frozen.AnnotationWrite!.GetAwaiter().GetResult();
            Paint();
            Check(session.Frozen == frozen && book.Dirty && File.ReadAllText(stage) == "interruption", "Failed save released.");
            File.Delete(stage);
            long bytes = WriteBudget.FinalBytes;
            Click(ViewCommand.SaveNotes);
            frozen.AnnotationWrite!.GetAwaiter().GetResult();
            Paint();
            var saved = File.ReadAllBytes(path);
            Check(WriteBudget.FinalBytes - bytes == saved.Length && !book.Dirty && session.Frozen == frozen,
                "Annotation save missed the shared byte budget or released the capture.");
            var reader = CaptureReader.Open(final);
            var loaded = reader.ReadAnnotations(final, out var warning);
            Check(warning == null && loaded?.Get("A0001", "label") == "Afterwards" &&
                reader.Phases[0].Start.Marker.Label == "Original", "Saved draft changed the original.");
            Edit("investigation", "Second");
            Click(ViewCommand.Discard);
            var stale = panel.ConfirmationId;
            book.Set("", "note", "Changed");
            panel.Apply(ViewCommand.Confirm, stale, startup, StartupGate.Ready, root);
            Check(session.Frozen == frozen && panel.Confirmation == ViewCommand.None, "Stale confirmation released a newer draft.");
            if (choice == ViewCommand.Confirm && OperatingSystem.IsWindows())
            {
                // Unlike the occupied stage above, this reader permits revision comparison
                // and blocks only replacement of a previously saved annotation file.
                using var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                Click(ViewCommand.Finish);
                Click(ViewCommand.Confirm);
                frozen.AnnotationWrite!.GetAwaiter().GetResult();
                panel.PollNotes(session);
                Check(book.Error == "file_in_use" && book.NativeError == unchecked((int)0x80070020),
                    $"{format} replacement reported {book.Error}, HRESULT 0x{book.NativeError:X8}.");
                Check(session.Frozen == frozen && book.Dirty && book.Get("", "note") == "Changed",
                    "Blocked Save and Finish lost the active draft.");
                Check(saved.SequenceEqual(File.ReadAllBytes(path)) && !File.Exists(stage),
                    "Blocked Save and Finish changed the saved version or left a stage.");
                Console.WriteLine($"  {format} annotation replacement blocked at 0x{book.NativeError:X8}. Saved bytes and draft preserved.");
            }
            Click(choice == ViewCommand.Discard ? ViewCommand.Discard : ViewCommand.Finish);
            Click(choice == ViewCommand.Discard ? ViewCommand.Confirm : choice);
            if (choice == ViewCommand.Confirm)
            {
                frozen.AnnotationWrite!.GetAwaiter().GetResult();
                panel.Views.PanelVisible = false;
                panel.PollNotes(session);
                panel.Views.PanelVisible = true;
                Check(!book.Dirty && session.State == CaptureState.Idle,
                    $"{format} Save and Finish left {session.State}, dirty={book.Dirty}, error={book.Error}, HRESULT 0x{book.NativeError:X8}.");
                Check(AnnotationBook.Load(final, session.Id, id, frozen.LastSegment.CaptureRef!).Get("", "note") == "Changed",
                    $"{format} Save and Finish released without publishing the changed note.");
            }
            else Check(saved.SequenceEqual(File.ReadAllBytes(path)), "Discard rewrote saved edits.");
            Paint();
            Check(session.State == CaptureState.Idle && CaptureReader.Validate(final) == RecordingValidity.Valid,
                "Release lost the original evidence.");
            File.WriteAllText(path, "{");
            Check(CaptureReader.Validate(final) == RecordingValidity.ValidWithWarnings &&
                CaptureReader.Open(final).Manifest.CaptureId == id.ToString("N"), "Bad annotations broke original review.");
        }

        // Exercise the command handlers directly, even when the visual controls
        // are disabled. A controller may inspect both views without yielding ownership.
        var owner = Guid.NewGuid();
        session.StartControlled(owner, "Controller", null, null, null);
        session.History!.RecordFrame(now, now += 20);
        Check(session.Stop(owner), "Could not freeze a controlled recording.");
        Paint();
        Click(ViewCommand.NotesTab);
        Edit("investigation", "Forbidden");
        Click(ViewCommand.AddRetrospective);
        Click(ViewCommand.SaveNotes);
        Check(panel.NotesTab && panel.Review.Annotated && session.Controller == owner &&
            session.Frozen!.Annotations.Version == 0 && session.Frozen.AnnotationWrite == null,
            "Panel annotation commands changed a controlled recording.");
        Click(ViewCommand.AnnotationView);
        Check(!panel.Review.Annotated && session.External, "Original view disrupted external ownership.");
    }
}
