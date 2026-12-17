// Sounding · Cutoff and release CLI fixture
//
// Purpose
//   Drive the four recording commands against the same disposable peer as Start.
// Responsibilities
//   Fail on a changed target, premature success, unintended write, lost warning,
//   or a confirmation that survives a relevant state change.
// Design references
//   Sections 23, 26–27, 47, 83, and 150.

using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Cli.Tests;

internal sealed partial class LiveFixture
{
    /// <summary>Changes the recorder during a real prompt, before returning an affirmative answer.</summary>
    private sealed class DuringPrompt(Action change) : TextReader
    {
        /// <summary>Races a positive response with a state change or user interruption.</summary>
        public override string ReadLine()
        {
            change();
            return "yes";
        }
    }

    /// <summary>Exercises ownership and eligibility, then checks all completion and confirmation paths.</summary>
    private async Task CutoffAsync()
    {
        var client = ControlClient.Open(game);
        var owner = client.ControllerId;
        JsonObject State(string state, long revision = 10) =>
            Snapshot(session, 20, revision, capture, owner, state);

        foreach (var action in new[] { "freeze", "export", "cancel --yes", "discard --yes" })
        {
            bool release = action.Contains("--yes");
            Set(Snapshot(session, 19));
            await Run(action, 3, "invalid_recorder_state");
            Set(State("closing"));
            await Run(action, 4, "finalization_in_progress");
            Set(State("writing"));
            await Run(action, release ? 3 : 4, release ? "invalid_recorder_state" : "export_in_progress");
            Set(State("frozen"));
            await Run(action + " --controller trial", 3, "controller_mismatch");
            await Run(action + " --capture S1-C2", 3, "capture_mismatch");
        }
        await Run("cancel --yes", 3, "invalid_recorder_state");
        foreach (string state in new[] { "armed", "tail" })
        {
            Set(State(state));
            await Run("export", 3, "invalid_recorder_state");
            await Run("discard --yes", 3, "invalid_recorder_state");
        }

        JsonObject ReplyFor(JsonObject request)
        {
            Check(request["capture_guid"]!.GetValue<Guid>() == capture &&
                request["controller_guid"]!.GetValue<Guid>() == owner &&
                request["expected_state_revision"]!.GetValue<long>() == 10, "Action retargeted.");
            bool release = request["command"]!.ToString() is "cancel" or "discard";
            var expected = new JsonObject();
            if (release) expected["confirmed"] = true;
            Check(JsonNode.DeepEquals(request["parameters"], expected), "Incorrect confirmation or extra parameters.");
            var reply = Reply(request);
            var result = reply["result"]!;
            result["session_ref"] = "S0001";
            result["capture_ref"] = "S0001-C0001";
            result["elapsed_seconds"] = 7;
            if (release)
            {
                result["checkpoints_preserved"] = 2;
                result["annotations_discarded"] = request["command"]!.ToString() == "discard";
                result["failed_checkpoints"] = 0;
            }
            return reply;
        }

        foreach (string state in new[] { "armed", "tail" })
        {
            Set(State(state));
            int before = queries;
            var result = await Run("freeze --capture S1-C1", answer: request =>
            {
                var cutoff = State("frozen", 12);
                cutoff["short_prehistory"] = true;
                cutoff["tail_frame_drops"] = 3;
                cutoff["truncated_phases"] = 1;
                cutoff["elapsed_seconds"] = 9;
                cutoff["next_sequence"] = 21;
                if (state == "tail") cutoff["destination"] = "Sounding/Captures/early-stop.zip";
                Set(cutoff);
                return ReplyFor(request);
            });
            Check(queries == before + 2 && result["requests"]![0]!["command"]!.ToString() == "freeze" &&
                result["requests"]![1]!["command"]!.ToString() == "status" &&
                result["recorder"]!["source"]!.ToString() == "live_response" &&
                result["recorder"]!["recorder_state"]!.ToString() == "frozen" &&
                result["tail_frame_drops"]!.GetValue<int>() == 3 && result["truncated_phases"]!.GetValue<int>() == 1 &&
                (result["destination"] != null) == (state == "tail"), "Freeze used initiation data or repeated the mutation.");
        }

        Set(State("frozen"));
        await Run("freeze --verbose", json: false, answer: request =>
        {
            var reply = ReplyFor(request);
            reply["recorder_state"] = "frozen";
            return reply;
        });
        foreach (var (replacement, reason) in new[]
        {
            (Snapshot(session, 21, 12, Guid.NewGuid(), owner, "frozen"), "capture_mismatch"),
            (Snapshot(session, 21, 12, capture, null, "frozen"), "manual_control_active"),
            (Snapshot(session, 21, 12), "capture_mismatch"),
            (State("tail", 11), "response_timeout")
        })
        {
            Set(State("armed"));
            var result = await Run("freeze --timeout 0.6", reason == "response_timeout" ? 7 : 3, reason,
                answer: request => { Set(replacement); return ReplyFor(request); });
            Check(result["target"]!["capture_guid"]!.GetValue<Guid>() == capture &&
                result["freeze_acknowledged"]!.GetValue<bool>() && client.PendingRequests().Count == 0,
                "An acknowledged tail lost its original identity or retained pending work.");
        }
        Set(State("frozen"));
        await Run("export --capture S1-C1", 16, "disk_full", answer: request => Reply(request, "failed", "disk_full"));
        await Run("export", 3, "state_revision_mismatch", answer: request => Reply(request, "rejected", "state_revision_mismatch"));
        await Run("export --verbose", json: false, answer: ReplyFor);
        var published = await Run("export --verbose", warning: "permission_denied", answer: request =>
        {
            var reply = ReplyFor(request);
            var result = reply["result"]!;
            result["format"] = "directory";
            result["destination"] = "Sounding/Captures/S0001/S0001-C0001";
            result["annotation_error"] = "permission_denied";
            result["unsaved_annotations"] = true;
            return reply;
        });
        Check(published["format"]!.ToString() == "directory" && published["checksums_generated"]!.GetValue<bool>() &&
            published["unsaved_annotations"]!.GetValue<bool>(), "Lost publication or draft evidence.");

        foreach (string action in new[] { "cancel", "discard" })
        {
            bool discard = action == "discard";
            var target = State(discard ? "frozen" : "tail");
            target["elapsed_seconds"] = 7;
            target["completed_checkpoints"] = 2;
            target["unsaved_annotations"] = discard;
            target["active_phases"] = new JsonArray(new JsonObject { ["phase_id"] = "P0001", ["label"] = "Transit" });
            Set(target);
            string prompt = discard ? "Unsaved annotations will be lost" : "P0001 Transit";
            long writes = game.BytesWritten;
            int before = queries;
            await Run(action, 2, "confirmation_required", json: false);
            await Run(action, 2, "confirmation_required", input: new StringReader("yes"));
            foreach (string answer in new[] { "no", "", "\n" })
                await Run(action, 3, "confirmation_declined", json: false, input: new StringReader(answer), prompt: prompt);
            using var interruption = new CancellationTokenSource();
            await Run(action, 9, "user_interrupted", json: false, token: interruption.Token,
                input: new DuringPrompt(interruption.Cancel), prompt: prompt);
            foreach (var (changed, reason) in new[]
            {
                (Snapshot(session, 22, 11, Guid.NewGuid(), owner, "frozen"), "capture_mismatch"),
                (Snapshot(session, 22, 11, capture, null, "frozen"), "manual_control_active"),
                (Snapshot(Guid.NewGuid(), 22), "session_mismatch"),
                (State("writing", 11), "invalid_recorder_state"),
                (target.DeepClone().AsObject(), "state_revision_mismatch")
            })
            {
                Set(target);
                changed["state_revision"] = 11;
                await Run(action, 3, reason, json: false, input: new DuringPrompt(() => Set(changed)), prompt: prompt);
            }
            if (discard)
            {
                Set(target);
                var edited = target.DeepClone().AsObject();
                edited["unsaved_annotations"] = false;
                await Run(action, 3, "state_revision_mismatch", json: false, input: new DuringPrompt(() => Set(edited)), prompt: prompt);
            }
            Check(before == queries && writes == game.BytesWritten && !File.Exists(slot) &&
                client.PendingRequests().Count == 0, "A refusal wrote pending state or submitted a request.");
            Set(target);
            await Run(action, json: false, input: new StringReader("Yes"), prompt: prompt, answer: ReplyFor);
            var released = await Run(action + " --yes", warning: discard ? null : "disk_full", answer: request =>
            {
                var reply = ReplyFor(request);
                if (!discard)
                {
                    reply["result"]!["last_checkpoint_error"] = "disk_full";
                    reply["result"]!["failed_checkpoints"] = 1;
                }
                return reply;
            });
            Check(released["ownership_released"]!.GetValue<bool>() && released["recorder"]!["capture_guid"] == null &&
                released["target"]!["capture_guid"]!.GetValue<Guid>() == capture &&
                released["checkpoints_preserved"]!.GetValue<int>() == 2 && client.PendingRequests().Count == 0,
                "Release lost the target, checkpoint evidence, or cleanup.");
        }
    }
}
