// Sounding · External Control replies
//
// Purpose
//   Preserve the outcome and recorder observation associated with a request.
// Responsibilities
//   Encode command results and recovery evidence, and recognize response files
//   eligible for housekeeping.
// Design references
//   §§09, 13, 64, 66, 90, and 91 of the development specification.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Sounding
{
    internal sealed class ControlReply
    {
        internal readonly ControlRequest Request;
        internal readonly ControlSnapshot Snapshot;
        private readonly DateTimeOffset responded = DateTimeOffset.Now;
        private readonly string outcome, message;
        private readonly string? reason, guidance;
        private readonly Bookmark? bookmark;
        private readonly PhaseStart? phase;
        private readonly ControlSnapshot? released;
        private readonly double? cancelledDuration;
        private readonly int? native;
        private readonly string? source;
        private readonly ControlReply? original;
        private readonly string? inferred;
        private OutcomeWarning? warning;

        /// <summary>Adds a warning on a copy, preserving the original response time and recorder observation.</summary>
        internal ControlReply WithWarning(OutcomeWarning? value)
        {
            if (value == null) return this;
            var copy = (ControlReply)MemberwiseClone();
            copy.warning = value;
            return copy;
        }

        /// <summary>Captures an outcome and its observation, with optional command results or recovery evidence.</summary>
        internal ControlReply(ControlRequest request, ControlSnapshot snapshot, string message,
            string outcome = "succeeded", string? reason = null, string? guidance = null,
            Bookmark? bookmark = null, ControlSnapshot? released = null, int? native = null,
            string? source = null, ControlReply? original = null, string? inferred = null, double? cancelledDuration = null,
            PhaseStart? phase = null)
        {
            Request = request;
            Snapshot = snapshot;
            this.message = message;
            this.outcome = outcome;
            this.reason = reason;
            this.guidance = guidance;
            this.bookmark = bookmark;
            this.phase = phase;
            this.released = released;
            this.cancelledDuration = cancelledDuration;
            this.native = native;
            this.source = source;
            this.original = original;
            this.inferred = inferred;
        }

        /// <summary>Writes the request identity and outcome fields shared by replies and the last completion summary.</summary>
        internal void Summary(Utf8JsonWriter json)
        {
            Request.WriteIdentity(json);
            json.WriteString("responded_at", responded);
            json.WriteString("recorder_state", Snapshot.State);
            json.WriteNumber("state_revision", Snapshot.Revision);
            json.WriteString("outcome", outcome);
            json.WriteString("reason_code", reason);
        }

        /// <summary>Serializes the saved outcome, using the supplied protocol progress for a live observer result.</summary>
        internal byte[] Encode(ControlSettings settings, string keel, string game, string unity,
            long next, ControlRequest? pending, ControlReply? last)
        {
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer))
                Write(json, settings, keel, game, unity, next, pending, last);
            return buffer.ToArray();
        }

        /// <summary>Reports the Windows player's original HRESULT, including when the player runs under Proton.</summary>
        internal static void WriteNative(Utf8JsonWriter json, int hresult)
        {
            json.WriteStartObject("native");
            json.WriteString("platform", "windows");
            json.WriteString("domain", "hresult");
            json.WriteNumber("code", hresult);
            json.WriteNull("name");
            json.WriteString("process", "sea_power");
            json.WriteEndObject();
        }

        /// <summary>Writes the response envelope and the result fields appropriate to the command and outcome.</summary>
        private void Write(Utf8JsonWriter json, ControlSettings settings, string keel, string game, string unity,
            long next, ControlRequest? pending, ControlReply? last)
        {
            json.WriteStartObject();
            json.WriteString("file_type", "sounding.external_control.response");
            json.WriteString("schema_version", "1.0");
            Summary(json);
            json.WriteString("message", message);
            json.WriteString("guidance", guidance);
            json.WriteBoolean("recovery_required", outcome == "unconfirmed" || inferred == "in_progress");
            json.WriteStartArray("warnings");
            warning?.Write(json);
            if (outcome == "succeeded" && Request.Command == "start" && Snapshot.MeasurementWarning)
            {
                json.WriteStartObject();
                json.WriteString("code", "measurement_limited");
                json.WriteString("source", "recorder");
                json.WriteString("message", "Some optional measurements are unavailable or unverified.");
                json.WriteString("guidance", "Check the provider details before interpreting measurements.");
                json.WriteStartObject("details");
                json.WriteEndObject();
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("errors");
            if (native.HasValue)
            {
                json.WriteStartObject();
                json.WriteString("code", reason);
                json.WriteString("source", "recorder");
                json.WriteString("message", message);
                json.WriteString("guidance", guidance);
                json.WriteStartObject("details");
                WriteNative(json, native.Value);
                json.WriteEndObject();
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartObject("result");
            if (reason == "state_revision_mismatch" && Request.Expected.HasValue)
                json.WriteNumber("expected_state_revision", Request.Expected.Value);
            if (released != null)
            {
                if (Request.Command == "finish") released.Target(json);
                else released.Released(json, cancelledDuration);
            }
            else if (bookmark.HasValue)
            {
                var mark = bookmark.Value;
                Snapshot.Target(json);
                if (phase.HasValue)
                {
                    ControlSnapshot.PhaseIdentity(json, phase.Value);
                    json.WriteString("phase_action", Request.Phase == PhaseAction.Begin ? "begin" : "end");
                }
                json.WriteNumber("segment", mark.Segment);
                json.WriteString("origin", mark.Origin);
                json.WriteString("mission_status", mark.Context);
                if (mark.Frame.HasValue) json.WriteNumber("frame", mark.Frame.Value);
                else json.WriteNull("frame");
                if (mark.Mission.HasValue) json.WriteNumber("mission_seconds", mark.Mission.Value);
                else json.WriteNull("mission_seconds");
                if (mark.Compression.HasValue) json.WriteNumber("requested_compression", mark.Compression.Value);
                else json.WriteNull("requested_compression");
                json.WriteString("marker_ref", mark.Reference);
                json.WriteString("label", mark.Label);
                json.WriteString("category", mark.Category);
                json.WriteString("note", mark.Note);
                json.WriteString("created_at", mark.Created);
                json.WriteString("received_at", mark.Received);
                json.WriteString("applied_at", mark.Applied);
                json.WriteNumber("elapsed_seconds", mark.Elapsed);
            }
            else if (Request.Observer && Request.Original == null && outcome == "succeeded")
                Snapshot.Write(json, settings, keel, game, unity, next, pending, last, detailed: true);
            else if (!Request.Observer && (outcome == "succeeded" ||
                (Request.Command == "stop" || Request.Command == "export") && outcome == "failed"))
            {
                Snapshot.Recording(json);
                if (Request.Command == "start") Snapshot.StartCoverage(json);
                if (Request.Command == "freeze" || Request.Command == "export" || Request.Command == "stop")
                    Snapshot.Coverage(json);
                if (Request.Command == "export" || Request.Command == "stop")
                {
                    json.WriteString("format", Snapshot.Format == CaptureFormat.Compressed ? "zip" : "directory");
                    json.WriteBoolean("checksums_generated", outcome == "succeeded");
                }
            }
            json.WriteEndObject();
            if (Request.Command == "recover")
            {
                // The envelope reports the lookup. The nested result describes the original mutation.
                json.WritePropertyName("original_request");
                if (Request.Original == null) json.WriteNullValue();
                else Request.Original.Write(json);
                json.WriteString("recovery_source", source ?? "none");
                json.WritePropertyName("original_result");
                if (original != null) original.Write(json, settings, keel, game, unity, next, pending, last);
                else if (inferred == null) json.WriteNullValue();
                else
                {
                    bool active = inferred == "in_progress";
                    json.WriteStartObject();
                    json.WriteString("outcome", inferred);
                    json.WriteString("reason_code", active ? "operation_in_progress" : "request_expired");
                    json.WriteString("message", active ? "The operation is still running." : "The sequence was unused at expiry.");
                    json.WriteString("guidance", active ? "Check again after completion." : "Check current status before a new request.");
                    json.WriteStartObject("result");
                    json.WriteEndObject();
                    json.WriteEndObject();
                }
            }
            json.WriteEndObject();
        }

        /// <summary>Checks the schema 1.0 envelope for housekeeping and matches the file's request GUID when supplied.</summary>
        internal static bool Valid(byte[] bytes, Guid? id)
        {
            try
            {
                using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
                var root = document.RootElement;
                var keys = new HashSet<string>();
                foreach (var item in root.EnumerateObject())
                    if (!keys.Add(item.Name)) return false;
                JsonElement Field(string key) => root.GetProperty(key);
                string? Text(string key) => Field(key).GetString();
                Guid request = Field("request_guid").GetGuid();
                string? command = Text("command");
                if (Text("file_type") != "sounding.external_control.response" || Text("schema_version") != "1.0" ||
                    request == Guid.Empty || (id.HasValue && id.Value != request) ||
                    Field("session_guid").GetGuid() == Guid.Empty || Field("controller_guid").GetGuid() == Guid.Empty ||
                    (Field("capture_guid").ValueKind != JsonValueKind.Null && Field("capture_guid").GetGuid() == Guid.Empty) ||
                    Field("sequence").GetInt64() <= 0 || !Field("responded_at").TryGetDateTimeOffset(out _) ||
                    string.IsNullOrWhiteSpace(command) || string.IsNullOrWhiteSpace(Text("message")) ||
                    string.IsNullOrWhiteSpace(Text("recorder_state")) || Field("state_revision").GetInt64() < 1 ||
                    Field("warnings").ValueKind != JsonValueKind.Array || Field("errors").ValueKind != JsonValueKind.Array ||
                    Field("result").ValueKind != JsonValueKind.Object) return false;
                _ = Field("recovery_required").GetBoolean();
                _ = Text("guidance");
                string? reason = Text("reason_code");
                switch (Text("outcome"))
                {
                    case "succeeded": if (reason != null) return false; break;
                    case "failed": case "busy": case "rejected": case "expired": case "unconfirmed": case "in_progress":
                        if (string.IsNullOrWhiteSpace(reason)) return false;
                        break;
                    default: return false;
                }
                if (command != "recover") return keys.Count == 19;
                return keys.Count == 22 && Text("recovery_source") != null &&
                    ObjectOrNull(Field("original_request")) && ObjectOrNull(Field("original_result"));
            }
            catch (Exception error) when (error is JsonException || error is InvalidOperationException ||
                error is FormatException || error is KeyNotFoundException || error is ArgumentException)
            {
                return false;
            }
        }

        /// <summary>Accepts the two wire shapes for optional recovery objects.</summary>
        private static bool ObjectOrNull(JsonElement field) =>
            field.ValueKind == JsonValueKind.Object || field.ValueKind == JsonValueKind.Null;

        /// <summary>Reports a retained or inferred original outcome, or an unconfirmed lookup when evidence is missing or conflicting.</summary>
        internal static ControlReply Lookup(ControlRequest query, ControlSnapshot snapshot, string source,
            ControlReply? retained = null, string? inferred = null, string? unknown = null)
        {
            if (unknown != null)
                return new ControlReply(query, snapshot, "The original outcome cannot be established.", "unconfirmed",
                    unknown, "Keep the pending request and check the original response.", source: "none");
            return new ControlReply(query, snapshot, "Original operation located.", source: source,
                original: retained, inferred: inferred);
        }
    }
}
