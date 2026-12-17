// Sounding · Published recording metadata
//
// Purpose
//   Identify an original recording, transferred copy, or checkpoint without reading measurement tables.
// Responsibilities
//   Preserve the recorded clock, identity, and cutoff, and keep operational failures separate from damage.
// Design references
//   Sections 32–36, 87, 114, and 148.

using System.Globalization;
using System.Text.Json;

namespace Sounding.Client;

internal sealed class RecordingPart(string path, string location)
{
    internal string Path { get; } = path;
    internal string Location { get; } = location;
    internal bool Zip => FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
    internal string FileName => System.IO.Path.GetFileName(Path);
    internal string Stem => Zip ? System.IO.Path.GetFileNameWithoutExtension(Path) : FileName;
    internal string Folder => System.IO.Path.GetDirectoryName(Path)!;
    internal string SessionFolder => Sequence != null && Folder.EndsWith(".checkpoints", StringComparison.Ordinal)
        ? System.IO.Path.GetDirectoryName(Folder)! : Folder;
    internal string? Problem { get; private set; }
    internal string? Notice { get; private set; }
    internal Exception? AccessError { get; private set; }
    internal Guid? SessionId, CaptureId;
    internal string? SessionRef, CaptureRef;
    internal long? Sequence;
    internal bool Legacy;
    internal JsonElement Metadata;
    internal DateTimeOffset? SessionTime, Started;
    internal bool LocalKnown;
    internal string? Inventory;
    internal string? Schema => Legacy ? $"1.{Count("schema_minor")}" : Text("schema_version");
    internal long Frequency => Count("frequency_hz") ?? 0;
    internal long? Cutoff => Count(Legacy ? "end_ticks" : "cutoff_ticks");
    internal double? Seconds => Frequency > 0 && Cutoff is long end && Count("start_ticks") is long start
        ? (double)((decimal)end - start) / Frequency : null;

    /// <summary>Reads an optional field without treating absent historical observations as zero.</summary>
    internal JsonElement Field(string name) => Metadata.ValueKind == JsonValueKind.Object &&
        Metadata.TryGetProperty(name, out var value) ? value : default;

