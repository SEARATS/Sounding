// Sounding · Capture reader
//
// Purpose
//   Read a published recording without a running player.
// Responsibilities
//   Reconcile versioned metadata, measurements, statistics, and supplementary reports.

using System;
using System.Collections.Generic;
#if SOUNDING_READER
using System.Diagnostics.CodeAnalysis;
#endif
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.Json;

namespace Sounding
{
    internal enum RecordingValidity { Valid, ValidWithWarnings, Invalid, Incompatible, UnableToValidate }

    internal sealed class CaptureReader
    {
        private readonly Dictionary<long, CaptureSegment> segments = new Dictionary<long, CaptureSegment>();
        private readonly Dictionary<long, long> cutoffs = new Dictionary<long, long>();
        internal CaptureManifest Manifest { get; }
        internal CaptureTimebase Timebase { get; }
        internal IHistoryView<FrameRecord> Frames { get; }
        internal IHistoryView<MemorySample> Memory { get; }
        internal IHistoryView<TrendBucket> Trends { get; }
        internal IHistoryView<CaptureMarker> Markers { get; }
        internal IHistoryView<GpuObservation> Gpu { get; }
        internal FrameRecord? Selected { get; }
        internal CaptureReducer.Pacing Statistics { get; }

        /// <summary>Yields the library’s preferred published copy of each recording in a session.</summary>
        internal static IEnumerable<string> Published(string sessionDirectory)
        {
            if (!Directory.Exists(sessionDirectory)) yield break;
            foreach (var entry in RecordingLibrary.List(sessionDirectory))
                if (entry.PreferredPath != null) yield return entry.PreferredPath;
        }

        /// <summary>Classifies the original recording and includes warnings from supplementary evidence.</summary>
        internal static RecordingValidity Validate(string path)
        {
            try
            {
                var reader = Open(path, distinguishSchema: true);
                reader.ReadAnnotations(path, out var warning);
                return reader.CapabilityWarning || warning != null ?
                    RecordingValidity.ValidWithWarnings : RecordingValidity.Valid;
            }
            catch (NotSupportedException) { return RecordingValidity.Incompatible; }
            catch (InvalidDataException) { return RecordingValidity.Invalid; }
            catch (FileNotFoundException) { return RecordingValidity.Invalid; }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return RecordingValidity.UnableToValidate;
            }
        }

        /// <summary>Loads a matching annotation book after the original has passed its checks.</summary>
        /// <remarks>An unusable book produces a warning and leaves the original available for review.</remarks>
        internal AnnotationBook? ReadAnnotations(string path, out string? warning)
        {
            warning = null;
            if (Manifest.CaptureRef == null || Manifest.Major != 2) return null;
            try
            {
                if (!AnnotationBook.Present(path, Manifest.CaptureRef)) return null;
                var book = AnnotationBook.Load(path, Guid.Parse(Manifest.SessionId), Guid.Parse(Manifest.CaptureId),
                    Manifest.CaptureRef);
                book.CheckTargets(this);
                return book;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is InvalidDataException || error is NotSupportedException || error is ArgumentException)
            {
                warning = "Cannot apply annotations. Check the file, schema, and recording identities. Original data is available.";
                return null;
            }
        }

        /// <summary>Decodes the observations from a published recording.</summary>
        /// <param name="path">The published directory or ZIP. Historical schema 1 requires a directory.</param>
        /// <param name="distinguishSchema">Report an unsupported major version as <see cref="NotSupportedException"/>.</param>
        /// <param name="transferred">Allow a renamed copy and take its recording identity from the manifest.</param>
        /// <param name="verify">Verify the modern checksum inventory and original-file digests. Disable only for inspection.</param>
        /// <returns>A decoded view that owns its data after the source closes.</returns>
        /// <remarks>
        /// Inspection still checks table structure, accounting, and phase relationships. Only a verifying read
        /// compares modern payloads with the SHA-256 inventory. Historical directories predate that inventory.
        /// Check <see cref="CapabilityWarning"/> before using the supplementary report.
        /// </remarks>
        internal static CaptureReader Open(string path, bool distinguishSchema = false, bool transferred = false, bool verify = true)
        {
            try
            {
                using var source = RecordingSource.Open(path, transferred);
                return new CaptureReader(source, distinguishSchema, transferred, verify);
            }
            catch (Exception error) when (error is SerializationException || error is FormatException ||
                error is OverflowException || error is ArgumentException || error is JsonException ||
                error is InvalidOperationException || error is KeyNotFoundException)
            {
                throw new InvalidDataException("Invalid capture data. " + error.Message, error);
            }
        }

