// Sounding · Timed Run integration fixture
//
// Purpose
//   Exercise the CLI, protocol, recorder, and real publication readers together.
// Responsibilities
//   Fail on target substitution, premature release, lost recovery evidence,
//   duplicate actions, incorrect timing, or loss of interruption details.

extern alias recorder;

using System.Diagnostics;
using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Client.Tests.Fixture;
using R = recorder::Sounding;

namespace Sounding.Cli.Tests;

internal static class RunFixture
{
    /// <summary>Fails only the first publication so a later explicit retry can use the same capture.</summary>
    private sealed class FullVolume : R.PublicationFiles
    {
        private bool full = true;

        /// <summary>Raises the Windows disk-full HRESULT before creating the first output stream.</summary>
        internal override Stream Create(string path)
        {
            if (!full) return base.Create(path);
            full = false;
            throw new IOException("Disk full.", unchecked((int)0x80070070));
        }
    }

    /// <summary>Exercises all five validation outcomes and every mutation's independent recovery.</summary>
    internal static async Task RunAsync()
    {
        foreach (string scenario in new[] { "zip", "directory", "short", "text", "warning", "invalid", "future",
            "missing", "edits", "takeover", "rejected", "overflow", "disk", "lose-start", "lose-export",
            "lose-finish", "lose-stop", "exit", "exit-cp", "lost", "lost-cp", "lost-open", "lost-open-cp",
            "lost-denied", "lost-denied-cp" })
        {
            var folder = Directory.CreateTempSubdirectory("sounding-run-");
            try { await ScenarioAsync(Game(folder.FullName), scenario); }
            finally { folder.Delete(true); }
        }
        Console.WriteLine("PASS scheduled Run, exact validation, warnings, retained failures, takeover, interruption, and replay");
        Console.WriteLine("  Missing and access-denied snapshot opens after Start, each with zero and one checkpoint.");
    }

