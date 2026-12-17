// Sounding · External Control wire format
//
// Purpose
//   Interpret the same session and response documents as the in-game recorder.
// Responsibilities
//   Reject ambiguous JSON, validate required fields across compatible minor versions,
//   and correlate replies with the original request before consuming them.
// Design references
//   §§06, 61, 66, 71, 73–74, and 90 of the development specification.

using System.Globalization;
using System.Text.Json;

namespace Sounding.Client;

internal static class Wire
{
    internal const int MaxBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Strict = new() { AllowDuplicateProperties = false, MaxDepth = 32 };

    /// <summary>Rejects missing, ambiguous, or malformed data before exposing a document.</summary>
    internal static JsonElement Parse(byte[] bytes) => JsonSerializer.Deserialize<JsonElement>(bytes, Strict);

    /// <summary>Requires the expected protocol family and numeric major and minor components.</summary>
    internal static void Header(JsonElement data, string type, string family = "external_control")
    {
        Require(data.GetProperty("file_type").GetString() == $"sounding.{family}.{type}");
        var parts = data.GetProperty("schema_version").GetString()?.Split('.');
        if (parts is not [var major, var minor] ||
            !int.TryParse(major, NumberStyles.None, CultureInfo.InvariantCulture, out int version) ||
            !int.TryParse(minor, NumberStyles.None, CultureInfo.InvariantCulture, out _)) throw new FormatException();
        if (version != 1) throw new ClientException("protocol_incompatible", "The protocol major version is unsupported.");
    }

    /// <summary>Distinguishes an explicit null from an empty or absent identifier.</summary>
    internal static Guid? OptionalId(JsonElement data, string name)
    {
        var value = data.GetProperty(name);
        if (value.ValueKind == JsonValueKind.Null) return null;
        var id = value.GetGuid();
        return id != Guid.Empty ? id : throw new FormatException();
    }

    /// <summary>Requires a real timestamp with an explicit UTC offset.</summary>
    internal static void Timestamp(JsonElement data, string name)
    {
        var element = data.GetProperty(name);
        string value = element.GetString() ?? "";
        Require(element.TryGetDateTimeOffset(out _) && (value.EndsWith('Z') ||
            value.Length >= 22 && value[^6] is '+' or '-' && value[^3] == ':'));
    }

