using System;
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
        private readonly ControlSnapshot? released;
        private readonly int? native;

        internal ControlReply(ControlRequest request, ControlSnapshot snapshot, string message,
            string outcome = "succeeded", string? reason = null, string? guidance = null,
            Bookmark? bookmark = null, ControlSnapshot? released = null, int? native = null)
        {
            Request = request;
            Snapshot = snapshot;
            this.message = message;
            this.outcome = outcome;
            this.reason = reason;
            this.guidance = guidance;
            this.bookmark = bookmark;
            this.released = released;
            this.native = native;
        }

        internal void Summary(Utf8JsonWriter json)
        {
            Request.WriteIdentity(json);
            json.WriteString("responded_at", responded);
            json.WriteString("recorder_state", Snapshot.State);
            json.WriteNumber("state_revision", Snapshot.Revision);
            json.WriteString("outcome", outcome);
            json.WriteString("reason_code", reason);
        }

        internal byte[] Encode(ControlSettings settings, string keel, string game, string unity,
            long next, ControlRequest? pending, ControlReply? last)
        {
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer))
            {
                json.WriteStartObject();
                json.WriteString("file_type", "sounding.external_control.response");
                json.WriteString("schema_version", "1.0");
                Summary(json);
                json.WriteString("message", message);
                json.WriteString("guidance", guidance);
                json.WriteBoolean("recovery_required", false);
                json.WriteStartArray("warnings");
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
                    json.WriteStartObject("native");
                    json.WriteNumber("hresult", native.Value);
                    json.WriteEndObject();
                    json.WriteEndObject();
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteStartObject("result");
                if (reason == "state_revision_mismatch" && Request.Expected.HasValue)
                    json.WriteNumber("expected_state_revision", Request.Expected.Value);
                if (released != null) released.Target(json);
                else if (bookmark.HasValue)
                {
                    var mark = bookmark.Value;
                    Snapshot.Target(json);
                    json.WriteString("marker_ref", mark.Reference);
                    json.WriteString("label", mark.Label);
                    json.WriteString("category", mark.Category);
                    json.WriteString("note", mark.Note);
                    json.WriteString("created_at", mark.Created);
                    json.WriteString("received_at", mark.Received);
                    json.WriteString("applied_at", mark.Applied);
                    json.WriteNumber("elapsed_seconds", mark.Elapsed);
                }
                else if (Request.Observer && outcome == "succeeded")
                    Snapshot.Write(json, settings, keel, game, unity, next, pending, last, detailed: true);
                else if (outcome == "succeeded" || Request.Command == "stop" && outcome == "failed")
                    Snapshot.Recording(json);
                json.WriteEndObject();
                json.WriteEndObject();
            }
            return buffer.ToArray();
        }
    }
}
