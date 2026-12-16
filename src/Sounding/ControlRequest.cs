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
        internal readonly string? Invalid;
        internal bool Observer => Command == "status" || Command == "capabilities";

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
            if (keys.Count != 12 || root.GetProperty("file_type").GetString() != "sounding.external_control.request" ||
                root.GetProperty("schema_version").GetString() != "1.0") throw new FormatException();

            Guid Id(string key)
            {
                var id = root.GetProperty(key).GetGuid();
                return id != Guid.Empty ? id : throw new FormatException();
            }
            DateTimeOffset Timestamp(string key)
            {
                var value = root.GetProperty(key);
                string text = value.GetString() ?? "";
                if (!text.EndsWith("Z", StringComparison.Ordinal) && !(text.Length >= 22 &&
                    (text[text.Length - 6] == '+' || text[text.Length - 6] == '-') && text[text.Length - 3] == ':'))
                    throw new FormatException();
                return value.GetDateTimeOffset();
            }

            Request = Id("request_guid");
            Session = Id("session_guid");
            Controller = Id("controller_guid");
            if (root.GetProperty("capture_guid").ValueKind != JsonValueKind.Null) Capture = Id("capture_guid");
            Sequence = root.GetProperty("sequence").GetInt64();
            var expected = root.GetProperty("expected_state_revision");
            if (expected.ValueKind != JsonValueKind.Null) Expected = expected.GetInt64();
            Command = root.GetProperty("command").GetString() ?? throw new FormatException();
            Created = Timestamp("created_at");
            Expires = Timestamp("expires_at");
            var parameters = root.GetProperty("parameters");
            if (parameters.ValueKind != JsonValueKind.Object || Expires <= Created ||
                Observer == Expected.HasValue || (Observer || Command == "start") && Capture.HasValue)
            {
                Invalid = "invalid_parameters";
                return;
            }

            keys.Clear();
            foreach (var item in parameters.EnumerateObject())
                if (!keys.Add(item.Name)) { Invalid = "invalid_parameters"; return; }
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
                        SessionName = Text("session_name", 64);
                        Name = Text("name", 64);
                        ControllerName = Text("controller_name", 64);
                        Scenario = Text("scenario", 128);
                        string mode = Text("mode", 32) ?? "continuous";
                        string preset = Text("preset", 32) ?? "baseline";
                        if (mode == "continuous") Invalid = "recorder_not_ready";
                        else if (mode != "freeze-on-hitch") Invalid = "invalid_parameters";
                        else if (preset == "discovery" || preset == "focused") Invalid = "preset_unavailable";
                        else if (preset != "baseline") Invalid = "invalid_parameters";
                        break;
                    case "mark":
                        Label = Text("label", 96);
                        Category = Text("category", 32);
                        Note = Text("note", 256, true);
                        break;
                    case "stop": case "finish": case "status": case "capabilities": break;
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
