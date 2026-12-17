// Sounding · External Control peer fixtures
//
// Purpose
//   Exercise the independent library with real files and no game installation.
// Responsibilities
//   Create an isolated installation, realistic handshake, and correlated reply.

using System.Text.Json.Nodes;

namespace Sounding.Client.Tests;

internal static class Fixture
{
    /// <summary>Publishes a peer file without replacing another request, or swaps a session snapshot atomically.</summary>
    internal static void PublishPeer(string path, JsonObject json, bool replace = false)
    {
        string stage = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(stage, json.ToJsonString());
            if (!replace || !File.Exists(path)) File.Move(stage, path);
            else
            {
                // Match the recorder when Windows cannot retire a generation under concurrent reads.
                for (int retry = 0; ; retry++)
                {
                    try { File.Replace(stage, path, null); break; }
                    catch (IOException e) when ((e.HResult & 0xffff) == 1175 && retry < 2)
                    {
                        Thread.Sleep(500 << retry);
                    }
                }
            }
        }
        finally { File.Delete(stage); }
    }

    /// <summary>Creates only the path markers needed for discovery and protocol I/O.</summary>
    internal static Installation Game(string root)
    {
        string managed = Directory.CreateDirectory(Path.Combine(root, "Sea Power_Data", "Managed")).FullName;
        File.WriteAllText(Path.Combine(root, "Sea Power.exe"), "");
        File.WriteAllText(Path.Combine(managed, "Seapower-Scripts.dll"), "");
        Directory.CreateDirectory(Path.Combine(root, "BepInEx", "Sounding", "Control", "Responses"));
        return Installation.Open(root);
    }

    /// <summary>Models a complete session identity and recorder state, including explicit nulls.</summary>
    internal static JsonObject Snapshot(Guid session, long sequence, long revision = 7, Guid? capture = null,
        Guid? controller = null, string state = "idle") => new()
    {
        ["file_type"] = "sounding.external_control.session", ["schema_version"] = "1.0",
        ["session_guid"] = session, ["sounding_version"] = ControlClient.Version,
        ["session_started_at"] = "2026-10-01T12:00:00-05:00", ["observed_at"] = "2026-10-01T12:00:01-05:00",
        ["session_ref"] = "S0001", ["session_name"] = null, ["temporary_numbering"] = false,
        ["capture_guid"] = capture, ["capture_ref"] = capture == null ? null : "S0001-C0001",
        ["capture_name"] = null, ["owner"] = capture == null ? null : controller == null ? "manual" : "external",
        ["controller_guid"] = controller, ["controller_name"] = null, ["ready"] = true,
        ["readiness_reason"] = null, ["external_control_enabled"] = true, ["saved_enabled"] = true,
        ["launch_override"] = null, ["recording"] = state is "armed" or "tail", ["can_arm"] = state == "idle",
        ["recorder_state"] = state, ["state_revision"] = revision, ["next_sequence"] = sequence,
        ["last_completion"] = null, ["pending_operation"] = null,
        ["capabilities"] = new JsonObject
        {
            ["commands"] = new JsonArray("status", "capabilities", "start", "mark", "freeze", "export", "finish", "recover"),
            ["keel_version"] = "0.9.0", ["capture_schema"] = "1.1"
        }
    };

    /// <summary>Constructs all nineteen common reply fields independently of the client's encoder.</summary>
    internal static JsonObject Reply(JsonObject request, string outcome = "succeeded", string? reason = null)
    {
        var reply = new JsonObject
        {
            ["file_type"] = "sounding.external_control.response", ["schema_version"] = "1.0",
            ["recorder_state"] = "idle", ["state_revision"] = 9L, ["responded_at"] = DateTimeOffset.Now,
            ["outcome"] = outcome, ["reason_code"] = reason, ["message"] = "Fixture result.",
            ["recovery_required"] = outcome == "unconfirmed", ["guidance"] = null,
            ["warnings"] = new JsonArray(), ["errors"] = new JsonArray(), ["result"] = new JsonObject()
        };
        foreach (string key in new[] { "session_guid", "request_guid", "controller_guid", "sequence", "capture_guid", "command" })
            reply[key] = request[key]?.DeepClone();
        string? command = request["command"]?.ToString();
        if (outcome == "succeeded" && command is "start" or "mark" or "stop" or "finish" or "freeze" or "cancel" or "discard" or "export")
        {
            reply["recorder_state"] = command switch
            {
                "finish" or "cancel" or "discard" => "idle", "stop" or "export" => "frozen",
                "freeze" => "tail", _ => "armed"
            };
            var result = reply["result"]!.AsObject();
            result["session_guid"] = request["session_guid"]!.DeepClone();
            result["capture_guid"] = request["capture_guid"]?.DeepClone() ?? JsonValue.Create(Guid.NewGuid());
            if (command is "start" or "freeze" or "export") result["controller_guid"] = request["controller_guid"]!.DeepClone();
            if (command == "mark") result["marker_ref"] = "M0001";
            if (command is "stop" or "export") result["destination"] = "Sounding/Captures/S0001/S0001-C0001.zip";
            if (command == "export")
            {
                result["format"] = "zip";
                result["checksums_generated"] = true;
            }
            if (command is "cancel" or "discard")
            {
                result["ownership_released"] = true;
                result["publication"] = "unpublished";
            }
        }
        return reply;
    }

    /// <summary>Stops with the violated contract and no machine-specific file contents.</summary>
    internal static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