    /// <summary>Reads only string-valued metadata.</summary>
    internal string? Text(string name) => Field(name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    /// <summary>Returns a stored whole number if the schema supplied one.</summary>
    internal long? Count(string name) => Field(name) is { ValueKind: JsonValueKind.Number } value &&
        value.TryGetInt64(out long number) ? number : null;

    /// <summary>Reads a finite stored measurement or reports it as unavailable.</summary>
    internal double? Metric(string name) => Field(name) is { ValueKind: JsonValueKind.Number } value &&
        value.TryGetDouble(out double number) && double.IsFinite(number) ? number : null;

    /// <summary>Recognizes stored GUIDs in both generations while rejecting an empty identity.</summary>
    private Guid Identity(string field) => Guid.TryParse(Text(field), out var id) && id != Guid.Empty
        ? id : throw new InvalidDataException("Missing recording identity.");

    /// <summary>Recognizes recoverable file and data errors without suppressing cancellation.</summary>
    internal static bool Expected(Exception error) => error is IOException or UnauthorizedAccessException or
        InvalidDataException or JsonException or FormatException or OverflowException or ArgumentException or
        NotSupportedException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException;

    /// <summary>Checks both stored instants and keeps their individual offsets for calendar filters.</summary>
    private void ReadClock()
    {
        var anchor = Metadata.GetProperty("utc_anchor").GetDateTimeOffset();
        long start = Metadata.GetProperty("start_ticks").GetInt64();
        long origin = Metadata.GetProperty("origin_ticks").GetInt64();
        if (Frequency <= 0 || start < origin || Cutoff == null || Cutoff < start) throw new InvalidDataException();
        var instant = anchor.AddTicks(checked((long)(((decimal)start - origin) * TimeSpan.TicksPerSecond / Frequency)));
        SessionTime = anchor;
        Started = instant;
        if (Metadata.TryGetProperty("session_start_local", out _) != Metadata.TryGetProperty("capture_start_local", out _))
            throw new InvalidDataException();
        if (Metadata.TryGetProperty("session_start_local", out var session) &&
            Metadata.TryGetProperty("capture_start_local", out var capture))
        {
            var local = session.GetDateTimeOffset();
            var recorded = capture.GetDateTimeOffset();
            if (local != anchor || recorded != instant) throw new InvalidDataException();
            SessionTime = local;
            Started = recorded;
            LocalKnown = true;
            return;
        }
        // Older manifests can lack both offsets. A recognizable folder gives us only the session
        // offset, so a later daylight saving change cannot be reconstructed from its name.
        string folder = System.IO.Path.GetFileName(SessionFolder);
        int offset = (SessionRef?.Length ?? 0) + 1;
        if (SessionRef == null || !folder.StartsWith(SessionRef + "_", StringComparison.Ordinal) ||
            folder.Length < offset + 15 || !DateTime.TryParseExact(folder.Substring(offset, 15), "yyyyMMdd-HHmmss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var wall)) return;
        var delta = wall - anchor.UtcDateTime;
        double minutes = Math.Round(delta.TotalMinutes);
        if (Math.Abs(minutes) > 840 || Math.Abs(delta.TotalSeconds - minutes * 60) >= 1) return;
        var zone = TimeSpan.FromMinutes(minutes);
        SessionTime = anchor.ToOffset(zone);
        Started = instant.ToOffset(zone);
        LocalKnown = true;
    }

    /// <summary>Reads manifest identity and any declared digests for grouping. Payload verification belongs to Validate.</summary>
    internal void Read()
    {
        try
        {
            using var source = RecordingSource.Open(Path, transferred: true);
            using var document = JsonDocument.Parse(source.ReadBytes("manifest.json", 8 * 1024 * 1024));
            Metadata = document.RootElement.Clone();
            CheckpointReader.Unique(Metadata);
            Legacy = Field("schema_version").ValueKind == JsonValueKind.Undefined;
            bool unsupported = !Legacy && Version.TryParse(Schema, out var schema) && schema.Major != 2 ||
                Legacy && Count("schema_major") is long major && major != 1;
            if (unsupported)
            {
                if (Guid.TryParse(Text("session_guid"), out var session)) SessionId = session;
                if (Guid.TryParse(Text("capture_guid"), out var capture)) CaptureId = capture;
                SessionRef = Text("session_ref");
                CaptureRef = Text("capture_ref");
                throw new NotSupportedException();
            }
            if (Sequence.HasValue && (Text("kind") != "checkpoint" || Sequence != Count("checkpoint_sequence")))
                throw new InvalidDataException();
            if (Text("kind") == "checkpoint")
            {
                Sequence = Count("checkpoint_sequence") ?? throw new InvalidDataException();
                if (Sequence < 1 || Zip) throw new InvalidDataException();
            }
            SessionId = Identity(Legacy ? "session_id" : "session_guid");
            CaptureId = Identity(Legacy ? "capture_id" : "capture_guid");
            SessionRef = Text("session_ref");
            CaptureRef = Text("capture_ref");
            ReadClock();
            if (Legacy)
            {
                if (Count("schema_major") != 1) throw new InvalidDataException();
                if (Zip || Count("schema_minor") is null or < 0) throw new InvalidDataException();
                if (!CaptureDirectory.TryParse(Stem, out var id, out _) || id != CaptureId)
                    Notice = "The transferred directory name differs from its manifest.";
            }
            else
            {
                if (!Version.TryParse(Schema, out var version) || version.Build != -1 || version.ToString() != Schema)
                    throw new InvalidDataException();
                if (Text("kind") is not ("checkpoint" or "final") || CaptureRef == null || SessionRef == null ||
                    !CheckpointDestination.TryParseFinal(CaptureRef, out var canonical) || canonical != CaptureRef ||
                    !canonical.StartsWith(SessionRef + "-C", StringComparison.Ordinal)) throw new InvalidDataException();
                if (Sequence.HasValue ? FileName != Sequence.Value.ToString("D4", CultureInfo.InvariantCulture) :
                    !CheckpointDestination.TryParseFinal(Stem, out var reference) || reference != canonical)
                    Notice = "The transferred name differs from the manifest. Using the recorded identity.";
                if (Sequence == null)
                {
                    // Supplied digests are hints about copies. Only Validate computes the actual digests.
                    try
                    {
                        Inventory = string.Join("\n", FinalIntegrity.ReadInventory(source).OrderBy(x => x.Key, StringComparer.Ordinal)
                            .Select(x => x.Key + "=" + x.Value.ToLowerInvariant()));
                    }
                    catch (Exception ex) when (Expected(ex)) { Notice = "The checksum inventory could not be read. Run validate."; }
                }
            }
        }
        catch (Exception ex) when (Expected(ex))
        {
            if (ex is UnauthorizedAccessException || ex is IOException and not (FileNotFoundException or DirectoryNotFoundException))
                AccessError = ex;
            Problem = ex is NotSupportedException ? "incompatible" : "damaged";
            if (CheckpointDestination.TryParseFinal(Stem, out var named)) CaptureRef ??= named;
            if (CaptureRef?.IndexOf("-C", StringComparison.Ordinal) is > 0 and var separator)
                SessionRef ??= CaptureRef[..separator];
        }
    }
}
