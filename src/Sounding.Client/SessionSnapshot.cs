// Sounding · Session observations
//
// Purpose
//   Keep the identity selected by the caller separate from later progress updates.
// Responsibilities
//   Expose validated state and preserve additive fields without claiming liveness.

using System.Text.Json;

namespace Sounding.Client;

/// <summary>A last-known observation. Only a fresh matching exchange can verify responsiveness.</summary>
public sealed class SessionSnapshot
{
    public JsonElement Data { get; }
    public Guid SessionId { get; }
    public Guid? CaptureId { get; }
    public Guid? ControllerId { get; }
    public string? Owner { get; }
    public string State { get; }
    public long Revision { get; }
    public long NextSequence { get; }
    public bool Ready { get; }
    public bool Enabled { get; }
    public DateTimeOffset ObservedAt { get; }

    /// <summary>Extracts stable values after validating the complete session envelope.</summary>
    internal SessionSnapshot(JsonElement data)
    {
        Data = data;
        SessionId = data.GetProperty("session_guid").GetGuid();
        CaptureId = Wire.OptionalId(data, "capture_guid");
        ControllerId = Wire.OptionalId(data, "controller_guid");
        Owner = data.GetProperty("owner").GetString();
        State = data.GetProperty("recorder_state").GetString()!;
        Revision = data.GetProperty("state_revision").GetInt64();
        NextSequence = data.GetProperty("next_sequence").GetInt64();
        Ready = data.GetProperty("ready").GetBoolean();
        Enabled = data.GetProperty("external_control_enabled").GetBoolean();
        ObservedAt = data.GetProperty("observed_at").GetDateTimeOffset();
    }
}
