// Sounding · Client JSON contracts
//
// Purpose
//   Keep controller identities and request fields available to standalone, trimmed clients.
// Responsibilities
//   Generate the wire names at build time. Omit unset action parameters and preserve
//   explicit JSON nulls in the original request identity during recovery.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sounding.Client;

internal sealed record ControllerIdentity(string FileType, string SchemaVersion, string ControllerName, Guid ControllerGuid);
internal sealed record LookupIdentity(JsonElement SessionGuid, JsonElement ControllerGuid, JsonElement Command,
    JsonElement Sequence, JsonElement CaptureGuid, JsonElement RequestGuid);
internal sealed record StartParameters(string? SessionName, string? Name, string? Scenario, string Mode, string Preset,
    long? CheckpointInterval, int? CheckpointLimit, long? DurationSeconds, string? ControllerName);
internal sealed record MarkParameters(string? Label, string? Category, string? Note, bool? Begin, bool? End, string? PhaseId);
internal sealed record Confirmation(bool Confirmed);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, GenerationMode = JsonSourceGenerationMode.Serialization)]
[JsonSerializable(typeof(ControllerIdentity))]
[JsonSerializable(typeof(LookupIdentity))]
[JsonSerializable(typeof(StartParameters))]
[JsonSerializable(typeof(MarkParameters))]
[JsonSerializable(typeof(Confirmation))]
internal sealed partial class ClientJson : JsonSerializerContext;
