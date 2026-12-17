// Sounding · Controlled phase tests
//
// Purpose
//   Detect mutations that target a stale phase or replay a boundary twice.
// Responsibilities
//   Drive the request slot, verify published ancestry and owner checks, and exhaust stack limits.

using System.Text.Json;
using Sounding;
using static WriterFixture;

internal sealed class PhaseControlFixture : IDisposable
{
    private static readonly DateTimeOffset Epoch = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
    private readonly Guid owner = Guid.NewGuid(), observer = Guid.NewGuid();
    private readonly string root, folder;
    private readonly StartupSession startup;
    private readonly ExternalControl control;
    private readonly List<Phase> active = [];
    private double now, started;
    private int phases, marks;
    private Guid capture;

    private sealed record Phase(string Id, string? Parent, int Depth, string Label, string Category,
        string Marker, double Start);

    /// <summary>Couples an isolated installation to a controlled recorder clock and command processor.</summary>
    private PhaseControlFixture(string root)
    {
        this.root = root;
        folder = Path.Combine(root, "Sounding", "Control");
        var clock = new SessionClock(() => (long)(now * 1000), 1000, Epoch);
        startup = new StartupSession(() => { }, clock, reserve: new SessionAllocator(root).Reserve);
        control = new ExternalControl(root, new ControlSettings(true, []), "0.9.0", "game", "engine",
            _ => { }, message => throw new InvalidDataException(message), clock: () => Epoch.AddSeconds(now));
    }

