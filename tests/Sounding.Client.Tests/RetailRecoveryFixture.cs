// Sounding · Controlled recovery against a running player
//
// Purpose
//   Verify that independent invocations share recovery state in the actual Steam library.
// Responsibilities
//   Withhold specific acknowledgements in an isolated test session, check worker counts,
//   and retain two distinct records for a second launch. Never run on an ordinary session.
// Related components
//   The separate rig gate counts workers and holds the first two exports past admission.

using System.Text.Json;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Client.Tests;

internal static class RetailRecoveryFixture
{
    /// <summary>Checks a fresh test handshake and measures client traffic for one player launch.</summary>
    internal static async Task RunAsync(string steam, string runningGame, bool restart)
    {
        string probe = Path.Combine(runningGame, "BepInEx", "Sounding", "probe");
        string gate = Path.Combine(probe, "gate105");
        Check(File.ReadAllText(gate) == "0", "Missing fresh recovery test gate.");
        string mapped = File.ReadAllText(Path.Combine(probe, "player-path"));
        var installation = Installation.Discover(steam, runningGame, OperatingSystem.IsLinux() ? mapped : null);
        var owner = ControlClient.Open(installation);
        var first = await owner.ReadSnapshotAsync();
        Check(first.Ready && first.Enabled && first.State == "idle" && first.NextSequence == 1 &&
            first.Data.GetProperty("sounding_version").GetString() == ControlClient.Version, "Expected fresh Idle.");
        string marker = Path.Combine(probe, "restart.json");
        if (restart)
        {
            var saved = Wire.Parse(File.ReadAllBytes(marker));
            Check(saved.GetProperty("owner").GetGuid() == owner.ControllerId &&
                saved.GetProperty("session").GetGuid() != first.SessionId && owner.PendingRequests().Count == 2,
                "Controller, session, or pending records lost across launch.");
            var unresolved = await owner.RecoverAsync(saved.GetProperty("uncertain").GetGuid());
            var reply = await owner.RecoverAsync(saved.GetProperty("finish").GetGuid());
            Check(unresolved.Outcome == "unconfirmed" && unresolved.ReasonCode == "session_changed" &&
                reply.Source == "response_file" && reply.Outcome == "succeeded" &&
                owner.PendingRequests().Single() == unresolved.RequestId &&
                (await owner.ReadSnapshotAsync()).NextSequence == 1 &&
                !File.Exists(Path.Combine(installation.ControlDirectory, "request.json")), "Restart redirected work.");
            Console.WriteLine("PASS persistent identity, retained Finish, changed session, and no new request");
        }
        else
        {
            Check(owner.PendingRequests().Count == 0 && !File.Exists(marker), "Unexpected prior test evidence.");
            await ExerciseAsync(installation, owner, first, gate, marker);
        }
        Console.WriteLine($"Client bytes read {installation.BytesRead}, written {installation.BytesWritten}");
    }

