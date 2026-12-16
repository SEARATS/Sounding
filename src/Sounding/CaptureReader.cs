using System;
using System.Collections.Generic;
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
        private readonly string directory;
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

        internal static IEnumerable<string> Published(string sessionDirectory)
        {
            if (!Directory.Exists(sessionDirectory)) yield break;
            foreach (var path in Directory.EnumerateDirectories(sessionDirectory))
                if ((CaptureDirectory.TryParse(Path.GetFileName(path), out _, out _) ||
                    CheckpointDestination.TryParseFinal(Path.GetFileName(path), out _)) && File.Exists(Path.Combine(path, "manifest.json")))
                    yield return path;
        }

        // Strictness affects acceptance, never the evidence classification.
        internal static RecordingValidity Validate(string path)
        {
            try
            {
                return Open(path, distinguishSchema: true).CapabilityWarning ?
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

        internal static CaptureReader Open(string path, bool distinguishSchema = false)
        {
            try { return new CaptureReader(new DirectoryInfo(path), distinguishSchema); }
            catch (Exception error) when (error is SerializationException || error is FormatException ||
                error is OverflowException || error is ArgumentException || error is JsonException ||
                error is InvalidOperationException || error is KeyNotFoundException)
            {
                throw new InvalidDataException("Invalid capture data. " + error.Message, error);
            }
        }

        internal JsonElement? Capabilities { get; }
        internal bool CapabilityWarning => Manifest.Major == 2 && Capabilities == null;
        internal JsonElement? FinalManifest { get; }

        private CaptureReader(DirectoryInfo folder, bool distinguishSchema)
        {
            directory = folder.FullName;
            bool named = CheckpointDestination.TryParseFinal(folder.Name, out var reference);
            Require(CaptureDirectory.TryParse(folder.Name, out Guid id, out var timestamp) || named, "Choose a published capture directory.");
            var manifestPath = Path.Combine(directory, "manifest.json");
            Require(((folder.Attributes | File.GetAttributes(manifestPath)) & FileAttributes.ReparsePoint) == 0,
                "Expected a local directory and manifest.");
            using (var file = File.OpenRead(manifestPath))
            {
                Require(file.Length <= 8 * 1024 * 1024, "Oversized manifest.");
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
                    bool report = FinalIntegrity.Verify(directory);
                    Manifest = FinalFormat.Read(directory, root, version);
                    FinalManifest = root.Clone();
                    if (report) Capabilities = FinalCapabilities.Read(Path.Combine(directory, "capabilities.json"), Manifest, root);
                }
                else
                {
                    int major = root.GetProperty("schema_major").GetInt32();
                    if (major != 1) Unsupported(major);
                    file.Position = 0;
                    var serializer = new DataContractJsonSerializer(typeof(CaptureManifest),
                        new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 200_000 });
                    Manifest = serializer.ReadObject(file) as CaptureManifest ?? throw new InvalidDataException("No manifest.");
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
            Require(Guid.TryParseExact(m.CaptureId, "N", out var captured) && (named ? m.CaptureRef == reference : captured == id), "Capture ID mismatch.");
            Require(Guid.TryParseExact(m.SessionId, "N", out var session) && m.Generation > 0, "Invalid session.");
            Require(m.Frequency > 0 && m.Origin <= m.Start && m.Start <= m.End, "Invalid clock range.");
            Require(DateTimeOffset.TryParseExact(m.Anchor, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var anchor)
                && anchor.Offset == TimeSpan.Zero, "Invalid UTC anchor.");
            Timebase = new CaptureTimebase(m.Origin, m.Frequency, anchor);
            Require(Timebase.ToMicroseconds(m.Start) == m.StartUs && Timebase.ToMicroseconds(m.End) == m.EndUs,
                "Inconsistent capture interval.");
            if (!named && timestamp != null)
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
                segments.Add(segment.Number, new CaptureSegment(session, id, m.Generation, segment.Number, segment.Start, boundary));
                if (previous > 0) cutoffs.Add(previous, segment.Start);
                previous = segment.Number;
                start = segment.Start;
            }

            cutoffs.Add(previous, m.End);
            Frames = Read("frames.csv", CaptureTables.Frames, CaptureHistory.FrameCapacity, Frame);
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
            Memory = Read("memory.csv", CaptureTables.Memory, 7200, Sample);
            Trends = Read("trends.csv", CaptureTables.Trends, 120, Trend);
            int detail = 0, index = 0;
            var info = m.Recording;
            if (info != null && (info.Details == null || info.Details.Length > MarkerHistory.Capacity))
                throw new InvalidDataException("Invalid recording event count.");
            var bookmarks = new List<Bookmark>();
            var details = new List<EventDetail>();
            Markers = Read("markers.csv", FinalManifest.HasValue ? CheckpointSnapshot.MarkerHeader : CaptureTables.Markers, info == null ? 512 : 2 * MarkerHistory.Capacity, row =>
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
            Gpu = Read("gpu.csv", CaptureTables.Gpu, CaptureHistory.GpuCapacity, row =>
                new GpuObservation(Ticks(row, "received_ticks", "received_us"), row.Counter("duration_ns", "reason")));
            CheckOrder(Memory, sample => sample.Ticks, sample => sample.Segment);
            CheckOrder(Markers, marker => marker.Ticks, marker => marker.Segment);
            CheckOrder(Gpu, gpu => gpu.ReceivedTicks, _ => null);
            Statistics = new CaptureReducer().Frames(Frames, m.Frequency);
            info?.Validate(this);
            if (FinalManifest.HasValue) FinalFormat.Validate(this, FinalManifest.Value);
            else Read("summary.csv", CaptureTables.Summary, 1, CheckSummary);
        }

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

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        private IHistoryView<T> Read<T>(string name, string header, int capacity, Func<CaptureCsv, T> decode) where T : struct
        {
            // File names and limits come from the reader, never a manifest path.
            var entries = Manifest.Tables.Where(t => t != null && t.File == name).ToArray();
            Require(entries.Length == 1, "Missing or duplicate table " + name);
            var info = entries[0];
            Require(info.Rows >= 0 && info.Rows <= capacity && info.Overwritten >= 0 &&
                (name != "summary.csv" || info.Rows == 1), "Invalid row count in " + name);
            var rows = new HistoryRing<T>(info.Rows, info.Overwritten);
            using var file = File.OpenRead(Path.Combine(directory, name));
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

        private CaptureSegment Segment(CaptureCsv row) =>
            segments.TryGetValue(row.Long("segment"), out var segment) ? segment :
                throw new InvalidDataException("Unknown segment.");

        private long Ticks(CaptureCsv row, string ticks, string us)
        {
            long time = row.Long(ticks);
            Require(time >= Manifest.Start && time <= Manifest.End && Timebase.ToMicroseconds(time) == row.Long(us),
                "Invalid timestamp in " + ticks);
            return time;
        }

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

        private MemorySample Sample(CaptureCsv row) =>
            new MemorySample(Segment(row), Ticks(row, "ticks", "time_us"), new MemoryCounters(
                row.Counter("gc_used", "gc_used_reason"), row.Counter("gc_reserved", "gc_reserved_reason"),
                row.Counter("total_used", "total_used_reason"), row.Counter("total_reserved", "total_reserved_reason"),
                row.Counter("graphics", "graphics_reason"), row.Counter("audio", "audio_reason"),
                row.Counter("collections", "collections_reason"), row.Counter("private_bytes", "private_reason"),
                row.Counter("working_set", "working_set_reason")));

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