    /// <summary>Exercises phase requests, replay, limits, cutoff, and manual takeover in one fixture.</summary>
    internal static void Run()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("  Phase control checks require Windows file operations.");
            return;
        }
        string root = Scratch();
        try
        {
            using var fixture = new PhaseControlFixture(root);
            fixture.Tick();
            fixture.Targeting();
            fixture.DepthLimit();
            fixture.CapacityLimit();
            fixture.Tail();
            fixture.Takeover();
            Console.WriteLine("PASS phase targeting, replay, depth, publication, and ownership");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Releases control files and the startup session.</summary>
    public void Dispose()
    {
        control.Dispose();
        startup.Dispose();
    }

    /// <summary>Advances simulated seconds and processes cutoff before command completion.</summary>
    private void Tick(double seconds = .125)
    {
        now += seconds;
        startup.Captures.PollTail();
        control.Tick(startup.Captures, now);
        control.Complete(now);
    }

    private JsonElement Snapshot => JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllBytes(Path.Combine(folder, "session.json")));

    /// <summary>Reads the revision used to pin a mutation to the observed state.</summary>
    private static long Revision(JsonElement state) => state.GetProperty("state_revision").GetInt64();
    /// <summary>Reads the next request sequence from the published snapshot.</summary>
    private static long Next(JsonElement state) => state.GetProperty("next_sequence").GetInt64();

    /// <summary>Submits one request and checks admission, result, revision, and optional identical replay.</summary>
    private JsonElement Exchange(string command, object? parameters = null, string? reason = null,
        Guid? controller = null, Guid? target = null, long? revision = null, bool retry = false,
        bool changesState = false, Action? afterAdmission = null)
    {
        var before = Snapshot;
        var id = Guid.NewGuid();
        var request = JsonSerializer.SerializeToUtf8Bytes(new
        {
            file_type = "sounding.external_control.request", schema_version = "1.0", command,
            request_guid = id, session_guid = before.GetProperty("session_guid").GetGuid(),
            controller_guid = controller ?? owner, sequence = Next(before),
            capture_guid = command is "start" or "status" ? (Guid?)null : target ?? capture,
            expected_state_revision = command == "status" ? (long?)null : revision ?? Revision(before),
            created_at = Epoch.AddSeconds(now), expires_at = Epoch.AddSeconds(now + 10),
            parameters = parameters ?? new { }
        });
        string slot = Path.Combine(folder, "request.json");
        string path = Path.Combine(folder, "Responses", id + ".json");
        byte[] Send()
        {
            File.WriteAllBytes(slot + ".tmp", request);
            File.Move(slot + ".tmp", slot);
            for (int i = 0; i < 32 && !File.Exists(path); i++)
            {
                Tick();
                if (afterAdmission == null || File.Exists(slot)) continue;
                Check(Snapshot.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == id,
                    "Missing pending phase command.");
                afterAdmission();
                afterAdmission = null;
            }
            Check(File.Exists(path) && !File.Exists(slot), "No reply for " + command);
            var response = File.ReadAllBytes(path);
            File.Delete(path);
            return response;
        }

        var bytes = Send();
        var reply = JsonSerializer.Deserialize<JsonElement>(bytes);
        var after = Snapshot;
        Check(reply.GetProperty("request_guid").GetGuid() == id &&
            reply.GetProperty("outcome").GetString() == (reason == null ? "succeeded" : "rejected") &&
            reply.GetProperty("reason_code").GetString() == reason &&
            Revision(reply) == Revision(after) && Revision(after) == Revision(before) + (changesState ? 1 : 0) &&
            Next(after) == Next(before) + 1, reply.ToString());
        if (reason != null || !changesState)
            Check(JsonElement.DeepEquals(before.GetProperty("active_phases"), after.GetProperty("active_phases")),
                "Unexpected phase change after " + (reason ?? command));
        var result = reply.GetProperty("result");
        if (reason == "state_revision_mismatch")
            Check(result.GetProperty("expected_state_revision").GetInt64() == (revision ?? Revision(before)),
                "Revision rejection lost the selected revision.");
        if (command == "mark" && reason == null)
            Check(result.GetProperty("marker_ref").GetString() == $"M{++marks:D4}" &&
                result.GetProperty("capture_guid").GetGuid() == capture &&
                result.GetProperty("elapsed_seconds").GetDouble() == now - started, result.ToString());
        if (retry)
        {
            // Lose the acknowledgement, pass the original deadline, and resend the unchanged request.
            Tick(11);
            Check(bytes.SequenceEqual(Send()) && JsonElement.DeepEquals(after, Snapshot),
                "The exact retry changed the result or published state.");
        }
        return result;
    }

    /// <summary>Starts the requested recording mode and tracks the returned capture identity.</summary>
    private void Arm(string mode)
    {
        var result = Exchange("start", new { mode }, changesState: true);
        capture = result.GetProperty("capture_guid").GetGuid();
        started = now;
        phases = marks = 0;
        CheckStack(Snapshot);
    }

    /// <summary>Checks the published phase identity against the expected boundary.</summary>
    private static void Identity(JsonElement row, Phase phase) =>
        Check(row.GetProperty("phase_id").GetString() == phase.Id &&
            row.GetProperty("parent_phase_id").GetString() == phase.Parent &&
            row.GetProperty("depth").GetInt32() == phase.Depth &&
            row.GetProperty("label").GetString() == phase.Label, row.ToString());

    /// <summary>Compares the published active stack with the fixture's expected ancestry.</summary>
    private void CheckStack(JsonElement state)
    {
        var rows = state.GetProperty("active_phases");
        Check(rows.GetArrayLength() == active.Count, "Wrong number of active phases.");
        for (int i = 0; i < active.Count; i++)
        {
            Identity(rows[i], active[i]);
            Check(rows[i].GetProperty("start_elapsed_seconds").GetDouble() == active[i].Start &&
                rows[i].GetProperty("category").GetString() == active[i].Category &&
                rows[i].GetProperty("start_marker_ref").GetString() == active[i].Marker &&
                rows[i].GetProperty("start_segment").GetInt64() == 1,
                "Phase start changed for " + active[i].Id);
        }
    }

    /// <summary>Verifies the returned boundary and the updated stack after an accepted Mark.</summary>
    private void Boundary(JsonElement result, Phase phase, string action, string note)
    {
        Identity(result, phase);
        Check(result.GetProperty("phase_action").GetString() == action &&
            result.GetProperty("category").GetString() == phase.Category &&
            result.GetProperty("note").GetString() == note, result.ToString());
        CheckStack(Snapshot);
    }

    /// <summary>Opens a named child and records the identity expected on later calls.</summary>
    private void Begin(string label, string? category = null, string note = "", bool retry = false)
    {
        object parameters = category == null && note.Length == 0 ? new { begin = true, label }
            : new { begin = true, label, category = category ?? "General", note };
        var result = Exchange("mark", parameters, retry: retry, changesState: true);
        var phase = new Phase($"P{++phases:D4}", active.LastOrDefault()?.Id, active.Count + 1,
            label, category ?? "General", $"M{marks:D4}", result.GetProperty("elapsed_seconds").GetDouble());
        active.Add(phase);
        Boundary(result, phase, "begin", note);
    }

    /// <summary>Closes the expected innermost ID with optional label confirmation and replay.</summary>
    private void End(bool byLabel = false, string note = "", bool retry = false)
    {
        var phase = active[^1];
        object parameters = byLabel ? new { end = true, phase_id = phase.Id, label = phase.Label, note }
            : note.Length == 0 ? new { end = true, phase_id = phase.Id } : new { end = true, phase_id = phase.Id, note };
        var result = Exchange("mark", parameters, retry: retry, changesState: true);
        active.RemoveAt(active.Count - 1);
        Boundary(result, phase, "end", note);
    }

    /// <summary>Exercises stale and mismatched targets, including repeated labels.</summary>
    private void Targeting()
    {
        Arm("continuous");
        Exchange("mark", new { end = true, phase_id = "P0001" }, "no_active_phase");
        Begin("海, test", "UI", "opening", retry: true);
        foreach (object parameters in new object[]
        {
            new { begin = true }, new { begin = true, label = " " }, new { begin = true, label = new string('a', 97) },
            new { begin = true, label = "x", category = new string('a', 33) },
            new { begin = true, label = "x", note = new string('a', 257) },
            new { begin = true, end = true, label = "x" }, new { begin = false, label = "x" },
            new { end = false }, new { end = true }, new { end = true, label = "海, test" },
            new { phase_id = "P0001" }, new { begin = true, label = "x", phase_id = "P0001" },
            new { end = true, phase_id = "P1" }, new { end = true, phase_id = "P0001", category = "UI" },
            new { end = true, phase_id = "P0001", note = new string('a', 257) }
        }) Exchange("mark", parameters, "invalid_parameters");

        Begin("海, test");
        var delayed = new { end = true, phase_id = "P0002", label = "海, test" };
        long revision = Revision(Snapshot);
        Exchange("mark", new { begin = true, label = "child" }, "controller_mismatch", controller: observer);
        Exchange("mark", delayed, "controller_mismatch", controller: observer);
        Exchange("mark", delayed, "capture_mismatch", target: Guid.NewGuid());
        Exchange("mark", new { end = true, phase_id = "P0001" }, "phase_mismatch");
        CheckStack(Exchange("status", controller: observer));
        End(retry: true);
        Begin("海, test");
        Exchange("mark", delayed, "state_revision_mismatch", revision: revision);
        Exchange("mark", delayed, "phase_mismatch");
        Begin("child");
        Exchange("mark", new { end = true, phase_id = "P0004", label = "海, test" }, "phase_mismatch");
        End(note: "closing by ID");
        End(byLabel: true);
        End(byLabel: true, note: "closing");
    }

    /// <summary>Requires rejection beyond the nesting limit without losing the current stack.</summary>
    private void DepthLimit()
    {
        for (int i = 0; i < 8; i++) Begin("layer");
        Exchange("mark", new { begin = true, label = "layer" }, "phase_depth_limit");
        Exchange("mark");
        var status = Exchange("status", controller: observer);
        CheckStack(status);
        var limits = status.GetProperty("capabilities");
        Check(limits.GetProperty("phase_capacity").GetInt32() == 256 &&
            limits.GetProperty("phase_depth_limit").GetInt32() == 8, "Incorrect phase limits advertised.");
        End();
        Begin("replacement");
        Exchange("cancel", new { confirmed = true }, changesState: true);
        active.Clear();
        CheckStack(Snapshot);
    }

    /// <summary>Exercises the record limit and verifies previously accepted phase evidence.</summary>
    private void CapacityLimit()
    {
        Arm("continuous");
        // Populate completed records through the game-thread command path. Only the
        // last eight levels and the capacity refusals need a file exchange.
        var session = startup.Captures;
        for (int i = 0; i < 248; i++)
        {
            Check(session.MarkPhase(owner, capture, PhaseAction.Begin, null, "setup", null, null,
                out var entry, out _, Epoch, Epoch) == null &&
                session.MarkPhase(owner, capture, PhaseAction.End, entry.Id, null, null, null,
                    out _, out _, Epoch, Epoch) == null, "Capacity setup failed.");
        }
        phases = 248;
        marks = 496;
        Tick();
        for (int i = 0; i < 8; i++) Begin("layer");
        Exchange("mark", new { begin = true, label = "excess" }, "phase_capacity_reached", retry: true);
        Exchange("mark");
        End();
        Exchange("mark", new { begin = true, label = "excess" }, "phase_capacity_reached");
        Exchange("mark");
        Exchange("cancel", new { confirmed = true }, changesState: true);
        active.Clear();
        CheckStack(Snapshot);
    }

    /// <summary>Checks phase commands at the protected tail boundary.</summary>
    private void Tail()
    {
        Arm("freeze-on-hitch");
        Begin("outer");
        Exchange("freeze", changesState: true);
        CheckStack(Snapshot);
        Begin("tail");
        End();
        Tick(2);
        active.Clear();
        CheckStack(Snapshot);
        Check(Snapshot.GetProperty("recorder_state").GetString() == "frozen", "Tail did not expire.");
        Exchange("mark", new { begin = true, label = "late" }, "invalid_recorder_state");
        Exchange("mark", new { end = true, phase_id = "P0001" }, "invalid_recorder_state");
        Exchange("discard", new { confirmed = true }, changesState: true);
    }

    /// <summary>Checks which controller can change phases after manual takeover.</summary>
    private void Takeover()
    {
        Arm("continuous");
        Begin("outer");
        Begin("inner");
        Tick(600);
        CheckStack(Exchange("status", controller: observer));
        var end = new { end = true, phase_id = "P0002" };
        Exchange("mark", end, "state_revision_mismatch", changesState: true, afterAdmission: () =>
        {
            var panel = new CapturePanel();
            panel.Apply(ViewCommand.Panel, capture, startup, StartupGate.Ready, root);
            panel.Apply(ViewCommand.Takeover, capture, startup, StartupGate.Ready, root);
            panel.Apply(ViewCommand.Confirm, panel.ConfirmationId, startup, StartupGate.Ready, root);
        });
        Exchange("mark", end, "manual_control_active");
        var status = Exchange("status", controller: observer);
        CheckStack(status);
        Check(status.GetProperty("owner").GetString() == "manual" &&
            status.GetProperty("capture_guid").GetGuid() == capture &&
            status.GetProperty("recorder_state").GetString() == "armed", "Takeover lost the active capture.");
    }
}
