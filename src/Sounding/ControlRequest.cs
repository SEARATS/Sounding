// Sounding · External Control request intake
//
// Purpose
//   Identify and parse requests from the shared slot before recorder admission.
// Responsibilities
//   Preserve exact file contents for slot release and replay, and distinguish a
//   recognizable request with invalid parameters from an unparseable request.
// Threading and performance
//   The file worker parses once and hands the request to the game thread. The
//   caller keeps the supplied bytes unchanged for the lifetime of the request.
// Design references
//   §§09, 13, 52–56, 65, and 73 of the development specification.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Sounding
{
    internal sealed class ControlRequest
    {
        internal readonly byte[] Bytes;
        internal readonly Guid Request, Session, Controller;
        internal readonly Guid? Capture;
        internal readonly long Sequence;
        internal readonly long? Expected;
        internal readonly DateTimeOffset Created, Expires, Received;
        internal readonly string Command;
        internal readonly string? SessionName, Name, ControllerName, Scenario, Label, Category, Note;
        internal readonly PhaseAction Phase;
        internal readonly string? PhaseId;
        internal readonly string? Invalid;
        internal readonly bool Confirmed;
        internal readonly RecordingMode Mode;
        internal readonly CheckpointOptions Checkpoints;
        internal readonly long? DurationSeconds;
        internal readonly bool Interrupted;
        // Intake can attach a destination access failure without changing the request identity.
        internal CaptureStorage? StorageError { get; set; }
        internal readonly OriginalOperation? Original;
        internal bool Observer => Command == "status" || Command == "capabilities" || Command == "recover";

        /// <summary>Matches exact file bytes, including the deadline, parameters, and any compatible additional fields.</summary>
        internal bool SameContents(ControlRequest other) => Bytes.AsSpan().SequenceEqual(other.Bytes);

        // Recover supplies an identity reference without the original command parameters.
        internal sealed class OriginalOperation
        {
            private readonly JsonElement fields;
            internal readonly Guid Request;
            internal readonly Guid? Capture;
            internal readonly string Command;
            internal readonly long Sequence;
            internal readonly DateTimeOffset Expires;

            /// <summary>Validates and copies the five lookup fields, requiring an identity distinct from the query.</summary>
            internal OriginalOperation(JsonElement value, Guid query)
            {
                fields = value.Clone();
                int count = 0;
                foreach (var field in fields.EnumerateObject()) count++;
                if (count != 5) throw new FormatException();
                Request = Identifier(fields, "request_guid");
                Command = fields.GetProperty("command").GetString() ?? throw new FormatException();
                Sequence = fields.GetProperty("sequence").GetInt64();
                Expires = Timestamp(fields, "expires_at");
                if (fields.GetProperty("capture_guid").ValueKind != JsonValueKind.Null)
                    Capture = Identifier(fields, "capture_guid");
                if (Request == query || Sequence <= 0 || (Command == "start") == Capture.HasValue ||
                    (Command != "start" && Command != "mark" && Command != "freeze" && Command != "stop" &&
                        Command != "export" && Command != "finish" && Command != "cancel" && Command != "discard"))
                    throw new FormatException();
            }

            /// <summary>Matches the referenced fields and the querying controller after session validation.</summary>
            internal bool Matches(ControlRequest original, Guid controller) =>
                Request == original.Request && Sequence == original.Sequence && Command == original.Command &&
                Capture == original.Capture && Expires == original.Expires && controller == original.Controller;

            /// <summary>Echoes the original lookup fields as received.</summary>
            internal void Write(Utf8JsonWriter json) => fields.WriteTo(json);
        }

        /// <summary>Reads a required, nonempty GUID.</summary>
        private static Guid Identifier(JsonElement value, string key)
        {
            var id = value.GetProperty(key).GetGuid();
            return id != Guid.Empty ? id : throw new FormatException();
        }

        /// <summary>Reads a timestamp with an explicit offset or UTC designator.</summary>
        private static DateTimeOffset Timestamp(JsonElement root, string key)
        {
            var value = root.GetProperty(key);
            string text = value.GetString() ?? "";
            if (!text.EndsWith("Z", StringComparison.Ordinal) && !(text.Length >= 22 &&
                (text[text.Length - 6] == '+' || text[text.Length - 6] == '-') && text[text.Length - 3] == ':'))
                throw new FormatException();
            return value.GetDateTimeOffset();
        }

        /// <summary>Returns null when the file lacks a recognizable envelope or identity, leaving intake to handle the file.</summary>
        internal static ControlRequest? Parse(byte[] bytes, DateTimeOffset received)
        {
            try
            {
                using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
                return new ControlRequest(bytes, document.RootElement, received);
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException ||
                ex is KeyNotFoundException || ex is JsonException || ex is ArgumentException)
            {
                return null;
            }
        }

        /// <summary>Reads the envelope and records command validation failures for a response when identity is available.</summary>
        private ControlRequest(byte[] bytes, JsonElement root, DateTimeOffset received)
        {
            Bytes = bytes;
            Received = received;
            var keys = new HashSet<string>();
            foreach (var property in root.EnumerateObject())
                if (!keys.Add(property.Name)) throw new FormatException();
            if (root.GetProperty("file_type").GetString() != "sounding.external_control.request")
                throw new FormatException();
            string? schema = root.GetProperty("schema_version").GetString();
            if (schema == null || !schema.StartsWith("1.", StringComparison.Ordinal) ||
                !int.TryParse(schema.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out int minor))
                throw new FormatException();

            Request = Identifier(root, "request_guid");
            Session = Identifier(root, "session_guid");
            Controller = Identifier(root, "controller_guid");
            if (root.GetProperty("capture_guid").ValueKind != JsonValueKind.Null) Capture = Identifier(root, "capture_guid");
            Sequence = root.GetProperty("sequence").GetInt64();
            Command = root.GetProperty("command").GetString() ?? throw new FormatException();
            JsonElement parameters;
            try
            {
                var expected = root.GetProperty("expected_state_revision");
                if (expected.ValueKind != JsonValueKind.Null) Expected = expected.GetInt64();
                Created = Timestamp(root, "created_at");
                Expires = Timestamp(root, "expires_at");
                parameters = root.GetProperty("parameters");
                if (Command == "recover") Original = new OriginalOperation(root.GetProperty("original_request"), Request);
            }
            catch (Exception error) when (error is KeyNotFoundException || error is InvalidOperationException ||
                error is FormatException)
            {
                Invalid = "invalid_parameters";
                return;
            }
            if (parameters.ValueKind != JsonValueKind.Object || Expires <= Created ||
                minor == 0 && keys.Count != (Original == null ? 12 : 13) ||
                Observer == Expected.HasValue || (Observer || Command == "start") && Capture.HasValue)
            {
                Invalid = "invalid_parameters";
                return;
            }

            // Track unconsumed command keys so extra or incompatible parameters can be rejected.
            keys.Clear();
            foreach (var item in parameters.EnumerateObject())
                if (!keys.Add(item.Name)) { Invalid = "invalid_parameters"; return; }
            string? Number(string key)
            {
                if (!keys.Remove(key)) return null;
                var field = parameters.GetProperty(key);
                if (field.ValueKind != JsonValueKind.Number) throw new FormatException();
                return field.GetRawText();
            }
            string? Text(string key, int limit, bool empty = false)
            {
                if (!keys.Remove(key)) return null;
                var field = parameters.GetProperty(key);
                if (field.ValueKind != JsonValueKind.String) throw new FormatException();
                string value = field.GetString()!;
                if (!RecordingText.Valid(value, limit, empty)) throw new FormatException();
                return value;
            }

            try
            {
                switch (Command)
                {
                    case "start":
                        if (!CheckpointOptions.TryParse(Number("checkpoint_interval"), Number("checkpoint_limit"), out Checkpoints))
                            throw new FormatException();
                        SessionName = Text("session_name", 64);
                        Name = Text("name", 64);
                        ControllerName = Text("controller_name", 64);
                        Scenario = Text("scenario", 128);
                        if (Scenario != null && !ScenarioContext.SafeTitle(Scenario)) throw new FormatException();
                        string mode = Text("mode", 32) ?? "continuous";
                        if (Number("duration_seconds") is string duration)
                        {
                            if (mode != "continuous" || !long.TryParse(duration, NumberStyles.None,
                                CultureInfo.InvariantCulture, out long seconds) || seconds < 1)
                                throw new FormatException();
                            DurationSeconds = seconds;
                        }
                        string preset = Text("preset", 32) ?? "baseline";
                        Mode = mode == "continuous" ? RecordingMode.Continuous : RecordingMode.FreezeOnHitch;
                        if (mode != "continuous" && mode != "freeze-on-hitch") Invalid = "invalid_parameters";
                        else if (preset == "discovery" || preset == "focused") Invalid = "preset_unavailable";
                        else if (preset != "baseline") Invalid = "invalid_parameters";
                        break;
                    case "mark":
                        Label = Text("label", 96);
                        Category = Text("category", 32);
                        Note = Text("note", 256, true);
                        if (keys.Remove("begin"))
                        {
                            if (parameters.GetProperty("begin").ValueKind != JsonValueKind.True || Label == null)
                                throw new FormatException();
                            Phase = PhaseAction.Begin;
                        }
                        else if (keys.Remove("end"))
                        {
                            if (parameters.GetProperty("end").ValueKind != JsonValueKind.True || Category != null)
                                throw new FormatException();
                            Phase = PhaseAction.End;
                            if (keys.Remove("phase_id"))
                            {
                                var id = parameters.GetProperty("phase_id");
                                if (id.ValueKind != JsonValueKind.String) throw new FormatException();
                                PhaseId = id.GetString()!;
                                if (PhaseId.Length != 5 || PhaseId[0] != 'P' ||
                                    !int.TryParse(PhaseId.Substring(1), NumberStyles.None,
                                        CultureInfo.InvariantCulture, out int n) || n == 0)
                                    throw new FormatException();
                            }
                        }
                        break;
                    case "cancel": case "discard":
                        Confirmed = keys.Remove("confirmed") &&
                            parameters.GetProperty("confirmed").ValueKind == JsonValueKind.True;
                        if (!Confirmed) Invalid = "invalid_parameters";
                        break;
                    case "stop":
                        if (Text("reason", 32) is string reason)
                        {
                            if (reason != "user_interrupted") throw new FormatException();
                            Interrupted = true;
                        }
                        break;
                    case "freeze": case "export": case "finish":
                    case "status": case "capabilities": case "recover": break;
                    default: Invalid = "unknown_command"; return;
                }
                if (keys.Count != 0) Invalid = "invalid_parameters";
            }
            catch (FormatException) { Invalid = "invalid_parameters"; }
        }

        /// <summary>Writes the submitted identity, including a null target when the request names no existing capture.</summary>
        internal void WriteIdentity(Utf8JsonWriter json)
        {
            json.WriteString("command", Command);
            json.WriteString("request_guid", Request);
            json.WriteString("session_guid", Session);
            json.WriteString("controller_guid", Controller);
            json.WriteNumber("sequence", Sequence);
            json.WriteString("capture_guid", Capture?.ToString("D"));
        }
    }
}
