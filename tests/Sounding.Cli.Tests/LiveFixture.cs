// Sounding · Inspection and recovery integration fixture
//
// Purpose
//   Drive the command host against an isolated recorder peer on the local filesystem.
// Responsibilities
//   Exercise typed reports, transitions, deadlines, and durable recovery without
//   installing a plugin or accessing the user's Steam library.
// Design references
//   Sections 29, 30, 37, 38, 66, 93–95, and 146.

using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Client.Tests.Fixture;
using Host = Sounding.Cli.Program;

namespace Sounding.Cli.Tests;

internal sealed partial class LiveFixture(Installation game)
{
    private readonly Guid session = Guid.NewGuid(), capture = Guid.NewGuid(), controller = Guid.NewGuid();
    private readonly string slot = Path.Combine(game.ControlDirectory, "request.json");
    private readonly string path = Path.Combine(game.ControlDirectory, "session.json");
    private JsonObject snapshot = null!;
    private int queries;

    /// <summary>Uses a fresh game directory so observer writes and accidental controller creation are visible.</summary>
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("Sounding CLI ");
        try
        {
            var installation = Game(root.FullName);
            var fixture = new LiveFixture(installation);
            await fixture.RecordingsAsync();
            Console.WriteLine("PASS saved recording discovery, selection, ambiguity, and observer-only current lookup");
            await fixture.InspectAsync();
            Console.WriteLine("PASS snapshot, live, and offline reports, availability, provider evidence, and privacy");
            await fixture.WaitAsync();
            Console.WriteLine("PASS seven conditions, bounded polling, interruption, cancellation, re-arming, and restart");
            Check(!Directory.Exists(installation.ClientDirectory), "An observer created a controller.");
            await fixture.ActionsAsync();
            Console.WriteLine("PASS recording options, pinned phases, controller checks, publication, and release");
            await fixture.CutoffAsync();
            Console.WriteLine("PASS targeted Freeze, takeover, replacement, confirmation, release, and explicit Export");
            await fixture.RecoverAsync();
            Console.WriteLine("PASS controller isolation, recovery selection, all five sources, and original outcomes");
        }
        finally { root.Delete(true); }
    }

    /// <summary>Updates the peer's transition snapshot as one atomic generation.</summary>
    private void Set(JsonObject state)
    {
        snapshot = state;
        PublishPeer(path, snapshot, replace: true);
    }

    /// <summary>Checks the actual command and requires an explicit handler for each mutation.</summary>
    private void Respond(string command, Func<JsonObject, JsonObject>? answer)
    {
        var request = JsonNode.Parse(File.ReadAllText(slot))!.AsObject();
        Check(request["command"]!.ToString() == command && (command is "status" or "capabilities" or "recover" || answer != null),
            "Unexpected command or mutation.");
        queries++;
        File.Delete(slot);
        snapshot["next_sequence"] = request["sequence"]!.GetValue<long>() + 1;
        JsonObject reply;
        if (answer != null) reply = answer(request);
        else
        {
            reply = Reply(request);
            reply["result"] = snapshot.DeepClone();
            reply["recorder_state"] = snapshot["recorder_state"]!.DeepClone();
            reply["state_revision"] = snapshot["state_revision"]!.DeepClone();
        }
        Set(snapshot);
        PublishPeer(Path.Combine(game.ControlDirectory, "Responses", $"{request["request_guid"]}.json"), reply);
    }

    /// <summary>Runs through parsing, the real client, reporting, and process status translation.</summary>
    private async Task<JsonObject> Run(string args, int expected = 0, string? reason = null, bool json = true,
        Func<JsonObject, JsonObject>? answer = null, CancellationToken token = default,
        TextReader? input = null, string? prompt = null, string? warning = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var words = (json ? args + " --json" : args).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var task = Host.RunAsync(words, LiveCommands.Create(() => game), input ?? TextReader.Null, output, error,
            input != null, token);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!task.IsCompleted)
        {
            if (File.Exists(slot) && (words[0] is not ("doctor" or "version") || args.Contains("--live")))
            {
                bool observing = words[0] == "freeze" && JsonNode.Parse(File.ReadAllText(slot))!["command"]!.ToString() == "status";
                if (observing) Respond("status", null);
                else Respond(words[0] switch { "wait" or "inspect" or "validate" or "captures" => "status", "doctor" or "version" => "capabilities", _ => words[0] }, answer);
            }
            await Task.WhenAny(task, Task.Delay(5, limit.Token));
            limit.Token.ThrowIfCancellationRequested();
        }
        var code = await task;
        string text = output.ToString();
        Check(code == expected, $"{args} returned {code}, expected {expected}. {text} {error}");
        Check(!text.Contains("PRIVATE") && !error.ToString().Contains("PRIVATE"), "Private path in report.");
        if (prompt != null)
            Check(error.ToString().Contains(prompt) && error.ToString().Contains("[y/N]") &&
                error.ToString().Contains("S0001-C0001") && error.ToString().Contains("2 completed checkpoints"),
                "Missing targeted confirmation information.");
        else Check(!error.ToString().Contains("[y/N]"), "Unexpected confirmation.");
        if (!json)
        {
            if (reason == "confirmation_declined")
                Check(text.Contains("skipped"), "Decline was not acknowledged.");
            else if (reason != null && words[0] != "recover")
                Check(error.ToString().Contains(reason), "Missing refusal diagnostic.");
            else if (words[0] is "doctor" or "version")
                Check(text.Contains("Installed Sounding") && text.Contains("protocol 1.0") &&
                    text.Contains(args.Contains("--live") ? "Running at" : "Running versions unverified."), "Version evidence.");
            else if (words[0] is "start" or "mark" or "stop" or "finish" or "cancel" or "discard" or "freeze" or "export")
                Check(text.Contains("S0001-C0001") && (!args.Contains("--verbose") || text.Contains(session.ToString())),
                    "Missing action target or request evidence.");
            else if (words[0] == "recover")
                Check(text.Contains("export") && text.Contains("response_file") && text.Contains(session.ToString()) &&
                    (reason == null || error.ToString().Contains(reason)), "Missing text recovery evidence.");
            else Check(text.Contains(args.Contains("--live") ? "Live response" : "Last-known snapshot") &&
                    (!args.Contains("--verbose") || text.Contains(session.ToString())), "Missing text evidence.");
            return new();
        }
        var report = JsonNode.Parse(text)!.AsObject();
        if (warning != null)
            Check(report["warnings"]!.AsArray().Any(item => item!["code"]!.ToString() == warning), "Missing warning.");
        Check(report["exit_code"]!.GetValue<int>() == code && report["reason_code"]?.ToString() == reason, text);
        return report["result"]!.AsObject();
    }

    /// <summary>Checks every human and machine inspection form and keeps unverified evidence separate.</summary>
    private async Task InspectAsync()
    {
        Check((await Run("capabilities"))["source"]!.ToString() == "client_only", "Offline discovery.");
        await Run("status --live", 1, "session_unavailable");
        await Run("recover");
        var state = Snapshot(session, 1, capture: capture, state: "armed");
        state["scenario"] = @"C:\PRIVATE\scenario";
        state["capture_name"] = "測試";
        var providers = new JsonArray();
        foreach (var name in new[] { "available", "limited", "unavailable", "unsupported", "disabled", "unverified" })
            providers.Add(new JsonObject { ["id"] = name, ["state"] = name, ["reason"] = name == "available" ? null : "fixture" });
        state["capabilities"]!["providers"] = providers;
        Set(state);
        foreach (string command in new[] { "status", "capabilities" })
        foreach (bool live in new[] { false, true })
        foreach (bool verbose in new[] { false, true })
        foreach (bool json in new[] { false, true })
        {
            int before = queries;
            long written = game.BytesWritten;
            var report = await Run(command + (live ? " --live" : "") + (verbose ? " --verbose" : ""), json: json);
            Check(queries == before + (live ? 1 : 0) && (live || game.BytesWritten == written), "Unexpected observer I/O.");
            if (!json) continue;
            Check(report["recorder"]!["source"]!.ToString() == (live ? "live_response" : "session_snapshot") &&
                report["recorder"]!["capture_name"]!.ToString() == "測試" &&
                (report["requests"] != null) == live, "Observation provenance.");
            if (command == "capabilities")
                Check(JsonNode.DeepEquals(providers, report["capabilities"]!["providers"]), "Provider states changed.");
            else Check(report["owner_actions"]!.AsArray().Count == 0, "Claimed control of a manual capture.");
        }
        await OutcomeWarningAsync(state);
        state["ready"] = false;
        Set(state);
        await Run("status --live", 1, "startup_in_progress");
        state["external_control_enabled"] = false;
        Set(state);
        await Run("capabilities --live", 1, "external_control_disabled");
        state["schema_version"] = "9.0";
        Set(state);
        await Run("status", 1, "protocol_incompatible");
        Set(new());
        await Run("status", 1, "invalid_session_data");
        Set(Snapshot(session, 1));
        var lost = await Run("status --live", 7, "session_changed", answer: request =>
        {
            var reply = Reply(request);
            reply["result"] = snapshot.DeepClone();
            Set(Snapshot(Guid.NewGuid(), 1));
            return reply;
        });
        Check(lost["recorder"]!["source"]!.ToString() == "session_snapshot" && lost["responsive"] == null,
            "An old session's matching reply established liveness after a restart.");
        Set(Snapshot(session, 1));
        await Run("capabilities --live");
    }

    /// <summary>Preserves a prior capture's sharing error in Status while excluding private extensions.</summary>
    private async Task OutcomeWarningAsync(JsonObject state)
    {
        var warning = JsonNode.Parse("""
            {"code":"outcome_write_failed","source":"recorder","message":"History may be incomplete.",
             "guidance":"Check access.","details":{"capture_ref":"S0042-C0012","reason_code":"file_in_use",
             "private":"SECRET","native":{"hresult":-2147024864}}}
            """)!;
        state["outcome_warning"] = warning;
        Set(state);
        foreach (string command in new[] { "status", "status --live --verbose" })
        {
            var result = await Run(command, warning: "outcome_write_failed");
            var details = result["outcome_warning"]!["details"]!;
            Check(details["capture_ref"]!.ToString() == "S0042-C0012" && details["reason_code"]!.ToString() == "file_in_use" &&
                details["native"]!["process"]!.ToString() == "sea_power" && details["native"]!["code"]!.GetValue<long>() == -2147024864 &&
                !result.ToJsonString().Contains("SECRET"), "Incomplete or unsafe prior outcome warning.");
        }
        state.Remove("outcome_warning");
    }

    /// <summary>Confirms every condition immediately and across a single transition without publishing at each tick.</summary>
    private async Task WaitAsync()
    {
        File.Delete(path);
        var startup = Run("wait --timeout 3");
        Set(Snapshot(session, 1));
        Check((await startup)["snapshot_reads"]!.GetValue<int>() >= 2, "Wait did not allow startup.");
        foreach (var condition in new[] { "ready", "idle", "startable", "recording", "frozen", "exported", "checkpoint" })
        {
            bool idle = condition is "ready" or "idle" or "startable";
            var matched = idle ? Snapshot(session, 1) : Snapshot(session, 1, 8, capture, controller,
                condition is "recording" or "checkpoint" ? "tail" : "frozen");
            if (condition == "exported") matched["destination"] = "capture";
            if (condition == "checkpoint") matched["completed_checkpoints"] = 1;
            string args = condition == "ready" ? "wait" : "wait --for " + condition;
            Set(matched);
            var result = await Run(args + " --timeout 900" + (idle ? "" : " --session S1 --capture C1"));
            Check(result["snapshot_reads"]!.GetValue<int>() == 1 && result["live_queries"]!.GetValue<int>() == 1,
                $"Immediate {condition}.");
            var prior = idle ? Snapshot(session, 1) : Snapshot(session, 1, 7, capture, controller, "armed");
            if (condition is "idle" or "recording") prior = condition == "idle"
                ? Snapshot(session, 1, 7, capture, controller, "writing") : Snapshot(session, 1);
            if (condition == "ready") prior["ready"] = false;
            if (condition == "startable") prior["can_arm"] = false;
            if (condition == "checkpoint") prior["checkpoint_in_progress"] = true;
            if (condition == "exported") prior["export_error"] = "disk_full";
            Set(prior);
            var transition = Run(args + " --timeout 3 --verbose");
            Set(matched);
            result = await transition;
            Check(result["snapshot_reads"]!.GetValue<int>() >= 2 && result["live_queries"]!.GetValue<int>() == 1,
                $"Transition {condition}.");
        }
        Set(Snapshot(session, 1, 7, capture, controller, "armed"));
        var timeout = await Run("wait --for frozen --timeout 0.65", 8, "wait_condition_timeout");
        Check(timeout["snapshot_reads"]!.GetValue<int>() is >= 2 and <= 3 && timeout["live_queries"]!.GetValue<int>() == 0,
            "Polling budget.");
        using var cancel = new CancellationTokenSource();
        var interrupted = Run("wait --for frozen", 9, "user_interrupted", token: cancel.Token);
        cancel.Cancel();
        await interrupted;
        var cancelled = Run($"wait --for frozen --capture {capture}", 3, "capture_mismatch");
        Set(Snapshot(session, 2, 8));
        await cancelled;
        Set(Snapshot(session, 2, 9, capture, controller, "armed"));
        var changed = Run("wait --for frozen --capture S1-C1", 3, "capture_mismatch");
        Set(Snapshot(session, 3, 10, Guid.NewGuid(), controller, "frozen"));
        await changed;
        var restarted = Run($"wait --session {session} --for idle", 1, "session_changed");
        Set(Snapshot(Guid.NewGuid(), 1));
        await restarted;
        Set(Snapshot(session, 1));
        var stale = await Run("wait --timeout 0.55", 8, "wait_condition_timeout", answer: request =>
        {
            var reply = Reply(request);
            reply["result"] = Snapshot(session, 2, 8, capture, controller, "armed");
            reply["result"]!["ready"] = false;
            return reply;
        });
        Check(stale["live_queries"]!.GetValue<int>() == 1, "Repeated verification against an unchanged snapshot.");
    }

    /// <summary>Saves a published Export whose admission window has elapsed without local confirmation.</summary>
    private JsonObject Pending(string name = "default")
    {
        var id = Guid.NewGuid();
        var created = DateTimeOffset.UtcNow.AddSeconds(-20);
        var original = new JsonObject
        {
            ["file_type"] = "sounding.external_control.request", ["schema_version"] = "1.0", ["command"] = "export",
            ["session_guid"] = session, ["request_guid"] = id.ToString("D"),
            ["controller_guid"] = ControlClient.Open(game, name).ControllerId,
            ["sequence"] = 1, ["capture_guid"] = capture, ["expected_state_revision"] = 7,
            ["created_at"] = created, ["expires_at"] = created.AddSeconds(10), ["parameters"] = new JsonObject()
        };
        string path = Path.Combine(game.ClientDirectory, "Controllers", name, "Pending");
        Directory.CreateDirectory(path);
        PublishPeer(Path.Combine(path, $"{id:D}.json"), new JsonObject
        {
            ["file_type"] = "sounding.client.pending", ["schema_version"] = "1.0",
            ["publication"] = "published", ["acknowledgement"] = "waiting", ["completion"] = null,
            ["request"] = original.DeepClone()
        });
        return original;
    }

    /// <summary>Checks selection and resolution independently of the success of the read-only Recover lookup.</summary>
    private async Task RecoverAsync()
    {
        var named = Pending("test");
        await Run("recover");
        var first = Pending();
        var second = Pending();
        var choices = await Run("recover", 2, "invalid_parameters");
        Check(choices["pending_requests"]!.AsArray().Count == 2, "Wrong pending request count.");
        await Run($"recover --request {named["request_guid"]}", 2, "invalid_parameters");
        var refused = Pending("text");
        PublishPeer(Path.Combine(game.ControlDirectory, "Responses", $"{refused["request_guid"]}.json"),
            Reply(refused, "rejected", "invalid_state"));
        await Run("recover --controller text --verbose", 3, "invalid_state", json: false);
        foreach (var original in new[] { first, second, named })
        {
            var response = Reply(original);
            PublishPeer(Path.Combine(game.ControlDirectory, "Responses", $"{original["request_guid"]}.json"), response);
            var result = await Run(original == first ? $"recover --request {first["request_guid"]}" :
                original == second ? "recover" : "recover --controller test");
            Check(result["requests"] == null && result["recovery"]!["recovery_source"]!.ToString() == "response_file",
                "Unnecessary query or missing evidence.");
        }
        foreach (var (source, outcome, reason, code) in new (string, string, string?, int)[]
        {
            ("retained_result", "succeeded", null, 0), ("retained_result", "rejected", "invalid_state", 3),
            ("retained_result", "failed", "disk_full", 16), ("sequence_evidence", "expired", "request_expired", 5),
            ("active_request", "in_progress", "operation_in_progress", 6), ("none", "unconfirmed", "insufficient_evidence", 7)
        })
        {
            var original = Pending();
            Set(Snapshot(session, source == "sequence_evidence" ? 1 : 2));
            var result = await Run($"recover --request {original["request_guid"]} --timeout 0.5 --verbose", code, reason,
                answer: request =>
                {
                    var reply = Reply(request);
                    reply["original_request"] = request["original_request"]!.DeepClone();
                    reply["recovery_source"] = source;
                    reply["original_result"] = source switch
                    {
                        "none" => null,
                        "retained_result" => Reply(original, outcome, reason),
                        _ => new JsonObject { ["outcome"] = outcome, ["reason_code"] = reason,
                            ["message"] = "Inferred result.", ["guidance"] = null, ["result"] = new JsonObject() }
                    };
                    if (source == "active_request") snapshot["pending_operation"] = original.DeepClone();
                    return reply;
                });
            Check(result["recovery"]!["recovery_source"]!.ToString() == source &&
                result["requests"]![0]!["command"]!.ToString() == "recover", "Missing recovery evidence.");
        }
        Check(ControlClient.Open(game).PendingRequests().Count == 2, "Unresolved requests must survive.");
        var conflicting = Pending("other");
        var foreign = Reply(conflicting);
        foreign["session_guid"] = Guid.NewGuid();
        PublishPeer(Path.Combine(game.ControlDirectory, "Responses", $"{conflicting["request_guid"]}.json"), foreign);
        await Run("recover --controller other", 7, "conflicting_evidence");
        Check(ControlClient.Open(game, "other").PendingRequests().Count == 1, "Lost disputed evidence.");
        Set(Snapshot(Guid.NewGuid(), 1));
        await Run($"recover --request {ControlClient.Open(game).PendingRequests()[0]}", 7, "session_changed");
    }
}
