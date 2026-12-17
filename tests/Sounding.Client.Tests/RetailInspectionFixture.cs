// Sounding · Retail command inspection
//
// Purpose
//   Check the actual native CLI against a controlled Windows or Proton player.
// Responsibilities
//   Require a fresh test gate, drive one example recording, count requests,
//   withhold one acknowledgement, and verify recovery without another export.
// Design references
//   Sections 29, 30, 37, 38, 95, and 146.

using System.Diagnostics;
using System.Text.Json;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Client.Tests;

internal static class RetailInspectionFixture
{
    /// <summary>Exercises a dedicated test installation with the separate delayed export gate.</summary>
    /// <param name="steam">Native test Steam root.</param>
    /// <param name="runningGame">Native installation observed at launch.</param>
    /// <param name="cli">Absolute path to the isolated, native CLI under test.</param>
    /// <returns>Completion after the owning controller releases the verified recording.</returns>
    internal static async Task RunAsync(string steam, string runningGame, string cli)
    {
        var probe = Path.Combine(runningGame, "BepInEx", "Sounding", "probe");
        string gate = Path.Combine(probe, "gate105");
        Check(File.ReadAllText(gate) == "0" && Path.IsPathFullyQualified(cli), "Expected a fresh gated test rig.");
        string player = File.ReadAllText(Path.Combine(probe, "player-path"));
        var game = Installation.Discover(steam, runningGame, OperatingSystem.IsLinux() ? player : null);
        var observer = new ControlClient(game, Guid.NewGuid());
        var first = await observer.ReadSnapshotAsync();
        Check(first.State == "idle" && first.NextSequence == 1 && first.Enabled && first.Ready &&
            first.Data.GetProperty("sounding_version").GetString() == ControlClient.Version &&
            !Directory.Exists(game.ClientDirectory), "Expected a fresh matching test session.");

        // Include native process startup, Steam discovery, transport, serialization, and output in the elapsed time.
        async Task<JsonElement> Run(string name, string args, int expected = 0)
        {
            var timer = Stopwatch.StartNew();
            var options = new ProcessStartInfo(cli, args + " --json")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using var process = Process.Start(options)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(95));
            string text = await stdout;
            File.WriteAllText(Path.Combine(probe, name + ".json"), text);
            var report = JsonDocument.Parse(text).RootElement;
            Check(process.ExitCode == expected && report.GetProperty("exit_code").GetInt32() == expected,
                $"{name} returned {process.ExitCode} {report.GetProperty("reason_code")} {await stderr}");
            var result = report.GetProperty("result");
            string state = result.TryGetProperty("recorder", out var recorder)
                ? recorder.GetProperty("recorder_state").GetString()! : "unknown";
            long reads = result.TryGetProperty("snapshot_reads", out var count) ? count.GetInt64() : 0;
            int requests = result.TryGetProperty("requests", out var published) ? published.GetArrayLength() : 0;
            Console.WriteLine($"{name} exit {expected}, {state}, {timer.ElapsedMilliseconds} ms, {reads} wait reads, {requests} requests");
            return result;
        }

        var snapshot = await Run("snapshot", "status");
        Check(snapshot.GetProperty("recorder").GetProperty("source").GetString() == "session_snapshot" &&
            (await observer.ReadSnapshotAsync()).NextSequence == 1, "Snapshot consumed a sequence.");
        var live = await Run("live", "status --live --verbose");
        Check(live.GetProperty("availability").GetString() == "responsive", "Missing live evidence.");
        await Run("ready", "wait");
        await Run("startable", "wait --for startable");
        Check(!Directory.Exists(game.ClientDirectory), "Observer created a controller.");
        var owner = ControlClient.Open(game);

        async Task<Exchange> Send(string command, object? parameters = null, bool interrupt = false)
        {
            var target = await owner.ReadSnapshotAsync();
            Check(target.SessionId == first.SessionId && (command == "start" ? target.State == "idle" :
                target.ControllerId == owner.ControllerId), "Session or owner changed.");
            var response = await owner.SendAsync(target, command,
                parameters == null ? null : JsonSerializer.SerializeToElement(parameters),
                responseTimeout: interrupt ? TimeSpan.FromTicks(1) : null);
            Check(response.Publication == Publication.Published &&
                response.Outcome == (interrupt ? "unconfirmed" : "succeeded"),
                $"{command} returned {response.Outcome} {response.ReasonCode}");
            return response;
        }

        await Send("start", new { mode = "continuous", name = "Inspection", preset = "baseline",
            checkpoint_interval = 30, checkpoint_limit = 1 });
        var current = await owner.ReadSnapshotAsync();
        var id = current.CaptureId!.Value;
        string pinned = $" --capture {id:D} --session {first.SessionId:D}";
        await Run("recording", "wait --for recording" + pinned);
        await Send("mark", new { begin = true, label = "Inspection phase" });
        var recording = await Run("armed", "status --live");
        Check(recording.GetProperty("recording").GetProperty("active_phases").GetArrayLength() == 1, "Missing phase.");
        var caps = await Run("providers", "capabilities --live --verbose");
        Check(caps.GetProperty("capabilities").GetProperty("providers").GetArrayLength() == 15, "Provider count.");
        var before = await owner.ReadSnapshotAsync();
        var timeout = await Run("waiting", "wait --for frozen --timeout 2" + pinned, 8);
        var after = await owner.ReadSnapshotAsync();
        Check(before.NextSequence == after.NextSequence && before.Revision == after.Revision &&
            timeout.GetProperty("live_queries").GetInt32() == 0 && timeout.GetProperty("snapshot_reads").GetInt32() <= 8,
            "Wait changed the recording or polled too often.");
        await Run("checkpoint", "wait --for checkpoint --timeout 75" + pinned);
        string phase = recording.GetProperty("recording").GetProperty("active_phases")[0].GetProperty("phase_id").GetString()!;
        await Send("mark", new { end = true, phase_id = phase });
        await Send("freeze");
        await Run("tail", "status --live");
        await Run("frozen", "wait --for frozen" + pinned);
        await Run("review", "status --live");
        var export = await Send("export", interrupt: true);
        var active = await Run("active", "recover --timeout 2", 6);
        Check(active.GetProperty("recovery").GetProperty("recovery_source").GetString() == "active_request",
            "Did not establish active work.");
        var writing = await Run("writing", "status --live");
        Check(writing.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == export.Request.RequestId &&
            writing.GetProperty("recorder").GetProperty("recorder_state").GetString() == "writing", "Lost pending export.");
        await Run("writing-caps", "capabilities --live");
        await Run("exported", "wait --for exported --timeout 60" + pinned);
        Check(owner.PendingRequests().Single() == export.Request.RequestId, "Inspection retired a pending mutation.");
        string path = new ControlFiles(game).Response(export.Request.RequestId);
        var original = Wire.Parse(File.ReadAllBytes(path));
        Check(Wire.Reply(original, export.Request.Payload) && original.GetProperty("outcome").GetString() == "succeeded",
            "Unexpected export acknowledgement.");
        File.Move(path, Path.Combine(probe, "withheld.json"));
        var recovered = await Run("recover", "recover --verbose");
        Check(recovered.GetProperty("recovery").GetProperty("recovery_source").GetString() == "retained_result" &&
            owner.PendingRequests().Count == 0 && File.ReadAllText(gate) == "1", "Recovery or worker count.");
        await Send("finish");
        await Run("idle", "wait --for idle");
        Console.WriteLine($"PASS one export worker, no pending work, and Idle. Driver bytes {game.BytesRead} read, {game.BytesWritten} written.");
    }
}
