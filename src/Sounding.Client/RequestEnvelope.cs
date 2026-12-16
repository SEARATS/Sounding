// Sounding · Pinned requests
//
// Purpose
//   Preserve the caller's original intent across competition for the shared slot.
// Responsibilities
//   Validate the command shape and encode the twelve common fields and optional
//   read-only recovery lookup from immutable inputs (§§53, 54, 65, and 73).

using System.Text.Json;

namespace Sounding.Client;

internal sealed class RequestEnvelope
{
    private readonly Guid id = Guid.NewGuid();
    private readonly Guid controller;
    private readonly SessionSnapshot target;
    private readonly string command;
    private readonly DateTimeOffset created;
    private readonly JsonElement parameters;
    private readonly RequestInfo? original;
    private readonly bool observer;

    /// <summary>Captures targeting and time once, before waiting for any previous publisher.</summary>
    internal RequestEnvelope(Guid controller, SessionSnapshot target, string command, DateTimeOffset created,
        JsonElement? parameters, RequestInfo? original)
    {
        this.controller = controller;
        this.target = target;
        this.command = command;
        this.created = created;
        this.original = original;
        observer = command is "status" or "capabilities" or "recover";
        this.parameters = parameters?.Clone() ?? JsonSerializer.SerializeToElement(new { });
        if (!observer && command is not ("start" or "stop" or "mark" or "freeze" or "export" or "finish" or "cancel" or "discard"))
            throw new ArgumentException("Unknown wire command.", nameof(command));
        if (!observer && command != "start" && target.CaptureId == null)
            throw new ArgumentException("This command requires a selected capture.", nameof(target));
        if ((command == "recover") != (original != null) || original != null &&
            (original.Payload.GetProperty("session_guid").GetGuid() != target.SessionId ||
             original.Payload.GetProperty("controller_guid").GetGuid() != controller ||
             original.Payload.GetProperty("expected_state_revision").ValueKind == JsonValueKind.Null))
            throw new ArgumentException("Recovery requires a mutation for this controller and session.", nameof(original));
        if (this.parameters.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("Parameters must be a JSON object.", nameof(parameters));
        var names = new HashSet<string>();
        foreach (var field in this.parameters.EnumerateObject())
            if (observer || !names.Add(field.Name) || field.Name is "json" or "verbose" or "timeout" || field.Name.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("Unexpected protocol parameter.", nameof(parameters));
    }

    /// <summary>Only the sequence can change, and only while publication is known not to have happened.</summary>
    internal RequestInfo Encode(long sequence)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { MaxDepth = 8 }))
        {
            writer.WriteStartObject();
            writer.WriteString("file_type", "sounding.external_control.request");
            writer.WriteString("schema_version", "1.0");
            writer.WriteString("command", command);
            writer.WriteString("request_guid", id);
            writer.WriteString("session_guid", target.SessionId);
            writer.WriteString("controller_guid", controller);
            writer.WriteNumber("sequence", sequence);
            writer.WriteString("capture_guid", observer || command == "start" ? null : target.CaptureId?.ToString("D"));
            if (observer) writer.WriteNull("expected_state_revision");
            else writer.WriteNumber("expected_state_revision", target.Revision);
            writer.WriteString("created_at", created);
            writer.WriteString("expires_at", created + ControlClient.Admission);
            writer.WritePropertyName("parameters");
            parameters.WriteTo(writer);
            if (original != null)
            {
                writer.WriteStartObject("original_request");
                foreach (string key in new[] { "request_guid", "command", "sequence", "capture_guid", "expires_at" })
                {
                    writer.WritePropertyName(key);
                    original.Payload.GetProperty(key).WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        if (stream.Length > Wire.MaxBytes) throw new ArgumentException("Request exceeds the protocol file limit.");
        return new RequestInfo(stream.ToArray());
    }
}