    /// <summary>Uses actual in-game command admission and atomic files with a controlled monotonic clock.</summary>
    private static async Task ScenarioAsync(Installation game, string scenario)
    {
        string root = Path.Combine(game.GameDirectory, "BepInEx");
        string slot = Path.Combine(game.ControlDirectory, "request.json");
        string path = Path.Combine(game.ControlDirectory, "session.json");
        bool interrupt = scenario is "short" or "disk" or "lose-stop" or "text";
        bool checkpoint = scenario.EndsWith("-cp", StringComparison.Ordinal);
        bool exit = scenario.StartsWith("exit", StringComparison.Ordinal);
        bool contact = scenario.StartsWith("lost", StringComparison.Ordinal);
        bool denied = scenario is "lost-denied" or "lost-denied-cp";
        bool loseAtOpen = denied || scenario is "lost-open" or "lost-open-cp";
        int attempts = 0;
        if (loseAtOpen)
        {
            // WaitAsync reads the snapshot before consuming the reply. Only the next poll
            // sees that the acknowledged Start reply has gone. Fail after its path check.
            string? reply = null;
            game.BeforeDocumentOpen = file =>
            {
                if (Path.GetDirectoryName(file) == Path.Combine(game.ControlDirectory, "Responses")) reply = file;
                if (file != path || reply == null || File.Exists(reply)) return;
                attempts++;
                // Windows can deny an open while deletion is pending. Simulate that result
                // on both platforms without depending on a particular filesystem.
                if (denied) throw new UnauthorizedAccessException();
                File.Delete(path);
            };
        }
        string seconds = checkpoint ? "60" : scenario == "overflow" ? long.MaxValue.ToString() : "1";
        long now = 0;
        R.CaptureSampling sampler = null!;
        using var session = new R.CaptureSession(new R.SessionClock(() => now, 1000, DateTimeOffset.UtcNow),
            s => { sampler = s; now += 3000; }, reserve: () => new R.SessionAllocation(1, null))
            { Format = scenario == "zip" ? R.CaptureFormat.Compressed : R.CaptureFormat.Uncompressed };
        var commands = new R.RecorderCommands(root, new R.CaptureWriter(scenario == "disk" ? new FullVolume() : null),
            () => DateTimeOffset.Now);
        var settings = new R.ControlSettings(true, []);
        var actions = new List<string>();
        using var signal = new CancellationTokenSource();
        void Snapshot()
        {
            commands.Observe(session);
            var bytes = commands.Current.Encode(settings, "0.9.0", "game", "unity", commands.Next, commands.Pending, commands.Last);
            PublishPeer(path, JsonNode.Parse(bytes)!.AsObject(), true);
        }
        Snapshot();
        var host = LiveCommands.Create(() => game, _ =>
        {
            if (!exit) return null;
            var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--list-runtimes")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            child.WaitForExit();
            return child;
        });
        async Task<(int Code, string Text, string Error)> Invoke(string args, bool run = false)
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            var task = ProgramHost(args, output, error, run ? signal.Token : default);
            try { await ServeAsync(task); }
            catch (Exception peerError)
            {
                // A failed peer can leave the client holding its pending request lock.
                // Let the invocation unwind before deleting this scenario's files.
                Console.Error.WriteLine($"Run fixture {scenario}, {args}: {peerError}");
                signal.Cancel();
                try { await task.WaitAsync(TimeSpan.FromSeconds(15)); }
                catch (Exception clientError) { throw new AggregateException(peerError, clientError); }
                throw;
            }
            return (await task, output.ToString(), error.ToString());
        }
        async Task ServeAsync(Task task)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!task.IsCompleted)
            {
                if (File.Exists(slot))
                {
                    byte[] bytesIn;
                    try { bytesIn = File.ReadAllBytes(slot); }
                    catch (IOException error) when (error.HResult == unchecked((int)0x80070020))
                    {
                        // Windows can expose the slot before the rename handle closes.
                        // Poll again without consuming the request or repeating an action.
                        await Task.Delay(5, limit.Token);
                        continue;
                    }
                    var request = R.ControlRequest.Parse(bytesIn, DateTimeOffset.Now)!;
                    File.Delete(slot);
                    commands.Observe(session);
                    var admission = commands.Admit(request, session, false);
                    var answer = admission.Reply;
                    if (admission.Execute)
                    {
                        actions.Add(request.Command);
                        answer = commands.Apply(request, session);
                        while (answer == null)
                        {
                            await Task.Delay(2, limit.Token);
                            answer = commands.PollPublication(session);
                        }
                        if (request.Command == "start" && session.IsSampling)
                        {
                            Check(session.Mode == R.RecordingMode.Continuous && session.CaptureName == "Trial" &&
                                session.Scenario == "Transit" && session.History!.StartTicks == 3000, "Run settings or clock.");
                            sampler.Heartbeat(R.FrameBoundary.PlayerLoopStart, false);
                            now += 500;
                            sampler.Heartbeat(R.FrameBoundary.PlayerLoopStart, false);
                            if (checkpoint)
                            {
                                now = 33000;
                                session.PollCheckpoints();
                                while (session.Checkpoints!.Busy)
                                {
                                    await Task.Delay(2, limit.Token);
                                    session.PollCheckpoints();
                                }
                            }
                            if (scenario == "takeover") session.TakeManualControl(session.CaptureId!.Value);
                            else if (interrupt) signal.Cancel();
                            else if (!contact && !exit && scenario != "lose-start")
                            {
                                // Acknowledgement comes after the recorder has already reached the deadline.
                                now += 750;
                                session.PollTail();
                            }
                        }
                        if (request.Command == "export" && session.Frozen?.PublishedPath is string published)
                            ChangePublication(published, scenario, session);
                    }
                    Snapshot();
                    if (scenario != "lose-" + request.Command)
                    {
                        var bytes = answer!.Encode(settings, "0.9.0", "game", "unity", commands.Next, commands.Pending, commands.Last);
                        string file = Path.Combine(game.ControlDirectory, "Responses", $"{request.Request:D}.json");
                        PublishPeer(file, JsonNode.Parse(bytes)!.AsObject());
                    }
                }
                if (contact && !loseAtOpen && session.IsSampling && !File.Exists(Path.Combine(game.ControlDirectory, "Responses",
                    $"{commands.Last?.Request.Request:D}.json"))) File.Delete(path);
                await Task.WhenAny(task, Task.Delay(5, limit.Token));
                limit.Token.ThrowIfCancellationRequested();
            }
        }
        Task<int> ProgramHost(string args, TextWriter output, TextWriter error, CancellationToken token) =>
            Sounding.Cli.Program.RunAsync(args.Split(' '), host, TextReader.Null, output, error, false, token);
        var result = await Invoke($"run --duration {seconds} --name Trial --scenario Transit --timeout 0.8 --verbose" +
            (checkpoint ? " --checkpoint-interval 30 --checkpoint-limit 1" : "") +
            (scenario == "rejected" ? " --preset focused" : "") + (scenario == "text" ? "" : " --json"), true);
        int expected = scenario switch
        {
            "short" or "text" => 9, "disk" or "missing" => 16, "invalid" or "future" => 1,
            "takeover" or "edits" or "rejected" or "overflow" => 3,
            _ when exit => 17, _ when contact || scenario.StartsWith("lose-") => 7, _ => 0
        };
        Check(result.Code == expected, $"{scenario} expected {expected}, received {result.Code}. {result.Text} {result.Error}");
        Check(!actions.Any(c => c is "cancel" or "discard"), "Automatic abandonment.");
        if (scenario == "text")
        {
            Check(result.Text.Contains("actual") && result.Text.Contains("user_interrupted") &&
                result.Text.Contains("Valid") && result.Text.Contains("idle"), "Missing partial text evidence.");
            return;
        }
        var report = JsonNode.Parse(result.Text)!;
        var data = report["result"]!;
        if (interrupt) Check(data["interrupted"]!.GetValue<bool>() && report["errors"]!.ToJsonString().Contains("user_interrupted"),
            "Lost interruption under precedence.");
        if (exit || contact)
        {
            Check(data["available_checkpoints"]!.AsArray().Count == (checkpoint ? 1 : 0) &&
                (exit ? report["errors"]!.ToJsonString().Contains("sea_power") : report["outcome"]!.ToString() == "unconfirmed"),
                "Inferred termination or lost checkpoint evidence.");
            if (loseAtOpen)
            {
                Check(attempts == 1 && report["reason_code"]!.ToString() == "response_timeout" &&
                    !report["recovery_required"]!.GetValue<bool>() && ControlClient.OpenExisting(game)?.PendingRequests().Count == 0,
                    "Snapshot loss must leave an acknowledged Start resolved.");
                var error = report["errors"]!.AsArray().Single()!;
                var native = error["details"]!["native"]!;
                int expectedCode = denied ? unchecked((int)0x80070005) : unchecked((int)0x80070002);
                Check(error["code"]!.ToString() == (denied ? "permission_denied" : "path_not_found") &&
                    error["source"]!.ToString() == "client" && native["domain"]!.ToString() == "hresult" &&
                    native["code"]!.GetValue<int>() == expectedCode,
                    "Lost native snapshot error.");
                var request = data["requests"]!.AsArray().Single()!;
                Check(actions.SequenceEqual(["start"]) && session.IsSampling && session.External &&
                    request["request_guid"]!.GetValue<Guid>() == commands.Last!.Request.Request &&
                    data["controller_guid"]!.GetValue<Guid>() == session.Controller &&
                    data["target"]!["session_guid"]!.GetValue<Guid>() == session.Id &&
                    data["target"]!["capture_guid"]!.GetValue<Guid>() == session.CaptureId &&
                    data["recorder"]!["recorder_state"]!.ToString() == "armed" &&
                    data["publication"]!.ToString() == "not_attempted" && !data["released"]!.GetValue<bool>() &&
                    !data["idle_confirmed"]!.GetValue<bool>(), "Lost the original recording or reported unverified work.");
            }
        }
        else if (scenario.StartsWith("lose-"))
        {
            Check(report["recovery_required"]!.GetValue<bool>(), "Lost pending mutation.");
            var recovered = await Invoke("recover --json");
            Check(recovered.Code == 0 && actions.Count(c => c == scenario[5..]) == 1 &&
                recovered.Text.Contains("retained_result"), $"Recovery failed for {scenario}. {recovered.Text}");
        }
        else if (scenario is "rejected" or "overflow") Check(session.State == R.CaptureState.Idle, "Invalid Start armed.");
        else if (scenario == "takeover") Check(!session.External && session.IsSampling, "Lost manual control.");
        else if (expected is 0 or 9)
        {
            Check(session.State == R.CaptureState.Idle && data["idle_confirmed"]!.GetValue<bool>() &&
                (scenario != "warning" || report["warnings"]!.AsArray().Count > 0) &&
                data["checksums_verified"]!.GetValue<bool>() && data["released"]!.GetValue<bool>() &&
                data["actual_duration_seconds"]!.GetValue<double>() == (interrupt ? 0.5 : 1.25) &&
                data["overshoot_seconds"]!.GetValue<double>() == (interrupt ? 0 : 0.25) &&
                data["validation"]!["classification"]!.ToString() == (scenario == "warning" ? "Valid with warnings" : "Valid") &&
                actions.Count(c => c == "finish") == 1 && actions.Count(c => c == (interrupt ? "stop" : "export")) == 1,
                $"Incomplete successful stages. {result.Text}");
        }
        else
        {
            Check(session.State == R.CaptureState.Frozen && session.External && !actions.Contains("finish"), "Lost recoverable state.");
            if (scenario == "disk")
            {
                Check(report["reason_code"]!.ToString() == "disk_full" && (await Invoke("export --json")).Code == 0 &&
                    actions.Count(c => c == "export") == 1, "Explicit publication retry.");
            }
            else if (scenario == "edits") Check(session.Frozen!.Annotations.Dirty &&
                report["reason_code"]!.ToString() == "unsaved_annotations", "Lost draft.");
            else Check(data["validation"]!["classification"]!.ToString() == (scenario switch
                { "missing" => "Unable to validate", "future" => "Incompatible", _ => "Invalid" }), "Wrong validation failure.");
        }
    }

    /// <summary>Changes disposable evidence between atomic publication and the CLI reading the reply.</summary>
    private static void ChangePublication(string path, string scenario, R.CaptureSession session)
    {
        string manifest = Path.Combine(path, "manifest.json");
        switch (scenario)
        {
            case "warning": File.AppendAllText(Path.Combine(path, "capabilities.json"), " "); break;
            case "invalid": File.AppendAllText(Path.Combine(path, "frames.csv"), " "); break;
            case "missing": Directory.Move(path, path + "_moved"); break;
            case "edits": session.Frozen!.Annotations.Add(null, 3000, "Review", "", ""); break;
            case "future":
                var future = JsonNode.Parse(File.ReadAllText(manifest))!;
                future["schema_version"] = "99.0";
                File.WriteAllText(manifest, future.ToJsonString());
                break;
            case "directory":
                var newer = JsonNode.Parse(File.ReadAllText(manifest))!;
                newer["capture_guid"] = Guid.NewGuid();
                newer["capture_ref"] = "S0001-C0002";
                string next = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path)!, "S0001-C0002")).FullName;
                File.WriteAllText(Path.Combine(next, "manifest.json"), newer.ToJsonString());
                break;
        }
    }
}
