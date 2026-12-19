// Sounding · External Control lifecycle fixture
//
// Purpose
//   Exercise control ownership, handshake publication and recovery, and recorder release without the game.
// Responsibilities
//   Check disabled filesystem work, exact paths and atomic updates, per-installation contention,
//   plugin teardown and fresh identities, and ownership through Tail and Closing.
//   Fail if a contender changes the owner's snapshot, teardown removes a foreign handshake,
//   or a recorder command crosses the capture's ownership or release boundary.
// Design references
//   Sections 03, 04, 07, 08, 55, 62, 63, and 122 of the development specification.

using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sounding;
using static WriterFixture;

internal static class ControlFixture
{
    private const string On = "--sounding-external-control";
    private const string Off = "--sounding-no-external-control";
    private const string Relative = "Sounding/Control/session.json";
    private static readonly ControlSettings Enabled = new(false, [On]);

    /// <summary>Runs the lifecycle cases in separate temporary BepInEx installations.</summary>
    internal static void Run()
    {
        string root = Scratch();
        string Install(string name) => Directory.CreateDirectory(Path.Combine(root, name, "BepInEx")).FullName;
        try
        {
            Configuration(Install("Steam MiXeD Case"));
            Transitions(Install("transitions"));
            Recovery(Install("recovery"));
            Protection(Install("protected"));
            Concurrent(Install("concurrent"), Install("other"));
            PluginLifecycle(Install("startup"));
            ReleaseBoundaries(Install("release"));
            Console.WriteLine("PASS control configuration, paths, publication, recovery, contention, and teardown");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Creates a controller with fixed version strings, captured diagnostics, and an enabled default.</summary>
    private static ExternalControl Create(string root, List<string> logs, ControlSettings? settings = null) =>
        new(root, settings ?? Enabled, "0.9.0", "0.9.3", "6000.0", logs.Add, logs.Add);

    /// <summary>Resolves the test handshake using the production path rules.</summary>
    private static string PathOf(string root) => ControlDirectory.Resolve(root, Relative);

    /// <summary>Reads one published snapshot generation without blocking replacement.</summary>
    private static JsonElement Read(string root)
    {
        using var file = File.Open(PathOf(root), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var doc = JsonDocument.Parse(file);
        return doc.RootElement.Clone();
    }

    /// <summary>Drives one tick and joins its worker so assertions can inspect the result immediately.</summary>
    private static void Publish(ExternalControl control, CaptureSession session, double now = 0)
    {
        control.Tick(session, now);
        control.Complete(now);
    }

    /// <summary>Checks flag precedence, exact path handling, and zero recurring control work across 10,000 disabled ticks.</summary>
    private static void Configuration(string root)
    {
        foreach (bool saved in new[] { false, true })
        foreach (string[] args in new string[][] { [], [On], [Off], [On, Off], [Off, On], ["-s", "--SOUNDING-EXTERNAL-CONTROL"] })
        {
            var setting = new ControlSettings(saved, args);
            Check(setting.Saved == saved && setting.Enabled == (!args.Contains(Off) && (args.Contains(On) || saved)) &&
                (setting.Override == "conflict") == (args.Contains(On) && args.Contains(Off)), "Override precedence failed.");
        }
        Check(PathOf(root) == Path.Combine(root, "Sounding", "Control", "session.json"), "Changed path case or spaces.");
        foreach (string relative in new[] { "../other", "/root", "D:/root", "Sounding//Control", @"a\b", "x/../y", "x/.", "x./a" })
            Throws<InvalidDataException>(() => ControlDirectory.Resolve(root, relative));
        Throws<InvalidDataException>(() => ControlDirectory.Resolve("relative", Relative));
        Throws<InvalidDataException>(() => ControlDirectory.Resolve(root, new string('a', 240)));
        using var session = new CaptureSession(new SessionClock(), reserve: new SessionAllocator(root).Reserve);
        var logs = new List<string>();
        using var disabled = Create(root, logs, new ControlSettings(true, [Off]));
        for (int i = 0; i < 10000; i++) disabled.Tick(session, i);
        Check(disabled.Polls == 0 && disabled.Attempts == 0 && logs.Count == 0 && !Directory.EnumerateFileSystemEntries(root).Any(),
            "Disabled control touched storage.");
        session.StartCapture();
        Check(session.CaptureRef == "S0001-C0001" && !Directory.Exists(Path.GetDirectoryName(PathOf(root))),
            "Disabled control affected manual numbering.");
        string wrong = Directory.CreateDirectory(Path.Combine(root, "Sounding", "control")).FullName;
        using var conflict = Create(root, logs);
        Publish(conflict, session);
        Check(conflict.Notice!.Contains("casing") && !Directory.EnumerateFileSystemEntries(wrong).Any(),
            "Case conflict silently renamed or reused a directory.");
        using var missing = Create(Path.Combine(root, "missing"), logs);
        Publish(missing, session);
        Check(missing.Notice!.Contains("access") && session.IsSampling, "Missing installation reported as contention.");
        Console.WriteLine("  10,000 disabled frames, zero control attempts, and normal manual numbering.");
    }

    /// <summary>Checks initial readiness without allocation, atomic replacement across recorder transitions, and owned teardown.</summary>
    private static void Transitions(string root)
    {
        var logs = new List<string>();
        using var session = new CaptureSession(new SessionClock(), reserve: new SessionAllocator(root).Reserve);
        using var owner = Create(root, logs);
        Publish(owner, session);
        var idle = Read(root);
        Check(idle.GetProperty("file_type").GetString() == "sounding.external_control.session" &&
            idle.GetProperty("schema_version").GetString() == "1.0" &&
            idle.GetProperty("sounding_version").GetString() == ProductVersion.Value &&
            idle.GetProperty("session_guid").GetGuid() == session.Id && idle.GetProperty("ready").GetBoolean() &&
            idle.GetProperty("can_arm").GetBoolean() && idle.GetProperty("next_sequence").GetInt64() == 1 &&
            idle.GetProperty("state_revision").GetInt64() == 1 && idle.GetProperty("recorder_state").GetString() == "idle" &&
            idle.GetProperty("capabilities").GetProperty("commands").EnumerateArray()
                .Select(command => command.GetString()).SequenceEqual(["start", "mark", "freeze", "stop", "finish", "cancel",
                    "discard", "export", "status", "capabilities", "recover"]) &&
            idle.GetProperty("external_control_enabled").GetBoolean() && !idle.GetProperty("saved_enabled").GetBoolean() &&
            idle.GetProperty("launch_override").GetString() == "enable" &&
            !File.Exists(Path.Combine(root, "Sounding", "state.json")), "Initial snapshot claimed readiness or allocated.");
        foreach (string key in new[] { "session_ref", "session_name", "capture_guid", "capture_ref", "capture_name",
            "controller_guid", "owner", "last_completion", "pending_operation" })
            Check(idle.GetProperty(key).ValueKind == JsonValueKind.Null, "Unexpected initial " + key);
        for (int i = 0; i < 10000; i++) owner.Tick(session, 0);
        owner.Complete(0);
        Check(owner.Attempts == 1, "Repeated an idle publication.");

        using (var before = File.Open(PathOf(root), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            session.StartCapture();
            Publish(owner, session);
            using var prior = JsonDocument.Parse(before);
            var active = Read(root);
            Check(prior.RootElement.GetProperty("capture_guid").ValueKind == JsonValueKind.Null &&
                active.GetProperty("capture_guid").GetGuid() == session.CaptureId &&
                active.GetProperty("capture_ref").GetString() == "S0001-C0001" &&
                active.GetProperty("owner").GetString() == "manual" && active.GetProperty("recording").GetBoolean(),
                "Replacement exposed a partial snapshot.");
        }
        session.Freeze();
        Publish(owner, session);
        Check(Read(root).GetProperty("recorder_state").GetString() == "tail", "Missing Tail.");
        session.Stop();
        Publish(owner, session);
        Check(Read(root).GetProperty("recorder_state").GetString() == "frozen", "Missing Frozen.");
        session.Discard(session.CaptureId!.Value);
        Publish(owner, session);
        var released = Read(root);
        Check(released.GetProperty("session_ref").GetString() == "S0001" &&
            released.GetProperty("capture_ref").ValueKind == JsonValueKind.Null &&
            released.GetProperty("state_revision").GetInt64() == 5 && owner.Attempts == 5, "Release lost progress.");
        owner.Dispose();
        Check(!File.Exists(PathOf(root)), "Orderly shutdown retained an owned file.");
    }

    /// <summary>Checks five-second retry boundaries, warning deduplication, and recovery with the latest Frozen state.</summary>
    private static void Recovery(string root)
    {
        var logs = new List<string>();
        using var session = new CaptureSession(new SessionClock(), reserve: new SessionAllocator(root).Reserve);
        using var owner = Create(root, logs);
        Publish(owner, session);
        using (File.Open(PathOf(root), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            session.StartCapture();
            Publish(owner, session, 1);
            Check(owner.Notice!.Contains("Retrying") && session.IsSampling, "Transient failure stopped recording.");
            session.Freeze();
            Publish(owner, session, 5.999);
            Check(owner.Attempts == 2, "Retried too soon.");
            Publish(owner, session, 6);
            Check(owner.Attempts == 3 && logs.Count == 2, "Retry interval or warning suppression failed.");
            session.Stop();
        }
        Publish(owner, session, 10.999);
        Check(owner.Attempts == 3, "A transition bypassed the retry interval.");
        Publish(owner, session, 11);
        var result = Read(root);
        Check(result.GetProperty("session_guid").GetGuid() == session.Id &&
            result.GetProperty("capture_guid").GetGuid() == session.CaptureId &&
            result.GetProperty("recorder_state").GetString() == "frozen" && owner.Notice == null &&
            logs.Count == 3 && logs.Last().Contains("2 failed"), "Recovery replayed a stale snapshot.");
        Publish(owner, session, 30);
        Check(owner.Attempts == 4, "Recovery did not stop.");
        Console.WriteLine("  Two publication failures, five-second retries, one warning, and recovery with the current Frozen identity.");
    }

    /// <summary>Exercises protected handshake examples and replacement of a valid stale snapshot regardless of age.</summary>
    private static void Protection(string root)
    {
        var logs = new List<string>();
        using var session = new CaptureSession(new SessionClock(), reserve: new SessionAllocator(root).Reserve);
        using var initial = Create(root, logs);
        Publish(initial, session);
        string path = PathOf(root);
        string json = File.ReadAllText(path);
        initial.Dispose();
        Check(ControlSnapshot.CanReplace(Encoding.UTF8.GetBytes(json)), "Own snapshot unrecognized.");
        string folder = Path.GetDirectoryName(path)!;
        string request = Path.Combine(folder, "request.json");
        File.WriteAllText(request, "preserve");
        session.StartCapture();
        var armed = JsonNode.Parse(new ControlSnapshot(session, 2).Encode(Enabled, "0.9.0", "game", "engine"))!;
        armed["owner"] = "external";
        armed["controller_guid"] = Guid.NewGuid();
        Check(ControlSnapshot.CanReplace(JsonSerializer.SerializeToUtf8Bytes(armed)), "Valid external owner rejected.");
        armed["controller_guid"] = null;
        var incomplete = JsonNode.Parse(json)!;
        incomplete["pending_operation"] = new JsonObject();
        foreach (string invalid in new[] { armed.ToJsonString(), incomplete.ToJsonString(),
            "broken", "{}", json.Replace("sounding.external_control.session", "other"),
            json.Replace("\"1.0\"", "\"2.0\""), json.Replace("\"1.0\"", "\"1.10\""),
            json.Replace(session.Id.ToString(), "invalid"), json.Replace("next_sequence", "missing"),
            json.Replace("recording", "incomplete"), json.Replace("commands\"", "missing\"") })
        {
            File.WriteAllText(path, invalid);
            using var blocked = Create(root, logs);
            Publish(blocked, session);
            Publish(blocked, session, 100);
            blocked.Dispose();
            Check(blocked.Notice != null && blocked.Attempts == 1 && File.ReadAllText(path) == invalid &&
                File.ReadAllText(request) == "preserve" && session.IsSampling,
                "Protected file replaced or retired.");
        }
        foreach (int age in new[] { 0, 180 })
        {
            File.WriteAllText(path, json);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-age));
            using var fresh = new CaptureSession(new SessionClock());
            using var owner = Create(root, logs);
            Publish(owner, fresh);
            Check(Read(root).GetProperty("session_guid").GetGuid() == fresh.Id, "Stale handshake retained.");
            File.WriteAllText(path, json);
            owner.Dispose();
            Check(File.ReadAllText(path) == json && File.ReadAllText(request) == "preserve" &&
                Directory.GetFiles(folder).Length == 3, "Retired a different handshake or touched unrelated files.");
        }
        Check(session.IsSampling, "Protection interrupted manual recording.");
    }

    /// <summary>Checks ownership across processes, separate manual reservations, and restart after an unclean owner exit.</summary>
    private static void Concurrent(string root, string other)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardInput = true };
        info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        info.ArgumentList.Add("--test-control-owner");
        info.ArgumentList.Add(root);
        using var child = Process.Start(info)!;
        var logs = new List<string>();
        using var contender = Create(root, logs);
        using var session = new CaptureSession(new SessionClock(), reserve: new SessionAllocator(root).Reserve);
        try
        {
            var line = child.StandardOutput.ReadLineAsync();
            Check(line.Wait(15000) && line.Result == "published", "Child failed to acquire the first lock.");
            var original = File.ReadAllBytes(PathOf(root));
            Publish(contender, session);
            session.StartCapture();
            Check(File.ReadAllBytes(PathOf(root)).SequenceEqual(original), "Contender changed the owner's snapshot.");
            Check(session.CaptureRef == "S0002-C0001", $"Expected the second manual reservation, got {session.CaptureRef}.");
            Check(contender.Notice?.Contains("Another", StringComparison.Ordinal) == true,
                $"Expected a contention notice with the owner's snapshot unchanged and {session.CaptureRef} preserved, got {contender.Notice ?? "no notice"}.");
            using var independent = Create(other, logs);
            Publish(independent, session);
            Check(File.Exists(PathOf(other)), "Independent installation lost ownership.");
            using (var third = Create(root, logs)) Publish(third, session);
            Check(File.ReadAllBytes(PathOf(root)).SequenceEqual(original), "Nonowner interfered with owner.");
            child.StandardInput.WriteLine("exit");
            Check(child.WaitForExit(15000) && child.ExitCode == 73, "Child did not exit without cleanup.");
            Publish(contender, session, 60);
            Check(contender.Attempts == 1 && File.ReadAllBytes(PathOf(root)).SequenceEqual(original),
                "Contender took over after owner exit.");
            using var next = Create(root, logs);
            Publish(next, session);
            Check(Read(root).GetProperty("session_guid").GetGuid() == session.Id, "Stale handoff failed.");
        }
        finally
        {
            if (!child.HasExited) { child.Kill(); child.WaitForExit(); }
        }
        Console.WriteLine("  Two processes, one owner, distinct manual reservations, no automatic takeover, and safe stale replacement.");
    }

    /// <summary>Runs the rig's second-process check for a manual reservation without changing the live owner's handshake.</summary>
    internal static int Contend(string root)
    {
        var logs = new List<string>();
        var original = File.ReadAllBytes(PathOf(root));
        if (!ControlSnapshot.CanReplace(original)) return 2;
        using var session = new CaptureSession(new SessionClock(), reserve: new SessionAllocator(root).Reserve);
        using var contender = Create(root, logs);
        Publish(contender, session);
        if (contender.Notice?.Contains("Another") != true)
        {
            Console.Error.WriteLine(string.Join(" ", logs));
            return 1;
        }
        session.StartCapture();
        Publish(contender, session, 60);
        contender.Dispose();
        if (session.IsTemporary || !session.IsSampling || contender.Attempts != 1 ||
            !File.ReadAllBytes(PathOf(root)).SequenceEqual(original)) return 1;
        Console.WriteLine($"PASS second process manual {session.CaptureRef}, one attempt, and unchanged owner snapshot.");
        return 0;
    }

    /// <summary>Holds the installation lock until signaled, then exits without retiring the handshake.</summary>
    internal static int Child(string root)
    {
        var session = new CaptureSession(new SessionClock(), reserve: new SessionAllocator(root).Reserve);
        session.StartCapture();
        var owner = Create(root, []);
        Publish(owner, session);
        Console.WriteLine("published");
        Console.ReadLine();
        Environment.Exit(73);
        return 1;
    }

    /// <summary>Checks fresh session GUIDs across unfocused re-enable and retirement through all three teardown callbacks.</summary>
    private static void PluginLifecycle(string root)
    {
        var plugin = new Plugin(_ => null);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        Action Message(string key) => typeof(Plugin).GetMethod(key, flags)!.CreateDelegate<Action>(plugin);
        var previous = Sounding.AppDomain.CurrentDomain.KeelType;
        var focused = UnityEngine.Application.Focused;
        BepInEx.Paths.BepInExRootPath = root;
        Sounding.AppDomain.CurrentDomain.KeelType = typeof(ControlFixture);
        plugin.Config.Bind("ExternalControl", "Enabled", true, "test").Value = true;
        UnityEngine.Application.Focused = false;
        Guid? last = null;
        try
        {
            foreach (var close in new[] { "OnDisable", "OnApplicationQuit", "OnDestroy" })
            {
                Message("OnEnable")();
                Message("LateUpdate")();
                var startup = (StartupSession)typeof(Plugin).GetField("session", flags)!.GetValue(plugin)!;
                var expected = last.HasValue ? CaptureFormat.Uncompressed : CaptureFormat.Compressed;
                Check(startup.Captures.ReadFormat!() == expected, "Storage format default or persistence changed.");
                plugin.Config.Bind("Storage", "CaptureFormat", CaptureFormat.Compressed, "test").Value = CaptureFormat.Uncompressed;
                Check(startup.Captures.ReadFormat() == CaptureFormat.Uncompressed, "Updated storage preference was ignored.");
                var control = (ExternalControl)typeof(Plugin).GetField("control", flags)!.GetValue(plugin)!;
                control.Complete(0);
                var current = Read(root).GetProperty("session_guid").GetGuid();
                Check(current != last && !File.Exists(Path.Combine(root, "Sounding", "state.json")), "Re-enable reused identity.");
                last = current;
                Message(close)();
                Check(!File.Exists(PathOf(root)), "Plugin teardown leaked the handshake.");
            }
        }
        finally
        {
            Message("OnDisable")();
            UnityEngine.Application.Focused = focused;
            BepInEx.Paths.BepInExRootPath = "";
            Sounding.AppDomain.CurrentDomain.KeelType = previous;
        }
    }

    private sealed class Detach : IDisposable
    {
        internal bool Fail;
        internal int Calls;
        /// <summary>Counts provider detach attempts and simulates a failed detach when requested.</summary>
        public void Dispose()
        {
            Calls++;
            if (Fail) throw new IOException("Fixture provider is still registered.");
        }
    }

    /// <summary>Checks controller ownership at the exact Tail cutoff and command refusal while failed detachment keeps the capture Closing.</summary>
    private static void ReleaseBoundaries(string root)
    {
        foreach (int offset in new[] { -1, 0, 1, 5000 })
        {
            long ticks = 100;
            var clock = new SessionClock(() => ticks, 1000, DateTimeOffset.UtcNow);
            var owner = Guid.NewGuid();
            var detach = new Detach();
            using var session = new CaptureSession(clock, handle => handle.Own(detach),
                reserve: new SessionAllocator(root).Reserve);
            session.StartControlled(owner, "Rig", "Session", "Release", "Scenario");
            Guid capture = session.CaptureId!.Value;
            Check(!session.Cancel() && !session.Freeze() && !session.Cancel(Guid.NewGuid(), out _) &&
                !session.Freeze(Guid.NewGuid()), "Unowned action reached the recorder.");
            Check(session.Freeze(owner), "Freeze did not enter Tail.");
            var deadline = session.History!.TailEndTicks!.Value;
            ticks = deadline + offset;
            Check(session.Cancel(owner, out var elapsed) == (offset < 0) && detach.Calls == 1,
                "Cancel used the heartbeat instead of the applied cutoff.");
            if (offset < 0)
                Check(session.State == CaptureState.Idle && elapsed == 1.999 && !session.External &&
                    session.CaptureId == null && session.CaptureName == null && session.Scenario == null &&
                    session.SessionName == "Session", "Cancel lost session identity or retained capture data.");
            else
                Check(session.Frozen?.CutoffTicks == deadline && session.State == CaptureState.Frozen &&
                    session.Controller == owner && !session.Discard(capture) && !session.Discard(capture, Guid.NewGuid()) &&
                    session.Discard(capture, owner), "An elapsed tail was discarded or changed owner.");
        }

        // A failed detachment drops the abandoned history but keeps the target until cleanup.
        long now = 0;
        var provider = new Detach { Fail = true };
        var controller = Guid.NewGuid();
        using var closing = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UtcNow),
            h => h.Own(provider), reserve: new SessionAllocator(root).Reserve);
        closing.StartControlled(controller, null, "Session", "Unsaved", "Scenario");
        var target = closing.CaptureId;
        Throws<AggregateException>(() => closing.Cancel(controller, out _));
        Check(closing.State == CaptureState.Closing && closing.CaptureId == target && closing.External &&
            closing.History == null && closing.Frozen == null, "Failed cleanup announced release or retained buffers.");
        var commands = new RecorderCommands(root, new CaptureWriter(), () => DateTimeOffset.UtcNow);
        commands.Observe(closing);
        foreach (string command in new[] { "freeze", "cancel", "discard", "export" })
        {
            var date = DateTimeOffset.UtcNow;
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                file_type = "sounding.external_control.request", schema_version = "1.0", command,
                request_guid = Guid.NewGuid(), session_guid = closing.Id, controller_guid = controller,
                sequence = commands.Next, capture_guid = target, expected_state_revision = commands.Current.Revision,
                created_at = date, expires_at = date.AddSeconds(10),
                parameters = command is "cancel" or "discard" ? (object)new { confirmed = true } : new { }
            });
            var request = ControlRequest.Parse(bytes, date)!;
            var reply = commands.Admit(request, closing, false).Reply!;
            using var doc = JsonDocument.Parse(reply.Encode(Enabled, "0.9.0", "game", "engine", commands.Next, null, null));
            Check(doc.RootElement.GetProperty("outcome").GetString() == "busy" &&
                doc.RootElement.GetProperty("reason_code").GetString() == "finalization_in_progress",
                command + " bypassed Closing.");
        }
        provider.Fail = false;
        closing.RetryCleanup();
        Check(closing.State == CaptureState.Idle && closing.CaptureId == null && !closing.External &&
            provider.Calls == 2 && !Directory.Exists(Path.Combine(root, "PerformanceAnalyzer")),
            "A blocked operation ran after cleanup or created output.");
        Console.WriteLine("  Cancel before, at, and after cutoff without a heartbeat. Four commands refused during Closing.");
    }

    public const string Version = "0.9.0";
    public sealed record State(bool StartupComplete, bool ReportOpen);
    /// <summary>Supplies the fixture's Keel reflection stub with startup complete and the report closed.</summary>
    public static State GetUiState() => new(true, false);
}
