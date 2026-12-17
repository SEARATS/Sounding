// Sounding · Primary recording CLI fixture
//
// Purpose
//   Check the public commands against a disposable local peer.
// Responsibilities
//   Fail on incorrect targeting, argument translation, ownership, release, or reply provenance.

using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Cli.Tests;

internal sealed partial class LiveFixture
{
    /// <summary>Checks both controller workflows and preserves the released target after returning to Idle.</summary>
    private async Task ActionsAsync()
    {
        Set(Snapshot(session, 1));
        await Run("stop", 3, "invalid_recorder_state");
        await Run("finish", 3, "invalid_recorder_state");
        await Run("start --session S99", 3, "session_mismatch");
        snapshot["can_arm"] = false;
        Set(snapshot);
        await Run("start", 3, "recorder_not_ready");
        snapshot["can_arm"] = true;
        Set(snapshot);
        await Run("start --preset focused", 3, "preset_unavailable", answer: request =>
            Reply(request, "rejected", "preset_unavailable"));

        var owner = ControlClient.Open(game, "trial").ControllerId;
        JsonObject Success(JsonObject request)
        {
            Check(request["controller_guid"]!.GetValue<Guid>() == owner &&
                request["expected_state_revision"]!.GetValue<long>() == snapshot["state_revision"]!.GetValue<long>(),
                "Wrong owner or revision.");
            var reply = Reply(request);
            var result = reply["result"]!;
            result["session_ref"] = "S0001";
            result["capture_ref"] = "S0001-C0001";
            result["capture_guid"] = capture;
            return reply;
        }

        var started = await Run("start --controller trial --session-name Series --name Air/Sea --scenario Baltic " +
            "--mode freeze-on-hitch --preset baseline --checkpoint-interval 30 --checkpoint-limit 480", answer: request =>
        {
            var p = request["parameters"]!;
            Check(request["capture_guid"] == null && p.AsObject().Count == 8 && p["controller_name"]!.ToString() == "trial" &&
                p["name"]!.ToString() == "Air/Sea" && p["session_name"]!.ToString() == "Series" &&
                p["scenario"]!.ToString() == "Baltic" && p["mode"]!.ToString() == "freeze-on-hitch" &&
                p["preset"]!.ToString() == "baseline" && p["checkpoint_interval"]!.GetValue<int>() == 30 &&
                p["checkpoint_limit"]!.GetValue<int>() == 480, "Incorrect Start parameters.");
            return Success(request);
        });
        Check(started["requests"]![0]!["capture_guid"] == null &&
            started["target"]!["capture_guid"]!.GetValue<Guid>() == capture, "Lost allocated capture identity.");
        Set(Snapshot(session, 3, 8, capture, owner, "armed"));
        await Run("mark", 3, "controller_mismatch");
        await Run("stop --controller trial --capture S1-C2", 3, "capture_mismatch");
        await Run("start", 3, "invalid_recorder_state");
        await Run("mark --controller trial --begin --label 航海 --category Air/Sea --note entrée", answer: request =>
        {
            var p = request["parameters"]!;
            Check(p["begin"]!.GetValue<bool>() && p["label"]!.ToString() == "航海" &&
                p["category"]!.ToString() == "Air/Sea" && p["note"]!.ToString() == "entrée", "Changed opening text.");
            return Success(request);
        });
        snapshot["active_phases"] = new JsonArray();
        Set(snapshot);
        await Run("mark --controller trial --end", 3, "no_active_phase");
        var phases = new JsonArray();
        for (int n = 1; n <= 2; n++)
            phases.Add(new JsonObject { ["phase_id"] = $"P{n:D4}", ["depth"] = n, ["label"] = "航海" });
        Set(Snapshot(session, 5, 9, capture, owner, "tail"));
        snapshot["active_phases"] = phases;
        Set(snapshot);
        await Run("mark --controller trial --end --phase P0001", 3, "phase_mismatch");
        await Run("mark --controller trial --end --label Other", 3, "phase_mismatch");
        foreach (string selector in new[] { "", " --label 航海", " --phase P0002" })
        {
            var end = await Run("mark --controller trial --end --note sortie" + selector, answer: request =>
            {
                var p = request["parameters"]!;
                Check(p["end"]!.GetValue<bool>() && p["phase_id"]!.ToString() == "P0002" &&
                    p["note"]!.ToString() == "sortie" && request["capture_guid"]!.GetValue<Guid>() == capture,
                    "End was not pinned to the selected innermost phase.");
                var reply = Success(request);
                reply["recorder_state"] = "tail";
                reply["result"]!["phase_id"] = "P0002";
                return reply;
            });
            Check(end["phase_id"]!.ToString() == "P0002", "Lost the phase result.");
        }
        await Run("mark --controller trial --verbose", json: false, answer: Success);
        await Run("stop --controller trial", 16, "disk_full", answer: request => Reply(request, "failed", "disk_full"));
        Set(Snapshot(session, 10, 11, capture, owner, "frozen"));
        await Run("finish --controller trial", 3, "publication_required",
            answer: request => Reply(request, "rejected", "publication_required"));
        var stop = await Run("stop --controller trial --session s1 --capture c1", answer: Success);
        Check(stop["destination"]!.ToString().EndsWith(".zip") && stop["recorder"]!["recorder_state"]!.ToString() == "frozen",
            "Stop did not report a Frozen publication.");
        await Run("finish --controller trial", 3, "unsaved_annotations",
            answer: request => Reply(request, "rejected", "unsaved_annotations"));
        var finish = await Run("finish --controller trial --capture S1-C1", answer: Success);
        Check(finish["target"]!["capture_guid"]!.GetValue<Guid>() == capture &&
            finish["recorder"]!["capture_guid"] == null && finish["recorder"]!["recorder_state"]!.ToString() == "idle" &&
            ControlClient.Open(game, "trial").PendingRequests().Count == 0, "Release lost its target or left pending work.");
        Set(Snapshot(session, 14, 12, Guid.NewGuid(), null, "armed"));
        await Run("stop --controller trial", 3, "manual_control_active");
        Check(!File.Exists(slot), "A local refusal submitted an action.");
    }
}