        internal JsonElement? Capabilities { get; }
        internal bool CapabilityWarning => Manifest.Major == 2 && Capabilities == null;
        internal MethodHistory? Methods { get; }
        internal JsonElement? FinalManifest { get; }
        internal IReadOnlyList<PhaseSummary> Phases { get; } = Array.Empty<PhaseSummary>();

        /// <summary>Reads the closed 1.x data contract with the original missing-field and item-limit behavior.</summary>
#if SOUNDING_READER
        // Only the standalone reader is trimmed. The historical graph has no arbitrary object or known-type
        // extensions. Keep every field on its eight contracts, including fields only read by the serializer.
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(CaptureManifest))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(SegmentInfo))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(CounterDefinition))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TableInfo))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Bookmark))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(RecordingInfo))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ContextInfo))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(EventDetail))]
        [UnconditionalSuppressMessage("Trimming", "IL2026",
            Justification = "All historical contract types are preserved above. Other leaves are primitives and arrays.")]
#endif
        private static CaptureManifest ReadLegacy(Stream file)
        {
            var serializer = new DataContractJsonSerializer(typeof(CaptureManifest),
                new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 200_000 });
            return serializer.ReadObject(file) as CaptureManifest ?? throw new InvalidDataException("No manifest.");
        }

        /// <summary>Validates the captured identities, timing, and table relationships before exposing results.</summary>
        private CaptureReader(RecordingSource source, bool distinguishSchema, bool transferred, bool verify)
        {
            bool named = CheckpointDestination.TryParseFinal(source.Name, out var reference);
            Require(CaptureDirectory.TryParse(source.Name, out Guid id, out var timestamp) || named || transferred, "Choose a published capture directory or ZIP.");
            using (var file = new MemoryStream(source.ReadBytes("manifest.json", 8 * 1024 * 1024), false))
            {
                using var doc = JsonDocument.Parse(file);
                var root = doc.RootElement;
                CheckpointReader.Unique(root);
                if (root.TryGetProperty("schema_version", out var field))
                {
                    string? schema = field.GetString();
                    Require(Version.TryParse(schema, out var version) && version.Build == -1 && version.ToString() == schema,
                        "Invalid final schema version.");
                    if (version!.Major != 2) Unsupported(version.Major);
                    Require(!root.TryGetProperty("schema_major", out _) && root.GetProperty("kind").GetString() == "final",
                        "Conflicting schema or recording kind.");
                    // A bad supplementary digest leaves the core evidence readable.
                    bool report = !verify || FinalIntegrity.Verify(source);
                    Manifest = FinalFormat.Read(source, root, version, out var phases);
                    Phases = phases;
                    FinalManifest = root.Clone();
                    if (root.TryGetProperty("method_history", out var history))
                        Methods = MethodHistory.Read(history, Manifest.Start, Manifest.End);
                    if (report) Capabilities = FinalCapabilities.Read(source, Manifest, root);
                }
                else
                {
                    int major = root.GetProperty("schema_major").GetInt32();
                    if (major != 1) Unsupported(major);
                    Require(!source.Compressed, "Historical captures use a directory.");
                    file.Position = 0;
                    Manifest = ReadLegacy(file);
                }

                void Unsupported(int major)
                {
                    string message = $"Unsupported capture schema major {major}.";
                    if (distinguishSchema) throw new NotSupportedException(message);
                    throw new InvalidDataException(message);
                }
            }
            var m = Manifest;
            Require(m.Minor >= 0 && m.Kind == "final" && m.Mode == "baseline", "Expected a final baseline capture.");
            Require(Guid.TryParseExact(m.CaptureId, "N", out var captured) && captured != Guid.Empty &&
                (transferred || (named ? m.CaptureRef == reference : captured == id)), "Capture ID mismatch.");
            Require(Guid.TryParseExact(m.SessionId, "N", out var session) && m.Generation > 0, "Invalid session.");
            Require(m.Frequency > 0 && m.Origin <= m.Start && m.Start <= m.End, "Invalid clock range.");
            Require(DateTimeOffset.TryParseExact(m.Anchor, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var anchor)
                && anchor.Offset == TimeSpan.Zero, "Invalid UTC anchor.");
            // Reconstruct time from the recording’s origin, frequency, and UTC anchor.
            Timebase = new CaptureTimebase(m.Origin, m.Frequency, anchor);
            Require(Timebase.ToMicroseconds(m.Start) == m.StartUs && Timebase.ToMicroseconds(m.End) == m.EndUs,
                "Inconsistent capture interval.");
            if (!transferred && !named && timestamp != null)
                Require(m.StartUs <= (DateTimeOffset.MaxValue - anchor).Ticks / 10 &&
                    timestamp == CaptureDirectory.Timestamp(anchor, m.StartUs), "Capture start timestamp mismatch.");
            Require(m.Segments != null && m.Segments.Length > 0 && m.Tables != null && m.Counters != null,
                "Missing segment or measurement metadata.");
            Require(m.TailFrameDrops >= 0 && m.Scenario != null &&
                (m.Completion == "Stopped" || m.Completion == "TailElapsed"), "Invalid completion metadata.");
            if (m.TriggerTicks is long trigger)
                Require((m.Trigger == "Manual" || m.Trigger == "Hitch") && trigger >= m.Start && trigger <= m.End &&
                    m.TriggerUs == Timebase.ToMicroseconds(trigger), "Invalid trigger.");
            else
                Require(m.Trigger == null && m.TriggerUs == null && m.Completion == "Stopped", "Missing trigger time.");
            long previous = 0;
            long start = m.Start;
            foreach (var segment in m.Segments!)
            {
                Require(segment != null && segment.Number > previous && segment.Start >= start && segment.Start <= m.End &&
                    Timebase.ToMicroseconds(segment.Start) == segment.StartUs, "Invalid segment sequence.");
                FrameBoundary? boundary = segment!.Boundary switch
                {
                    "player_loop_start" => FrameBoundary.PlayerLoopStart,
                    "update_fallback" => FrameBoundary.UpdateFallback,
                    null => null,
                    _ => throw new InvalidDataException("Unknown frame boundary.")
                };
                Require(segment.Misaligned == (boundary == FrameBoundary.UpdateFallback), "Inconsistent boundary quality.");
                segments.Add(segment.Number, new CaptureSegment(session, captured, m.Generation, segment.Number, segment.Start, boundary));
                if (previous > 0) cutoffs.Add(previous, segment.Start);
                previous = segment.Number;
                start = segment.Start;
            }

            cutoffs.Add(previous, m.End);
            Frames = Read(source, "frames.csv", CaptureTables.Frames, CaptureHistory.FrameCapacity, Frame);
            long number = 0, end = m.Start;
            for (int i = 0; i < Frames.Count; i++)
            {
                var f = Frames[i];
                Require(f.Number > number && f.StartTicks >= end, "Duplicate or overlapping frame.");
                number = f.Number;
                end = f.EndTicks;
                if (number == m.SelectedFrame) Selected = f;
            }
            Require(!m.SelectedFrame.HasValue || Selected.HasValue, "Selected frame is absent.");
            Memory = Read(source, "memory.csv", CaptureTables.Memory, 7200, Sample);
            Trends = Read(source, "trends.csv", CaptureTables.Trends, 120, Trend);
            int detail = 0, index = 0;
            var info = m.Recording;
            if (info != null && (info.Details == null || info.Details.Length > MarkerHistory.Capacity))
                throw new InvalidDataException("Invalid recording event count.");
            var bookmarks = new List<Bookmark>();
            var details = new List<EventDetail>();
            Markers = Read(source, "markers.csv", FinalManifest.HasValue ? CheckpointSnapshot.MarkerHeader : CaptureTables.Markers, info == null ? 512 : 2 * MarkerHistory.Capacity, row =>
            {
                int position = index++;
                var segment = Segment(row);
                long ticks = Ticks(row, "ticks", "time_us");
                var kind = row.Token<MarkerKind>("kind");
                if (FinalManifest.HasValue)
                {
                    var marker = FinalFormat.Marker(row, position, segment, ticks, kind, bookmarks);
                    if (kind == MarkerKind.Hitch || kind == MarkerKind.ScenarioChanged)
                        details.Add(new EventDetail(position, marker, m.Start, m.Frequency));
                    return marker;
                }
                if (info == null || kind != MarkerKind.Hitch && kind != MarkerKind.ScenarioChanged)
                    return new CaptureMarker(segment, ticks, kind, position);
                Require(detail < info.Details.Length && info.Details[detail] != null, "Missing recording event.");
                return info.Details[detail++].Read(position, segment, ticks, kind, m);
            });
            if (FinalManifest.HasValue)
            {
                info!.Details = details.ToArray();
                m.Bookmarks = bookmarks.ToArray();
            }
            else Require(info == null || detail == info.Details.Length, "Extra recording events.");
            Gpu = Read(source, "gpu.csv", CaptureTables.Gpu, CaptureHistory.GpuCapacity, row =>
                new GpuObservation(Ticks(row, "received_ticks", "received_us"), row.Counter("duration_ns", "reason")));
            CheckOrder(Memory, sample => sample.Ticks, sample => sample.Segment);
            CheckOrder(Markers, marker => marker.Ticks, marker => marker.Segment);
            CheckOrder(Gpu, gpu => gpu.ReceivedTicks, _ => null);
            Statistics = new CaptureReducer().Frames(Frames, m.Frequency);
            info?.Validate(this);
            if (FinalManifest.HasValue) FinalFormat.Validate(this, FinalManifest.Value);
            else Read(source, "summary.csv", CaptureTables.Summary, 1, CheckSummary);
        }

        /// <summary>Checks observation order and, for rows with a segment, its inclusive tick limits.</summary>
        private void CheckOrder<T>(IHistoryView<T> rows, Func<T, long> time, Func<T, CaptureSegment?> owner) where T : struct
        {
            long previous = Manifest.Start;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                long ticks = time(row);
                var segment = owner(row);
                Require(ticks >= previous && (segment == null || (ticks >= segment.StartTicks && ticks <= cutoffs[segment.Number])),
                    "Out-of-order observation or invalid segment.");
                previous = ticks;
            }
        }

        /// <summary>Rejects an original that violates a recording invariant.</summary>
        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        /// <summary>Decodes a bounded table and checks that its rows match the declared count.</summary>
        private IHistoryView<T> Read<T>(RecordingSource source, string name, string header, int capacity, Func<CaptureCsv, T> decode) where T : struct
        {
            // File names and limits come from the reader, never a manifest path.
            var entries = Manifest.Tables.Where(t => t != null && t.File == name).ToArray();
            Require(entries.Length == 1, "Missing or duplicate table " + name);
            var info = entries[0];
            Require(info.Rows >= 0 && info.Rows <= capacity && info.Overwritten >= 0 &&
                (name != "summary.csv" || info.Rows == 1), "Invalid row count in " + name);
            var rows = new HistoryRing<T>(info.Rows, info.Overwritten);
            using var file = source.OpenFile(name);
            Require(file.Length <= 32 * 1024 * 1024, "Oversized " + name);
            using var text = new StreamReader(file, new UTF8Encoding(false, true), false);
            var csv = new CaptureCsv(text.ReadLine(), header);
            for (int i = 0; i < info.Rows; i++)
            {
                csv.Read(text.ReadLine() ?? throw new InvalidDataException("Truncated " + name));
                rows.Append(decode(csv));
            }
            Require(text.ReadLine() == null, "Extra rows in " + name);
            return rows;
        }

        /// <summary>Resolves the row’s segment against the validated manifest.</summary>
        private CaptureSegment Segment(CaptureCsv row) =>
            segments.TryGetValue(row.Long("segment"), out var segment) ? segment :
                throw new InvalidDataException("Unknown segment.");

        /// <summary>Returns original ticks after checking the interval and the derived origin-relative microseconds.</summary>
        private long Ticks(CaptureCsv row, string ticks, string us)
        {
            long time = row.Long(ticks);
            Require(time >= Manifest.Start && time <= Manifest.End && Timebase.ToMicroseconds(time) == row.Long(us),
                "Invalid timestamp in " + ticks);
            return time;
        }

        /// <summary>Restores a frame and checks its segment bounds and derived hitch flag.</summary>
        private FrameRecord Frame(CaptureCsv row)
        {
            var segment = Segment(row);
            long start = Ticks(row, "start_ticks", "start_us"), end = Ticks(row, "end_ticks", "end_us");
            Require(start >= segment.StartTicks && end >= start && end <= cutoffs[segment.Number], "Invalid frame interval.");
            bool hitch = ((decimal)end - start) * 20 >= Manifest.Frequency;
            Require(row.Long("hitch") == (hitch ? 1 : 0), "Invalid hitch flag.");
            var requested = (float?)row.Real("requested");
            Require(!requested.HasValue || float.IsFinite(requested.Value), "Invalid requested speed.");
            var mission = new MissionReading(row.Token<MissionStatus>("mission_status"), row.Real("mission_seconds"),
                requested, row.Real("achieved"));
            var counters = new FrameCounters(row.Counter("main_ns", "main_reason"), row.Counter("render_ns", "render_reason"),
                row.Counter("draws", "draws_reason"), row.Counter("batches", "batches_reason"),
                row.Counter("triangles", "triangles_reason"));
            return new FrameRecord(segment, row.Long("frame_id"), start, end, hitch, mission, counters);
        }

        /// <summary>Restores a timestamped memory observation and its per-counter availability.</summary>
        private MemorySample Sample(CaptureCsv row) =>
            new MemorySample(Segment(row), Ticks(row, "ticks", "time_us"), new MemoryCounters(
                row.Counter("gc_used", "gc_used_reason"), row.Counter("gc_reserved", "gc_reserved_reason"),
                row.Counter("total_used", "total_used_reason"), row.Counter("total_reserved", "total_reserved_reason"),
                row.Counter("graphics", "graphics_reason"), row.Counter("audio", "audio_reason"),
                row.Counter("collections", "collections_reason"), row.Counter("private_bytes", "private_reason"),
                row.Counter("working_set", "working_set_reason")));

        /// <summary>Restores a segment-relative minute bucket and checks its displayed times and aggregate bounds.</summary>
        private TrendBucket Trend(CaptureCsv row)
        {
            var trend = new TrendBucket
            {
                Segment = Segment(row), Minute = row.Unsigned("minute"), FrameCount = row.Long("frames"),
                TotalFrameTicks = row.Unsigned("total_ticks"), WorstFrameTicks = row.Unsigned("worst_ticks"),
                Hitches = row.Long("hitches"), MinManagedUsedBytes = row.Optional("min_gc_used"),
                MaxManagedUsedBytes = row.Optional("max_gc_used")
            };
            long start = checked((long)(trend.Segment.StartTicks + (decimal)trend.Minute * 60 * Timebase.Frequency));
            long end = (long)Math.Min(cutoffs[trend.Segment.Number], start + 60m * Timebase.Frequency);
            Require(start <= end && row.Long("start_us") == Timebase.ToMicroseconds(start) &&
                row.Long("end_us") == Timebase.ToMicroseconds(end) &&
                trend.Hitches >= 0 && trend.Hitches <= trend.FrameCount && trend.WorstFrameTicks <= trend.TotalFrameTicks &&
                trend.MinManagedUsedBytes.HasValue == trend.MaxManagedUsedBytes.HasValue &&
                !(trend.MinManagedUsedBytes > trend.MaxManagedUsedBytes) &&
                row["gc_reason"] == (trend.MinManagedUsedBytes.HasValue ? "" : "NoSample"), "Invalid trend.");
            return trend;
        }

        /// <summary>Checks the historical summary against statistics recomputed from retained frames.</summary>
        private bool CheckSummary(CaptureCsv row)
        {
            ulong? Rank(string field) => row[field].Length == 0 ? (ulong?)null : row.Unsigned(field);
            var s = Statistics;
            Require(row.Long("frames") == s.Count && row.Unsigned("total_ticks") == s.TotalTicks &&
                Rank("median_ticks") == s.Median && Rank("p95_ticks") == s.P95 && Rank("p99_ticks") == s.P99 &&
                Rank("max_ticks") == s.Maximum && row.Long("over_60fps_budget") == s.AboveBudget &&
                row.Long("hitches") == s.Hitches, "Frame summary disagrees with retained data.");
            return true;
        }
    }
}
