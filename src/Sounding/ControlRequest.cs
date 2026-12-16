using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace Sounding
{
    // Parsed and validated once on the intake worker. Leave unrecognizable files in place.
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
        internal Exception? StorageError { get; set; }
        internal readonly OriginalOperation? Original;
        internal bool Observer => Command == "status" || Command == "capabilities" || Command == "recover";

        // Automatic retries resubmit the immutable file, including its original deadline,
        // parameters, target, revision, and any compatible additional fields.
        internal bool SameContents(ControlRequest other) => Bytes.AsSpan().SequenceEqual(other.Bytes);

        internal sealed class OriginalOperation
        {
            private readonly JsonElement fields;
            internal readonly Guid Request;
            internal readonly Guid? Capture;
            internal readonly string Command;
            internal readonly long Sequence;
            internal readonly DateTimeOffset Expires;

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

            internal bool Matches(ControlRequest original, Guid controller) =>
                Request == original.Request && Sequence == original.Sequence && Command == original.Command &&
                Capture == original.Capture && Expires == original.Expires && controller == original.Controller;

            internal void Write(Utf8JsonWriter json) => fields.WriteTo(json);
        }

        private static Guid Identifier(JsonElement value, string key)
        {
            var id = value.GetProperty(key).GetGuid();
            return id != Guid.Empty ? id : throw new FormatException();
        }

        private static DateTimeOffset Timestamp(JsonElement root, string key)
        {
            var value = root.GetProperty(key);
            string text = value.GetString() ?? "";
            if (!text.EndsWith("Z", StringComparison.Ordinal) && !(text.Length >= 22 &&
                (text[text.Length - 6] == '+' || text[text.Length - 6] == '-') && text[text.Length - 3] == ':'))
                throw new FormatException();
            return value.GetDateTimeOffset();
        }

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
                if (empty && value == "") return value;
                if (string.IsNullOrWhiteSpace(value) || value.Length > limit * 8 ||
                    StringInfo.ParseCombiningCharacters(value).Length > limit ||
                    value.Contains('\\') || value.StartsWith("/", StringComparison.Ordinal) ||
                    value.Contains(":/") || value.Contains(" /") || Identifies(Environment.UserName) ||
                    Identifies(Environment.MachineName)) throw new FormatException();
                foreach (char c in value) if (char.IsControl(c)) throw new FormatException();
                return value;
                bool Identifies(string name) => name.Length > 0 && value.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0;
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
                    case "freeze": case "stop": case "export": case "finish":
                    case "status": case "capabilities": case "recover": break;
                    default: Invalid = "unknown_command"; return;
                }
                if (keys.Count != 0) Invalid = "invalid_parameters";
            }
            catch (FormatException) { Invalid = "invalid_parameters"; }
        }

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
