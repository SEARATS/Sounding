// Sounding · External Control command fixture
//
// Purpose
//   Exercise command targeting, recorder ownership, and the shared slot lifecycle.
// Responsibilities
//   Fail if idle polling rewrites the snapshot, commands bypass their owner or
//   state checks, or publication, release, and takeover lose recording data.
// Design references
//   §§07–09, 47, and 52–55 of the development specification.

using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Sounding;
using static WriterFixture;

internal static class CommandFixture
{
    /// <summary>Runs the command and takeover checks, using the Windows slot implementation when available.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            Cadence(root);
            if (OperatingSystem.IsWindows()) Lifecycle(root);
            else Console.WriteLine("  Shared slot lifecycle requires Windows file operations.");
            Takeover(root);
            SealedTakeover(root);
            RetryCleanup(root);
            Console.WriteLine(OperatingSystem.IsWindows()
                ? "PASS shared commands, targeting, observers, retention, retry, and release"
                : "PASS poll cadence, takeover, and protection without Windows slot operations");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Counts idle polls and publications with External Control disabled and at both supported intervals.</summary>
    private static void Cadence(string root)
    {
        using var session = new CaptureSession(new SessionClock());
        foreach (int interval in new[] { 0, 100, 200 })
        {
            var warnings = new List<string>();
            using var control = new ExternalControl(root, new ControlSettings(interval > 0, [], interval),
                "0.9.0", "game", "unity", _ => { }, warnings.Add);
            for (int i = 0; i <= 1000; i++)
            {
                double now = i * 0.010001;
                control.Tick(session, now);
                control.Complete(now);
            }
            Console.WriteLine($"  {interval} ms, 1,001 ticks, {control.Polls} polls, {control.Attempts} publications");
            if (OperatingSystem.IsWindows() || interval == 0)
                Check(warnings.Count == 0, "Unexpected warning during idle polls.");
            else
                Check(warnings is [var warning] && warning.Contains("request.json"),
                    "Expected a single warning when Windows slot operations are unavailable.");
            Check(control.Polls == (interval == 0 ? 0 : 10000 / interval) &&
                control.Attempts == (interval == 0 ? 0 : 1), "Wrong cadence or an idle rewrite.");
        }
    }

    /// <summary>Exercises admission, owner and target checks, observation during export, publication retry, and release through the slot.</summary>
    [SupportedOSPlatform("windows")]
    private static void Lifecycle(string root)
    {
        long ticks = 0;
        using var startup = new StartupSession(() => { }, new SessionClock(() => ticks, 1000, DateTimeOffset.UtcNow),
            reserve: new SessionAllocator(root).Reserve);
        var session = startup.Captures;
        session.Format = CaptureFormat.Uncompressed;
        WaitCallback? write = null;
        var writer = new CaptureWriter(enqueue: callback => { write = callback; return true; });
        using var control = new ExternalControl(root, new ControlSettings(true, []), "0.9.0", "game", "engine",
            _ => { }, message => throw new InvalidDataException(message), writer);
        string folder = Path.Combine(root, "Sounding", "Control");
        string slot = Path.Combine(folder, "request.json");
        var controller = Guid.NewGuid();
        var observer = Guid.NewGuid();
        double now = 0;
        // Allow atomic replacement while a snapshot or reply is open for reading.
        JsonElement Read(string file)
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            return document.RootElement.Clone();
        }
        JsonElement Snapshot() => Read(Path.Combine(folder, "session.json"));
        void Tick()
        {
            control.Tick(session, now += .21);
            control.Complete(now);
        }
        void WaitFor(Func<bool> done)
        {
            for (int i = 0; i < 1000 && !done(); i++) { Tick(); Thread.Sleep(1); }
            Check(done(), "No progress.");
        }

