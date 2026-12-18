// Sounding · Terminal outcome evidence
//
// Purpose
//   Preserve the last known result independently of available measurements.
// Responsibilities
//   Read and publish terminal and export state in a sidecar. Validate recording
//   identity and clocks, and use a sibling stage to coordinate Sounding writers.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Sounding
{
    // Supplementary evidence only. The caller decides when a recording needs it.
    internal sealed class RecordingOutcome
    {
        private const int MaximumBytes = 16 * 1024;
        private const string Extension = ".outcome.json";
        internal readonly Guid SessionId, CaptureId;
        internal readonly string SessionRef, CaptureRef, Outcome, Publication;
        internal readonly long StartTicks, Frequency, OriginTicks;
        internal readonly long? CutoffTicks, LastCheckpoint;
        internal readonly DateTimeOffset UtcAnchor, SessionStartLocal, CaptureStartLocal;
        internal readonly string? Reason;
        internal readonly int? Native;

        /// <summary>Checks the recording identity, clock, and allowed combinations of terminal and publication state.</summary>
        internal RecordingOutcome(Guid sessionId, Guid captureId, string sessionRef, string captureRef, string outcome,
            long startTicks, long? cutoffTicks, long frequency, DateTimeOffset utcAnchor, long? lastCheckpoint,
            string publication, string? reason, int? native, long originTicks,
            DateTimeOffset? sessionStartLocal = null, DateTimeOffset? captureStartLocal = null)
        {
            if (sessionId == Guid.Empty || captureId == Guid.Empty ||
                !CheckpointDestination.TryParseFinal(captureRef, out string parsed) || parsed != captureRef ||
                !captureRef.StartsWith(sessionRef + "-C", StringComparison.Ordinal) ||
                (sessionRef.StartsWith("TMP-", StringComparison.Ordinal) &&
                    !sessionId.ToString("N").StartsWith(sessionRef.Substring(4), StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Invalid recording identity.");
            if (frequency <= 0 || startTicks < originTicks || cutoffTicks < startTicks ||
                (cutoffTicks == null && outcome != "interrupted") || utcAnchor.Offset != TimeSpan.Zero)
                throw new InvalidDataException("Invalid recording timebase or cutoff.");
            if ((outcome != "completed" && outcome != "interrupted" && outcome != "cancelled" && outcome != "discarded") ||
                lastCheckpoint <= 0 || (lastCheckpoint == null && publication != "published") ||
                !ValidPublication(outcome, publication, reason, native))
                throw new InvalidDataException("Invalid terminal recording or publication evidence.");

            DateTimeOffset start;
            try
            {
                decimal elapsed = (decimal)startTicks - originTicks;
                start = utcAnchor.AddTicks((long)(elapsed * TimeSpan.TicksPerSecond / frequency));
            }
            catch (Exception error) when (error is ArgumentOutOfRangeException || error is OverflowException)
            {
                throw new InvalidDataException("The capture start is outside the recording clock range.", error);
            }
            // The starts can straddle a daylight saving change. Compare instants here,
            // then require the exact stored offsets when replacing existing evidence.
            SessionStartLocal = sessionStartLocal ?? utcAnchor.ToLocalTime();
            CaptureStartLocal = captureStartLocal ?? start.ToLocalTime();
            if (SessionStartLocal != utcAnchor || CaptureStartLocal != start)
                throw new InvalidDataException("The local recording times disagree with the recording clock.");
            SessionId = sessionId;
            CaptureId = captureId;
            SessionRef = sessionRef;
            CaptureRef = captureRef;
            Outcome = outcome;
            OriginTicks = originTicks;
            StartTicks = startTicks;
            CutoffTicks = cutoffTicks;
            Frequency = frequency;
            UtcAnchor = utcAnchor;
            LastCheckpoint = lastCheckpoint;
            Publication = publication;
            Reason = reason;
            Native = native;
        }

        /// <summary>Checks export diagnostics and accepts a published final only with a discarded outcome.</summary>
        private static bool ValidPublication(string outcome, string publication, string? reason, int? native)
        {
            if (publication == "failed")
                return (outcome == "completed" || outcome == "discarded") &&
                    (reason == "disk_full" || reason == "permission_denied" || reason == "path_not_found" ||
                     reason == "path_too_long" || reason == "file_in_use" || reason == "io_error" ||
                     reason == "path_budget_exceeded" || reason == "command_failed" || reason == "plugin_error" ||
                     reason == "unknown_source_error");
            return reason == null && native == null &&
                (publication == "unpublished" || (publication == "published" && outcome == "discarded"));
        }

#if !SOUNDING_READER
        /// <summary>Writes the terminal record through the shared budget, preserving nulls for unknown evidence.</summary>
        private void Write(Stream stream)
        {
            using var output = WriteBudget.Wrap(stream);
            using var json = new Utf8JsonWriter(output);
            json.WriteStartObject();
            json.WriteString("schema_version", "1.0");
            json.WriteString("kind", "outcome");
            json.WriteString("session_guid", SessionId);
            json.WriteString("capture_guid", CaptureId);
            json.WriteString("session_ref", SessionRef);
            json.WriteString("capture_ref", CaptureRef);
            json.WriteString("outcome", Outcome);
            json.WriteNumber("origin_ticks", OriginTicks);
            json.WriteNumber("start_ticks", StartTicks);
            if (CutoffTicks.HasValue) json.WriteNumber("cutoff_ticks", CutoffTicks.Value);
            else json.WriteNull("cutoff_ticks");
            json.WriteNumber("frequency_hz", Frequency);
            json.WriteString("utc_anchor", UtcAnchor);
            json.WriteString("session_start_local", SessionStartLocal);
            json.WriteString("capture_start_local", CaptureStartLocal);
            if (LastCheckpoint.HasValue) json.WriteNumber("last_checkpoint", LastCheckpoint.Value);
            else json.WriteNull("last_checkpoint");
            json.WriteString("final_publication", Publication);
            json.WriteString("reason_code", Reason);
            if (Native.HasValue) json.WriteNumber("native_error", Native.Value);
            else json.WriteNull("native_error");
            json.WriteEndObject();
        }
#endif

        /// <summary>Reads one outcome file. The caller must match its identity and clock to the selected recording.</summary>
        internal static RecordingOutcome Read(string path) => Parse(path, Bytes(path), false);

        /// <summary>Reads at most 16 KiB from a regular file and rejects a short read or additional bytes.</summary>
        private static byte[] Bytes(string path)
        {
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new InvalidDataException("Expected a regular outcome file.");
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            long length = file.Length;
            if (length > MaximumBytes) throw new InvalidDataException("Oversized recording outcome.");
            var bytes = new byte[(int)length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int count = file.Read(bytes, offset, bytes.Length - offset);
                if (count == 0) throw new InvalidDataException("Truncated recording outcome.");
                offset += count;
            }
            if (file.ReadByte() != -1) throw new InvalidDataException("Recording outcome changed while reading.");
            return bytes;
        }

        /// <summary>Accepts additive 1.x records for reading but prevents a 1.0 writer from dropping newer fields.</summary>
        private static RecordingOutcome Parse(string path, byte[] bytes, bool updating)
        {
            try
            {
                using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
                var root = document.RootElement;
                var keys = new HashSet<string>();
                foreach (var field in root.EnumerateObject())
                    if (!keys.Add(field.Name)) throw new FormatException();
                JsonElement Field(string name) => root.GetProperty(name);
                string Text(string name) => Field(name).GetString() ?? throw new FormatException();
                long? Optional(string name) => Field(name).ValueKind == JsonValueKind.Null ? (long?)null : Field(name).GetInt64();
                DateTimeOffset Time(string name)
                {
                    string text = Text(name);
                    if (!text.EndsWith("Z", StringComparison.Ordinal) && !(text.Length >= 22 &&
                        (text[text.Length - 6] == '+' || text[text.Length - 6] == '-') && text[text.Length - 3] == ':'))
                        throw new FormatException();
                    return Field(name).GetDateTimeOffset();
                }

                if (Text("kind") != "outcome") throw new FormatException();
                string version = Text("schema_version");
                string[] schema = version.Split('.');
                if (schema.Length != 2 ||
                    !int.TryParse(schema[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
                    !int.TryParse(schema[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor) ||
                    version != major.ToString(CultureInfo.InvariantCulture) + "." + minor.ToString(CultureInfo.InvariantCulture))
                    throw new FormatException();
                if (major != 1 || (updating && minor != 0))
                    throw new NotSupportedException("Unsupported recording outcome schema.");
                if (minor == 0 && keys.Count != 18) throw new FormatException();
                if (Path.GetFileName(path) != Text("capture_ref") + Extension) throw new FormatException();
                return new RecordingOutcome(Field("session_guid").GetGuid(), Field("capture_guid").GetGuid(),
                    Text("session_ref"), Text("capture_ref"), Text("outcome"), Field("start_ticks").GetInt64(),
                    Optional("cutoff_ticks"), Field("frequency_hz").GetInt64(), Time("utc_anchor"), Optional("last_checkpoint"),
                    Text("final_publication"), Field("reason_code").GetString(), checked((int?)Optional("native_error")),
                    Field("origin_ticks").GetInt64(), Time("session_start_local"), Time("capture_start_local"));
            }
            catch (Exception error) when (error is JsonException || error is FormatException || error is InvalidOperationException ||
                error is KeyNotFoundException || error is ArgumentException || error is OverflowException)
            {
                throw new InvalidDataException("Invalid recording outcome.", error);
            }
        }

#if !SOUNDING_READER
        /// <summary>Skips identical evidence or flushes a sibling stage before moving it into place or replacing a matching record.</summary>
        internal void Publish(string sessionDirectory)
        {
            string path = Path.Combine(sessionDirectory, CaptureRef + Extension);
            string stage = Path.Combine(sessionDirectory, CaptureRef + ".outcome.partial");
            if (stage.Length > 240) throw new CheckpointPathException();
            if ((File.GetAttributes(sessionDirectory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Expected the original recording directory.");
            byte[]? previous;
            try { previous = Bytes(path); }
            catch (FileNotFoundException) { previous = null; }
            if (previous != null)
            {
                var prior = Parse(path, previous, true);
                if (prior.SessionId != SessionId || prior.CaptureId != CaptureId || prior.SessionRef != SessionRef ||
                    prior.CaptureRef != CaptureRef || prior.StartTicks != StartTicks || prior.Frequency != Frequency ||
                    prior.OriginTicks != OriginTicks || prior.UtcAnchor != UtcAnchor ||
                    !prior.SessionStartLocal.EqualsExact(SessionStartLocal) || !prior.CaptureStartLocal.EqualsExact(CaptureStartLocal))
                    throw new InvalidDataException("The outcome belongs to a different recording.");
                if (prior.Outcome == Outcome && prior.CutoffTicks == CutoffTicks && prior.LastCheckpoint == LastCheckpoint &&
                    prior.Publication == Publication && prior.Reason == Reason && prior.Native == Native) return;
                if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                    throw new UnauthorizedAccessException("The recording outcome is read-only.");
            }

            // One exclusive sibling stage per capture reserves the publication until rename.
            // A competing or abandoned stage is never ours to remove.
            var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (file)
                {
                    Write(file);
                    file.Flush(true);
                }
                if (previous == null) File.Move(stage, path);
                else
                {
                    // The stage coordinates Sounding writers. An outside editor can
                    // still change the destination between this check and replacement.
                    if (!previous.AsSpan().SequenceEqual(Bytes(path)))
                        throw new IOException("Recording outcome changed during publication.");
                    File.Replace(stage, path, null);
                }
            }
            catch
            {
                try { File.Delete(stage); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
        }
#endif

    }
}