    /// <summary>Validates canonical, positive session and capture numbers with at least four digits.</summary>
    private static bool Number(string text) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long value) &&
        value > 0 && text == value.ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>Checks state-dependent ownership, numbering, and the session-wide protocol cursor.</summary>
    internal static SessionSnapshot Session(JsonElement data)
    {
        Header(data, "session");
        Require(Version.TryParse(data.GetProperty("sounding_version").GetString(), out var product) && product.Revision >= 0);
        Timestamp(data, "session_started_at");
        Timestamp(data, "observed_at");
        var snapshot = new SessionSnapshot(data);
        Require(snapshot.SessionId != Guid.Empty && snapshot.NextSequence > 0 && snapshot.Revision > 0);
        State(data);
        foreach (string key in new[] { "session_name", "capture_name", "readiness_reason", "launch_override", "controller_name" })
            _ = data.GetProperty(key).GetString();
        _ = data.GetProperty("saved_enabled").GetBoolean();
        string? session = data.GetProperty("session_ref").GetString();
        string? capture = data.GetProperty("capture_ref").GetString();
        bool temporary = data.GetProperty("temporary_numbering").GetBoolean();
        Require(temporary ? session == "TMP-" + snapshot.SessionId.ToString("N")[..12].ToUpperInvariant() :
            session == null || session.StartsWith('S') && Number(session[1..]));
        bool idle = snapshot.State == "idle";
        Require((!data.GetProperty("can_arm").GetBoolean() || idle) &&
            data.GetProperty("recording").GetBoolean() == (snapshot.State is "armed" or "tail"));
        if (idle)
            Require(snapshot.CaptureId == null && capture == null && snapshot.Owner == null && snapshot.ControllerId == null);
        else
        {
            Require(session != null && capture != null && snapshot.CaptureId.HasValue &&
                capture.StartsWith(session + "-C", StringComparison.Ordinal) && Number(capture[(session.Length + 2)..]));
            Require(snapshot.Owner == "external" && snapshot.ControllerId.HasValue ||
                    snapshot.Owner == "manual" && !snapshot.ControllerId.HasValue);
        }
        var capabilities = data.GetProperty("capabilities");
        Require(Version.TryParse(capabilities.GetProperty("keel_version").GetString(), out _) &&
                Version.TryParse(capabilities.GetProperty("capture_schema").GetString(), out _));
        foreach (var command in capabilities.GetProperty("commands").EnumerateArray())
            Require(!string.IsNullOrWhiteSpace(command.GetString()));
        foreach (string name in new[] { "pending_operation", "last_completion" })
        {
            var progress = data.GetProperty(name);
            if (progress.ValueKind == JsonValueKind.Null) continue;
            Identity(progress);
            Require(progress.GetProperty("session_guid").GetGuid() == snapshot.SessionId);
            if (name == "last_completion") Outcome(progress);
        }
        return snapshot;
    }

    /// <summary>Checks the six identity fields before comparing them with a particular delivery.</summary>
    private static void Identity(JsonElement data)
    {
        Require(OptionalId(data, "session_guid") != null && OptionalId(data, "controller_guid") != null &&
            OptionalId(data, "request_guid") != null && data.GetProperty("sequence").GetInt64() > 0 &&
            !string.IsNullOrWhiteSpace(data.GetProperty("command").GetString()));
        _ = OptionalId(data, "capture_guid");
    }

    /// <summary>Matches every echoed field, including a null Start target even after allocation.</summary>
    internal static bool Matches(JsonElement actual, JsonElement request) =>
        actual.GetProperty("request_guid").GetGuid() == request.GetProperty("request_guid").GetGuid() &&
        actual.GetProperty("session_guid").GetGuid() == request.GetProperty("session_guid").GetGuid() &&
        actual.GetProperty("controller_guid").GetGuid() == request.GetProperty("controller_guid").GetGuid() &&
        actual.GetProperty("sequence").GetInt64() == request.GetProperty("sequence").GetInt64() &&
        actual.GetProperty("command").GetString() == request.GetProperty("command").GetString() &&
        OptionalId(actual, "capture_guid") == OptionalId(request, "capture_guid");

    /// <summary>Requires a known state and a positive eligibility revision.</summary>
    private static void State(JsonElement data) =>
        Require(data.GetProperty("recorder_state").GetString() is "idle" or "armed" or "tail" or "frozen" or "writing" or "closing" &&
            data.GetProperty("state_revision").GetInt64() > 0);

    /// <summary>Checks saved replay evidence using the live session rules.</summary>
    internal static void Completion(JsonElement data)
    {
        Identity(data);
        Outcome(data);
    }

    /// <summary>Checks the completion summary shared by replies and snapshot progress.</summary>
    private static void Outcome(JsonElement data)
    {
        State(data);
        Timestamp(data, "responded_at");
        string? reason = data.GetProperty("reason_code").GetString();
        Require(data.GetProperty("outcome").GetString() switch
        {
            "succeeded" => reason == null,
            "failed" or "rejected" or "busy" or "expired" or "unconfirmed" or "in_progress" => !string.IsNullOrWhiteSpace(reason),
            _ => false
        });
    }

    /// <summary>Validates the common envelope and preserves command data and nested diagnostics intact.</summary>
    internal static bool Reply(JsonElement data, JsonElement request)
    {
        Header(data, "response");
        Identity(data);
        if (!Matches(data, request)) return false;
        Outcome(data);
        Require(!string.IsNullOrWhiteSpace(data.GetProperty("message").GetString()) &&
            !data.TryGetProperty("exit_code", out _) && !data.TryGetProperty("cli_exit_code", out _));
        _ = data.GetProperty("guidance").GetString();
        _ = data.GetProperty("recovery_required").GetBoolean();
        foreach (string key in new[] { "warnings", "errors" })
            foreach (var item in data.GetProperty(key).EnumerateArray())
            {
                Require(!string.IsNullOrWhiteSpace(item.GetProperty("code").GetString()) &&
                    !string.IsNullOrWhiteSpace(item.GetProperty("message").GetString()) &&
                    item.GetProperty("details").ValueKind == JsonValueKind.Object);
                _ = item.GetProperty("source").GetString();
                _ = item.GetProperty("guidance").GetString();
            }
        var result = data.GetProperty("result");
        Require(result.ValueKind == JsonValueKind.Object);
        string? command = request.GetProperty("command").GetString();
        if (data.GetProperty("outcome").GetString() == "succeeded")
        {
            if (command is "status" or "capabilities")
                Require(Session(result).SessionId == request.GetProperty("session_guid").GetGuid());
            if (command is "start" or "mark" or "stop" or "finish" or "freeze" or "cancel" or "discard" or "export")
            {
                // Validate the affected recording before consuming a reply or retiring its pending record.
                var capture = OptionalId(result, "capture_guid");
                string? state = data.GetProperty("recorder_state").GetString();
                Require(OptionalId(result, "session_guid") == OptionalId(request, "session_guid") &&
                    capture.HasValue && (command == "start" || capture == OptionalId(request, "capture_guid")));
                Require(command switch
                {
                    "start" => state == "armed" && OptionalId(result, "controller_guid") == OptionalId(request, "controller_guid"),
                    "mark" => state is "armed" or "tail" && !string.IsNullOrWhiteSpace(result.GetProperty("marker_ref").GetString()),
                    "freeze" => state is "tail" or "frozen" &&
                        OptionalId(result, "controller_guid") == OptionalId(request, "controller_guid"),
                    "cancel" or "discard" => state == "idle" && result.GetProperty("ownership_released").GetBoolean() &&
                        (command == "cancel" ? result.GetProperty("publication").GetString() == "unpublished" :
                            result.GetProperty("publication").GetString() is "unpublished" or "failed" or "published"),
                    "export" => state == "frozen" &&
                        !string.IsNullOrWhiteSpace(result.GetProperty("destination").GetString()) &&
                        result.GetProperty("format").GetString() is "zip" or "directory" && result.GetProperty("checksums_generated").GetBoolean(),
                    "stop" => state == "frozen" && !string.IsNullOrWhiteSpace(result.GetProperty("destination").GetString()),
                    _ => state == "idle"
                });
            }
        }
        if (command == "recover")
        {
            Require(JsonElement.DeepEquals(request.GetProperty("original_request"), data.GetProperty("original_request")));
            var original = data.GetProperty("original_result");
            string? source = data.GetProperty("recovery_source").GetString();
            if (source is "sequence_evidence" or "active_request")
            {
                Require(original.GetProperty("reason_code").GetString() ==
                    (source == "active_request" ? "operation_in_progress" : "request_expired") &&
                    !string.IsNullOrWhiteSpace(original.GetProperty("message").GetString()) &&
                    original.GetProperty("result").ValueKind == JsonValueKind.Object);
                _ = original.GetProperty("guidance").GetString();
            }
            Require(source switch
            {
                "none" => original.ValueKind == JsonValueKind.Null,
                "active_request" => original.GetProperty("outcome").GetString() == "in_progress",
                "sequence_evidence" => original.GetProperty("outcome").GetString() == "expired",
                "retained_result" => Reply(original, OriginalIdentity(request)),
                _ => false
            });
        }
        return true;
    }

    /// <summary>Reconstructs the original mutation's identity independently of the lookup's new sequence.</summary>
    private static JsonElement OriginalIdentity(JsonElement query)
    {
        var original = query.GetProperty("original_request");
        return JsonSerializer.SerializeToElement(new
        {
            session_guid = query.GetProperty("session_guid"), controller_guid = query.GetProperty("controller_guid"),
            command = original.GetProperty("command"), sequence = original.GetProperty("sequence"),
            capture_guid = original.GetProperty("capture_guid"), request_guid = original.GetProperty("request_guid")
        });
    }

    /// <summary>Signals invalid wire data without including private file contents.</summary>
    private static void Require(bool condition)
    {
        if (!condition) throw new FormatException();
    }
}