        Guid Submit(string command, object? parameters = null, Guid? owner = null, Guid? target = null,
            long? revision = null, bool expired = false)
        {
            bool live = command is "status" or "capabilities";
            Guid id = Guid.NewGuid();
            var time = DateTimeOffset.Now.AddSeconds(expired ? -30 : 0);
            var state = Snapshot();
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                file_type = "sounding.external_control.request", schema_version = "1.0", command,
                request_guid = id, session_guid = session.Id, controller_guid = owner ?? controller,
                sequence = state.GetProperty("next_sequence").GetInt64(),
                capture_guid = live || command == "start" ? null : target ?? session.CaptureId,
                expected_state_revision = live ? (long?)null : revision ?? state.GetProperty("state_revision").GetInt64(),
                created_at = time, expires_at = time.AddSeconds(10), parameters = parameters ?? new { }
            });
            File.WriteAllBytes(slot + ".tmp", bytes);
            File.Move(slot + ".tmp", slot);
            return id;
        }

        JsonElement Receive(Guid id, string? reason = null)
        {
            string path = Path.Combine(folder, "Responses", id + ".json");
            WaitFor(() => File.Exists(path));
            var reply = Read(path);
            Check(reply.EnumerateObject().Count() == 19 && reply.GetProperty("request_guid").GetGuid() == id &&
                reply.GetProperty("reason_code").GetString() == reason &&
                (reply.GetProperty("outcome").GetString() == "succeeded") == (reason == null), reply.ToString());
            return reply.GetProperty("result");
        }

        Tick();
        var initial = Snapshot();
        Receive(Submit("status", owner: observer));
        Receive(Submit("capabilities", owner: observer));
        Check(session.SessionRef == null && Snapshot().GetProperty("state_revision").GetInt64() == 1 &&
            initial.GetProperty("ready").GetBoolean(), "Observation armed or revised the recorder.");
        foreach (string name in new[] { "Log `/var/log/game`", "Log (/var/log/game)" })
            Receive(Submit("start", new { name }), "invalid_parameters");
        Receive(Submit("start", new { mode = "unsupported" }), "invalid_parameters");
        Receive(Submit("start", new { mode = "freeze-on-hitch", preset = "focused" }), "preset_unavailable");
        Receive(Submit("start", new { mode = "freeze-on-hitch" }, expired: true), "request_expired");
        var start = Submit("start", new { mode = "freeze-on-hitch", session_name = "Series", name = "Test 1",
            controller_name = "Lab", scenario = "Mer Baltique" });
        WaitFor(() => !File.Exists(slot));
        Check(session.State == CaptureState.Idle &&
            Snapshot().GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == start,
            "Start ran before publishing pending progress.");
        var active = Receive(start);
        Check(active.GetProperty("measurement_reason").GetString() == "no_frame_observed" &&
            active.GetProperty("providers").GetArrayLength() == 15, "Start lost the initial provider states.");
        Guid id = active.GetProperty("capture_guid").GetGuid();
        Check(session.IsSampling && session.CaptureId == id && session.Controller == controller &&
            !session.Cancel() && !session.Freeze() && !session.Stop() && !session.Mark() &&
            startup.Advance(StartupGate.Ready, true) == ArmResult.None, "Manual mutation escaped the gate.");
        ticks += 500_000;
        Tick();
        Check(session.IsSampling && session.Controller == controller, "Silence lost ownership.");
        Receive(Submit("mark", owner: observer), "controller_mismatch");
        Receive(Submit("mark", target: Guid.NewGuid()), "capture_mismatch");
        Receive(Submit("mark", revision: 1), "state_revision_mismatch");
        Receive(Submit("mark", new { label = new string('a', 97) }), "invalid_parameters");
        var mark = Receive(Submit("mark", new { label = "=1, 海", category = "Air/Sea", note = "café" }));
        Check(mark.GetProperty("marker_ref").GetString() == "M0001", "Rejected bookmark consumed a reference.");
        Check(mark.GetProperty("origin").GetString() == "external" && mark.GetProperty("segment").GetInt64() == 1 &&
            mark.GetProperty("frame").ValueKind == JsonValueKind.Null &&
            new[] { "created_at", "received_at", "applied_at" }.All(key => mark.GetProperty(key).TryGetDateTimeOffset(out _)),
            "Lost external bookmark context or timestamps.");
        Receive(Submit("finish"), "invalid_recorder_state");
        var stop = Submit("stop");
        WaitFor(() => session.State == CaptureState.Writing);
        foreach (string name in new[] { "status", "capabilities" })
        {
            var live = Receive(Submit(name, owner: observer));
            Check(live.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == stop &&
                live.GetProperty("recorder_state").GetString() == "writing" &&
                live.GetProperty("last_completion").GetProperty("command").GetString() == "mark",
                "Live query lost pending or completed work.");
        }
        Receive(Submit("finish"), "invalid_recorder_state");
        Receive(Submit("stop"), "export_in_progress");
        // Obstruct the capture directory after admission to force a write failure.
        string blocked = Path.Combine(root, "Sounding", "Captures");
        File.WriteAllText(blocked, "occupied");
        write!(null);
        Receive(stop, "io_error");
        Check(session.Controller == controller && session.State == CaptureState.Frozen && session.CaptureId == id,
            "Publication failure lost the recording.");
        Receive(Submit("finish"), "publication_required");
        File.Delete(blocked);
        var retry = Submit("stop");
        WaitFor(() => session.State == CaptureState.Writing);
        write!(null);
        string destination = Receive(retry).GetProperty("destination").GetString()!;
        string path = Path.Combine(root, destination);
        var data = CaptureReader.Open(path).Manifest;
        Check(data.Scenario == "Mer Baltique" && data.CaptureName == "Test 1" && data.SessionName == "Series" &&
            data.Bookmarks is [{ Label: "=1, 海", Category: "Air/Sea", Note: "café", Received: not null, Created: not null }],
            "Lost recording metadata.");
        Check(Receive(Submit("stop")).GetProperty("destination").GetString() == destination, "Repeated export changed location.");
        Directory.Move(path, path + ".moved");
        Receive(Submit("stop"), "publication_moved");
        Check(!Directory.Exists(path) && Directory.Exists(path + ".moved"), "Relocated publication changed.");
        string outside = Path.Combine(root, "outside-session");
        Directory.Move(path + ".moved", outside);
        Receive(Submit("stop"), "path_not_found");
        Check(!Directory.Exists(path) && Directory.Exists(outside), "Missing publication recreated.");
        Directory.Move(outside, path);
        string manifest = Path.Combine(path, "manifest.json");
        var original = File.ReadAllText(manifest);
        File.WriteAllText(manifest, original.Replace(id.ToString("D"), Guid.NewGuid().ToString("D")));
        Receive(Submit("stop"), "publication_mismatch");
        File.WriteAllText(manifest, original);
        Receive(Submit("finish", owner: observer), "controller_mismatch");
        var finish = Receive(Submit("finish"));
        Check(session.State == CaptureState.Idle && session.SessionName == "Series" && session.Scenario == null &&
            session.Controller == null && session.CaptureName == null && finish.GetProperty("capture_guid").GetGuid() == id &&
            Directory.Exists(path), "Finish lost evidence or retained the capture.");
        Receive(Submit("start", new { mode = "freeze-on-hitch", session_name = "Changed" }), "session_name_locked");
        var folderInfo = new DirectoryInfo(session.SessionDirectory!);
        using var identity = WindowsIdentity.GetCurrent();
        var denied = new FileSystemAccessRule(identity.User!, FileSystemRights.CreateDirectories, AccessControlType.Deny);
        var acl = folderInfo.GetAccessControl();
        acl.AddAccessRule(denied);
        try
        {
            folderInfo.SetAccessControl(acl);
            Receive(Submit("start"), "permission_denied");
            Receive(Submit("start", new { mode = "continuous", duration_seconds = 1 }), "permission_denied");
            Check(session.State == CaptureState.Idle && session.CaptureId == null, "Unavailable storage allowed arming.");
            session.StartCapture();
            Check(session.CaptureRef == session.SessionRef + "-C0002" &&
                CapturePanel.IdentityLabel(session).Contains("permission_denied") &&
                CapturePanel.IndicatorLabel(session).Contains("storage"), "Missing manual warning or consumed identity.");
        }
        finally
        {
            acl.RemoveAccessRuleSpecific(denied);
            folderInfo.SetAccessControl(acl);
        }
        Tick();
        Receive(Submit("mark"), "manual_control_active");
        Check(session.Stop() && session.Frozen!.PublishedPath == null && !session.Finish(session.CaptureId!.Value),
            "Manual Stop published or released.");
        var panel = new CapturePanel();
        panel.RequestDiscard(session);
        Check(panel.Confirmation == ViewCommand.Discard && session.State == CaptureState.Frozen, "Missing discard warning.");
        panel.Apply(ViewCommand.Confirm, panel.ConfirmationId, startup, StartupGate.Ready, root);
        Check(session.State == CaptureState.Idle, "Confirmed discard failed.");
        // Let the player publish the manual release before selecting the next Start revision.
        Tick();
        Receive(Submit("start"));
        Check(session.StorageWarning == null && session.CaptureRef == session.SessionRef + "-C0003" &&
            File.ReadAllText(manifest) == original, "Restoring access lost the original recording or reservation.");
        Receive(Submit("cancel", new { confirmed = true }));
        Console.WriteLine("  Pending before Start, two live observers during Stop, failed publication, explicit retry, validated reuse, and Finish.");
    }

    private sealed class DelayedRelease : IDisposable
    {
        private bool delayed = true;
        /// <summary>Fails the first sampling detach so the fixture can exercise cleanup retry.</summary>
        public void Dispose()
        {
            if (!delayed) return;
            delayed = false;
            throw new IOException("Deferred detach.");
        }
    }

    /// <summary>Checks that only a retry targeting the closing capture can finish its deferred cleanup.</summary>
    private static void RetryCleanup(string root)
    {
        using var startup = new StartupSession(() => { }, attach: sampling => sampling.Own(new DelayedRelease()),
            reserve: new SessionAllocator(root).Reserve);
        var session = startup.Captures;
        var owner = Guid.NewGuid();
        session.StartControlled(owner, null, null, "Retry", null);
        var target = session.CaptureId!.Value;
        var panel = new CapturePanel();
        panel.Apply(ViewCommand.Panel, target, startup, StartupGate.Ready, root);
        Throws<AggregateException>(() => session.Cancel(owner, out _));
        panel.Apply(ViewCommand.Retry, Guid.NewGuid(), startup, StartupGate.Ready, root);
        Check(session.External && session.State == CaptureState.Closing, "Stale Retry released an external capture.");
        panel.Apply(ViewCommand.Retry, target, startup, StartupGate.Ready, root);
        Check(!session.External && session.State == CaptureState.Idle, "Panel Retry left external cleanup pending.");
    }

    /// <summary>Checks takeover during closing and after failed or successful publication while preserving the sealed recording.</summary>
    private static void SealedTakeover(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "PerformanceAnalyzer"));
        foreach (string stage in new[] { "closing", "failed", "published" })
        {
            var logs = new List<string>();
            using var session = new CaptureSession(new SessionClock(), sampling =>
            {
                if (stage == "closing") sampling.Own(new DelayedRelease());
            }, reserve: new SessionAllocator(root).Reserve, warn: logs.Add) { Format = CaptureFormat.Uncompressed };
            var owner = Guid.NewGuid();
            session.StartControlled(owner, null, null, null, "Test");
            var target = session.CaptureId!.Value;
            var markers = session.History!.Markers;
            var writer = new CaptureWriter();
            if (stage == "failed") File.WriteAllText(Path.Combine(root, "PerformanceAnalyzer", "block"), "occupied");
            string? path = null;
            byte[]? manifest = null;
            if (stage == "closing")
            {
                Throws<AggregateException>(() => session.Stop(owner));
                Check(session.State == CaptureState.Closing, "Missed cleanup retry.");
            }
            else
            {
                session.Stop(owner);
                if (stage == "failed")
                    Throws<IOException>(() => writer.ExportAsync(session, target, Path.Combine(root, "PerformanceAnalyzer", "block"),
                        "Test", controller: owner).GetAwaiter().GetResult());
                else
                {
                    path = writer.ExportAsync(session, target, root, "Test", controller: owner).GetAwaiter().GetResult();
                    manifest = File.ReadAllBytes(Path.Combine(path, "manifest.json"));
                }
            }

            var before = session.State;
            Check(session.TakeManualControl(target) && session.Takeover?.State == before && logs.Count == 1 &&
                session.State == before && markers.Count == 0, "Transfer changed sealed evidence.");
            session.RetryCleanup();
            Check(session.State == CaptureState.Frozen && session.Frozen!.Markers.Count == 0 &&
                !session.Finish(target, owner), "Original controller released transferred data.");
            if (path != null)
                Check(session.Finish(target) && File.ReadAllBytes(Path.Combine(path, "manifest.json")).SequenceEqual(manifest!),
                    "Transfer rewrote published data.");
            else
                Check(!session.Finish(target) && session.Discard(target), "Transfer bypassed publication.");
            Check(session.Takeover == null, "Release retained takeover evidence.");
        }
    }

    /// <summary>Exercises the takeover confirmation and ownership gates across Armed, Tail, Frozen, and Writing.</summary>
    private static void Takeover(string root)
    {
        foreach (var state in new[] { CaptureState.Armed, CaptureState.Tail, CaptureState.Frozen, CaptureState.Writing })
        {
            long ticks = 0;
            var logs = new List<string>();
            using var startup = new StartupSession(() => { }, new SessionClock(() => ticks, 1000, DateTimeOffset.UtcNow),
                reserve: new SessionAllocator(root).Reserve, warn: logs.Add);
            var session = startup.Captures;
            var controller = Guid.NewGuid();
            session.StartControlled(controller, "Test", null, null, null);
            Guid id = session.CaptureId!.Value;
            var panel = new CapturePanel();
            void Click(ViewCommand action) => panel.Apply(action, action is ViewCommand.Confirm or ViewCommand.Dismiss
                ? panel.ConfirmationId : id, startup, StartupGate.Ready, root);
            Click(ViewCommand.Panel);
            Click(ViewCommand.Overlay);
            Click(ViewCommand.Cancel);
            Check(session.IsSampling && panel.Views.OverlayVisible && panel.Confirmation == ViewCommand.None,
                "Inspection or mutation gate failed.");
            if (state == CaptureState.Tail) session.History!.BeginTail(ticks);
            if (state is CaptureState.Frozen or CaptureState.Writing) session.Stop(controller);
            using var lease = state == CaptureState.Writing ? session.BeginExport(id, controller) : null;
            panel.RequestDiscard(session);
            Click(ViewCommand.Discard);
            Check(panel.Confirmation == ViewCommand.None && session.External, "Offered Discard to an external owner.");
            var markers = session.History?.Markers ?? session.Frozen!.Markers;
            int before = markers.Count;
            Click(ViewCommand.Takeover);
            Click(ViewCommand.Dismiss);
            Check(session.External && markers.Count == before && logs.Count == 0, "Cancel transferred control.");
            Click(ViewCommand.Takeover);
            Click(ViewCommand.Confirm);
            Check(!session.External && session.CaptureId == id && session.State == state &&
                session.Takeover?.Previous == controller && logs.Count == 1 && logs[0].Contains(session.CaptureRef!) &&
                markers.Count == before + (session.IsSampling ? 1 : 0) && !session.TakeManualControl(id) &&
                !session.Stop(controller), "Takeover lost state or changed sealed data.");
            if (state == CaptureState.Writing) Check(!session.Discard(id), "Takeover displaced a writer.");
            if (state == CaptureState.Tail)
            {
                ticks = 2001;
                session.PollTail();
                Check(session.Frozen?.CutoffTicks == 2000, "Takeover extended the tail.");
            }
        }
    }
}