    /// <summary>Checks all recovery sources and the number of real export workers across three captures.</summary>
    private static async Task ExerciseAsync(Installation game, ControlClient owner, SessionSnapshot first,
        string gate, string marker)
    {
        var files = new ControlFiles(game);
        var store = new ControllerStore(game, "default");
        var observer = ControlClient.Open(game, "observer");
        Check(observer.ControllerId != owner.ControllerId, "Controller isolation failed.");
        var start = JsonSerializer.SerializeToElement(new { mode = "continuous", name = "Recovery", preset = "baseline" });
        var mark = JsonSerializer.SerializeToElement(new { label = "Only once" });

        async Task<SessionSnapshot> Current()
        {
            var target = await owner.ReadSnapshotAsync();
            Check(target.SessionId == first.SessionId, "Test session changed.");
            return target;
        }

        RequestInfo Prepare(DateTimeOffset time, long next)
        {
            var candidate = new RequestEnvelope(owner.ControllerId, first, "start", time, start, null).Encode(next);
            using var held = PendingRecord.Create(store, candidate);
            return candidate;
        }

        var expired = Prepare(DateTimeOffset.UtcNow.AddSeconds(-15), 1);
        var unused = await owner.RecoverAsync(expired.RequestId);
        Check(unused.Source == "sequence_evidence" && unused.Outcome == "expired" &&
            (await Current()).NextSequence == 2, "Unused sequence did not establish expiration.");
        var uncertain = Prepare(DateTimeOffset.UtcNow, 2);
        var unknown = await owner.RecoverAsync(uncertain.RequestId);
        Check(unknown.Outcome == "unconfirmed" && unknown.Source == "none" && (await Current()).State == "idle",
            "Recovery caused first execution.");
        Console.WriteLine("PASS unused sequence after expiry and unresolved preparation before expiry");

        async Task<Exchange> Submit(string command, JsonElement? parameters = null, bool interrupt = false)
        {
            var client = ControlClient.Open(game);
            Check(client.ControllerId == owner.ControllerId, "Different identity on reopen.");
            var exchange = await client.SendAsync(await Current(), command, parameters,
                responseTimeout: interrupt ? TimeSpan.FromTicks(1) : null);
            Check(exchange.Publication == Publication.Published &&
                exchange.Outcome == (interrupt ? "unconfirmed" : "succeeded"),
                $"Unexpected {command} outcome {exchange.Outcome} {exchange.ReasonCode}.");
            return exchange;
        }

        async Task<string> WaitForReply(Guid id)
        {
            string path = files.Response(id);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            while (!File.Exists(path)) await Task.Delay(25, limit.Token);
            return path;
        }

        async Task FreezeAsync()
        {
            await Submit("freeze");
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            while ((await Current()).State != "frozen") await Task.Delay(100, limit.Token);
        }

        async Task Lose(string command, JsonElement? parameters = null)
        {
            var sent = await Submit(command, parameters, interrupt: true);
            var client = ControlClient.Open(game);
            Guid id = sent.Request.RequestId;
            Check(client.PendingRequests().Contains(id) && !observer.PendingRequests().Contains(id),
                "Pending request escaped its controller.");
            if (command == "export")
            {
                var active = await client.RecoverAsync(id, TimeSpan.FromSeconds(2));
                Check(active.Source == "active_request" && active.Outcome == "in_progress",
                    $"Expected active export, got {active.Outcome} {active.ReasonCode}.");
                var status = await observer.ObserveAsync(await Current());
                Check(status.Verified && status.Response!.Value.GetProperty("result").GetProperty("recorder_state").GetString()
                    == "writing", "Live observer did not see Writing.");
            }
            string path = await WaitForReply(id);
            var response = Wire.Parse(File.ReadAllBytes(path));
            Check(Wire.Reply(response, sent.Request.Payload) && response.GetProperty("outcome").GetString() == "succeeded",
                $"Unexpected original {command} result.");
            File.Move(path, Path.Combine(Path.GetDirectoryName(marker)!, $"{id:D}.lost"));
            var recovered = await client.RecoverAsync(id);
            Check(recovered.Source == "retained_result" && recovered.Outcome == "succeeded" &&
                !client.PendingRequests().Contains(id) && recovered.OriginalResult!.Value.GetProperty("request_guid").GetGuid() == id,
                $"Unconfirmed {command} lookup {recovered.Outcome} {recovered.ReasonCode}.");
            Console.WriteLine($"PASS lost {command} acknowledgement recovered via retained result");
        }

        await Lose("start", start);
        await Lose("mark", mark);
        await FreezeAsync();
        await Lose("export");
        Check(File.ReadAllText(gate) == "1", "Read-only lookup repeated the export.");
        await Lose("finish");

        await Submit("start", start);
        await FreezeAsync();
        bool withheld = false;
        async Task WithholdFirstReply(TimeSpan wait, CancellationToken token)
        {
            if (!withheld)
            {
                var id = owner.PendingRequests().Single(id => id != uncertain.RequestId);
                var path = await WaitForReply(id);
                File.Move(path, Path.Combine(Path.GetDirectoryName(marker)!, $"{id:D}.lost"));
                withheld = true;
            }
            await Task.Delay(wait, token);
        }
        var retrying = ControlClient.Open(game, "default", TimeProvider.System, WithholdFirstReply);
        var replay = await retrying.SendAsync(await Current(), "export");
        Check(withheld && replay.Verified && replay.Outcome == "succeeded" && File.ReadAllText(gate) == "2" &&
            (await Current()).NextSequence == replay.Request.Sequence + 1, "Late replay repeated the export.");
        Console.WriteLine("PASS automatic Export replay beyond admission with one worker and one sequence");
        await Submit("finish");

        await Submit("start", start);
        await Lose("stop");
        var finish = await Submit("finish", interrupt: true);
        await WaitForReply(finish.Request.RequestId);
        Check((await Current()).State == "idle" && File.ReadAllText(gate) == "3" && observer.PendingRequests().Count == 0,
            "Unexpected final state or worker count.");
        File.WriteAllBytes(marker, JsonSerializer.SerializeToUtf8Bytes(new
        {
            owner = owner.ControllerId, session = first.SessionId, uncertain = uncertain.RequestId,
            finish = finish.Request.RequestId
        }));
        Console.WriteLine("PASS three captures, three workers, and two pending records for restart");
    }
}
