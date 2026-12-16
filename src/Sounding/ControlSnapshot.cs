using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Sounding
{
    internal sealed class ControlSettings
    {
        internal bool Saved { get; }
        internal bool Enabled { get; }
        internal string? Override { get; }

        internal ControlSettings(bool saved, string[] arguments)
        {
            Saved = saved;
            bool on = Array.IndexOf(arguments, "--sounding-external-control") >= 0;
            bool off = Array.IndexOf(arguments, "--sounding-no-external-control") >= 0;
            Override = off ? on ? "conflict" : "disable" : on ? "enable" : null;
            Enabled = !off && (on || saved);
        }
    }

    // Take only immutable values across the worker boundary. No Unity, loader, or history reads there.
    internal sealed class ControlSnapshot
    {
        private const string FileType = "sounding.external_control.session";
        private readonly Guid sessionId;
        private readonly DateTimeOffset start;
        private readonly DateTimeOffset observed = DateTimeOffset.Now;
        private readonly string? sessionRef, captureRef;
        private readonly bool temporary;
        private readonly Guid? captureId;
        private readonly CaptureState state;
        internal long Revision { get; }

        internal ControlSnapshot(CaptureSession session, long revision)
        {
            sessionId = session.Id;
            sessionRef = session.SessionRef;
            temporary = session.IsTemporary;
            start = session.Clock.UtcAnchor.ToLocalTime();
            captureId = session.CaptureId;
            captureRef = session.CaptureRef;
            state = session.State;
            Revision = revision;
        }

        internal bool Matches(CaptureSession session) =>
            state == session.State && captureId == session.CaptureId && sessionRef == session.SessionRef;

        internal byte[] Encode(ControlSettings settings, string keel, string game, string unity)
        {
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer))
            {
                json.WriteStartObject();
                json.WriteString("file_type", FileType);
                json.WriteString("schema_version", "1.0");
                json.WriteString("sounding_version", ProductVersion.Value);
                json.WriteString("session_started_at", start);
                json.WriteString("observed_at", observed);
                json.WriteString("session_guid", sessionId);
                json.WriteString("session_ref", sessionRef);
                json.WriteNull("session_name");
                json.WriteString("capture_guid", captureId?.ToString("D"));
                json.WriteString("capture_ref", captureRef);
                json.WriteNull("capture_name");
                json.WriteBoolean("temporary_numbering", temporary);
                json.WriteString("recorder_state", state.ToString().ToLowerInvariant());
                json.WriteNumber("state_revision", Revision);
                json.WriteString("owner", captureId.HasValue ? "manual" : null);
                json.WriteNull("controller_guid");
                json.WriteBoolean("recording", state == CaptureState.Armed || state == CaptureState.Tail);
                json.WriteBoolean("can_arm", state == CaptureState.Idle);
                json.WriteBoolean("ready", false);
                json.WriteString("readiness_reason", "commands_unsupported");
                json.WriteBoolean("external_control_enabled", settings.Enabled);
                json.WriteBoolean("saved_enabled", settings.Saved);
                json.WriteString("launch_override", settings.Override);
                json.WriteNumber("next_sequence", 1);
                json.WriteNull("pending_operation");
                json.WriteNull("last_completion");
                json.WriteStartObject("capabilities");
                json.WriteString("keel_version", keel);
                json.WriteString("game_version", game);
                json.WriteString("unity_version", unity);
                json.WriteString("capture_schema", "1.1");
                json.WriteBoolean("manual_control", true);
                json.WriteString("manual_mode", "freeze_on_hitch");
                json.WriteStartArray("commands");
                json.WriteEndArray();
                json.WriteString("measurement_state", "unverified");
                json.WriteString("measurement_reason", "snapshot_has_no_provider_evidence");
                json.WriteEndObject();
                json.WriteEndObject();
            }
            return buffer.ToArray();
        }

        // Only a recognizable complete snapshot may be replaced on a new enable. A header alone is insufficient.
        internal static bool CanReplace(byte[] bytes)
        {
            try
            {
                using var doc = JsonDocument.Parse(bytes);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return false;
                var keys = new HashSet<string>();
                foreach (var item in root.EnumerateObject())
                    if (!keys.Add(item.Name)) return false;

                JsonElement Field(string key) => root.GetProperty(key);
                string? Text(string key) => Field(key).GetString();
                bool Id(string key) => Guid.TryParseExact(Text(key), "D", out var id) && id != Guid.Empty;
                bool NullableString(string key) => Field(key).ValueKind == JsonValueKind.Null ||
                    Field(key).ValueKind == JsonValueKind.String;

                // A newer minor can be read by clients. Replacing it here would drop unknown session data.
                if (Text("file_type") != FileType || Text("schema_version") != "1.0" ||
                    !Version.TryParse(Text("sounding_version"), out var version) || version.Revision < 0 || !Id("session_guid") ||
                    !Field("observed_at").TryGetDateTimeOffset(out _) ||
                    !Field("session_started_at").TryGetDateTimeOffset(out _) ||
                    !NullableString("session_name") || !NullableString("capture_name") ||
                    !Field("state_revision").TryGetInt64(out long revision) || revision < 1 ||
                    !Field("next_sequence").TryGetInt64(out long sequence) || sequence < 1 ||
                    !Field("external_control_enabled").GetBoolean() ||
                    !NullableString("controller_guid") || !NullableString("readiness_reason") ||
                    !NullableString("launch_override")) return false;
                foreach (string key in new[] { "pending_operation", "last_completion" })
                    if (Field(key).ValueKind != JsonValueKind.Null && Field(key).ValueKind != JsonValueKind.Object) return false;
                var capabilities = Field("capabilities");
                if (capabilities.GetProperty("commands").ValueKind != JsonValueKind.Array ||
                    !Version.TryParse(capabilities.GetProperty("keel_version").GetString(), out _) ||
                    !Version.TryParse(capabilities.GetProperty("capture_schema").GetString(), out _)) return false;
                _ = Field("ready").GetBoolean();
                _ = Field("saved_enabled").GetBoolean();
                string? state = Text("recorder_state");
                string? session = Text("session_ref");
                if (Field("can_arm").GetBoolean() != (state == "idle") ||
                    Field("recording").GetBoolean() != (state == "armed" || state == "tail") ||
                    Field("temporary_numbering").GetBoolean() != (session?.StartsWith("TMP-", StringComparison.Ordinal) == true) ||
                    (session != null && !ValidSession(session, Field("session_guid").GetGuid()))) return false;
                if (state == "idle")
                    return Text("capture_guid") == null && Text("capture_ref") == null && Text("owner") == null && Text("controller_guid") == null;
                if (state != "armed" && state != "tail" && state != "frozen" && state != "writing" && state != "closing")
                    return false;
                string? capture = Text("capture_ref");
                return session != null && Id("capture_guid") && capture != null &&
                    capture.StartsWith(session + "-C", StringComparison.Ordinal) && Number(capture.Substring(session.Length + 2)) &&
                    (Text("owner") == "manual" || Text("owner") == "external");
            }
            catch (Exception error) when (error is JsonException || error is InvalidOperationException ||
                error is KeyNotFoundException || error is FormatException) { return false; }
        }

        private static bool ValidSession(string reference, Guid id) =>
            reference == "TMP-" + id.ToString("N").Substring(0, 12).ToUpperInvariant() ||
            reference.StartsWith("S", StringComparison.Ordinal) && Number(reference.Substring(1));

        private static bool Number(string digits) =>
            long.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out long n) && n > 0 && digits == n.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
    }
}
