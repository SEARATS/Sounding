// -----------------------------------------------------------------------------
// Sounding
// Checkpoint evidence reader
// -----------------------------------------------------------------------------
//
// Purpose
//   Read evidence through a saved cutoff on the recording's own clock.
//
// Responsibilities
//   - Check checkpoint directories, schemas, and digests using bounded reads.
//   - Validate cumulative totals and the retained phase and marker tables shared with final exports.
//
// -----------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Sounding
{
    // This evidence ends at the saved cutoff. Recovery resolves any later outcome separately.
    internal sealed class CheckpointData
    {
        internal readonly Guid SessionId, CaptureId;
        internal readonly string SessionRef, CaptureRef, Scenario, MarkerHeader;
        internal readonly long Sequence, StartTicks, CutoffTicks, Frequency, Transitions;
        internal readonly ScenarioContext InitialContext, LatestContext;
        internal readonly JsonElement Manifest;
        internal readonly string[] MarkerRows;
        internal IReadOnlyList<PhaseSummary> Phases { get; set; } = Array.Empty<PhaseSummary>();

        /// <summary>Detaches evidence from the parsing document and uses sequence zero to identify a final.</summary>
        internal CheckpointData(JsonElement root, ScenarioContext initial, ScenarioContext latest,
            string header, string[] rows)
        {
            Manifest = root.Clone();
            SessionId = root.GetProperty("session_guid").GetGuid();
            CaptureId = root.GetProperty("capture_guid").GetGuid();
            SessionRef = root.GetProperty("session_ref").GetString()!;
            CaptureRef = root.GetProperty("capture_ref").GetString()!;
            StartTicks = root.GetProperty("start_ticks").GetInt64();
            CutoffTicks = root.GetProperty("cutoff_ticks").GetInt64();
            Frequency = root.GetProperty("frequency_hz").GetInt64();
            Sequence = root.GetProperty("kind").GetString() == "final" ? 0 : root.GetProperty("checkpoint_sequence").GetInt64();
            Scenario = root.GetProperty("scenario").GetString()!;
            Transitions = root.GetProperty("scenario_transitions").GetInt64();
            InitialContext = initial;
            LatestContext = latest;
            MarkerHeader = header;
            MarkerRows = rows;
        }
    }

    internal static class CheckpointReader
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        /// <summary>Reads a standalone checkpoint, with options for a transferred folder and digest verification.</summary>
        /// <param name="path">Directory containing one published sequence. By default its name must
        /// match the positive sequence in the manifest, padded to at least four digits.</param>
        /// <param name="transferred">Allow the folder name to differ from the sequence in the manifest.</param>
        /// <param name="verify">Require and check the SHA-256 digests for all three payload files.</param>
        /// <returns>Cumulative observations, phase summaries, and marker rows at the stored cutoff.</returns>
        /// <remarks>
        /// Each sequence stands alone and omits individual frame timings. With verification disabled,
        /// the reader skips digest checks even if the checksum file exists. Layout and accounting checks
        /// still apply. Use this mode for inspection only.
        /// </remarks>
        /// <exception cref="NotSupportedException">The manifest uses an unsupported schema major version.</exception>
        /// <exception cref="InvalidDataException">The layout, required data, or a checked digest is invalid.</exception>
        /// <exception cref="IOException">The directory or a file could not be read.</exception>
        /// <exception cref="UnauthorizedAccessException">Access to the checkpoint was denied.</exception>
        internal static CheckpointData Open(string path, bool transferred = false, bool verify = true)
        {
            var folder = new DirectoryInfo(path);
            Require(Number(folder.Name, out long sequence) || transferred, "Choose a published checkpoint sequence.");
            Require((File.GetAttributes(folder.FullName) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) ==
                FileAttributes.Directory, "Expected a local checkpoint directory.");
            try
            {
                var names = new HashSet<string>(StringComparer.Ordinal)
                    { "checksums.sha256", "manifest.json", "markers.csv", "phases.csv" };
                foreach (var entry in folder.EnumerateFileSystemInfos())
                    Require(names.Remove(entry.Name) &&
                        (entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0,
                        "Unexpected checkpoint entry.");
                if (!verify) names.Remove("checksums.sha256");
                Require(names.Count == 0, "Missing checkpoint file.");

                var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
                if (verify)
                {
                    using var list = new StringReader(Utf8.GetString(Read("checksums.sha256", 1024)));
                    while (list.ReadLine() is string line)
                        Require(line.Length > 66 && line[64] == ' ' && line[65] == ' ' &&
                            line.Take(64).All(Uri.IsHexDigit) && hashes.TryAdd(line.Substring(66), line.Substring(0, 64)),
                            "Invalid or duplicate checkpoint digest.");
                    Require(hashes.Count == 3, "Incomplete checkpoint digests.");
                }

                using var doc = JsonDocument.Parse(Verified("manifest.json", 1024 * 1024));
                var root = doc.RootElement;
                Unique(root);
                string schema = Text(root, "schema_version");
                Require(Version.TryParse(schema, out var version) && version.Build == -1 && version.ToString() == schema,
                    "Invalid checkpoint schema version.");
                if (version!.Major != 2) throw new NotSupportedException("Unsupported checkpoint schema major.");
                Require(Text(root, "kind") == "checkpoint" && Count(root, "checkpoint_sequence") > 0 &&
                    (transferred || Count(root, "checkpoint_sequence") == sequence),
                    "Wrong checkpoint kind or sequence.");

                return ReadEvidence(root, Verified);

                // Hash the same bytes the parser reads. The schema supplies the
                // filenames, so digest entries can only match those names.
                byte[] Verified(string name, int limit)
                {
                    byte[] bytes = Read(name, limit);
                    if (!verify) return bytes;
                    using var sha = SHA256.Create();
                    string digest = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
                    Require(hashes.TryGetValue(name, out var expected) &&
                        digest.Equals(expected, StringComparison.OrdinalIgnoreCase), "Checkpoint checksum mismatch in " + name);
                    return bytes;
                }

                // Check both ends of the bounded read to catch truncation or growth after measuring length.
                byte[] Read(string name, int limit)
                {
                    using var stream = File.OpenRead(Path.Combine(folder.FullName, name));
                    long size = stream.Length;
                    Require(size > 0 && size <= limit, "Invalid checkpoint file length.");
                    byte[] bytes = new byte[(int)size];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int read = stream.Read(bytes, offset, bytes.Length - offset);
                        Require(read != 0, "Truncated checkpoint file.");
                        offset += read;
                    }
                    Require(stream.ReadByte() == -1, "Checkpoint file changed while reading.");
                    return bytes;
                }
            }
            catch (Exception error) when (error is JsonException || error is KeyNotFoundException ||
                error is InvalidOperationException || error is FormatException || error is OverflowException ||
                error is ArgumentException || error is FileNotFoundException)
            {
                throw new InvalidDataException("Invalid checkpoint data.", error);
            }
        }

        /// <summary>Checks shared manifest, marker, and phase evidence. The caller controls digest verification.</summary>
        internal static CheckpointData ReadEvidence(JsonElement root, Func<string, int, byte[]> read)
        {
            using var markers = new StringReader(Utf8.GetString(read("markers.csv", 8 * 1024 * 1024)));
            string header = markers.ReadLine() ?? throw new InvalidDataException("Missing marker header.");
            var rows = new List<string>();
            while (markers.ReadLine() is string row)
            {
                Require(rows.Count < 2 * MarkerHistory.Capacity && row.Length <= 16 * 1024, "Oversized marker table.");
                rows.Add(row);
            }
            var data = new CheckpointData(root, Context(root.GetProperty("initial_context")),
                Context(root.GetProperty("latest_context")), header, rows.ToArray());
            var clock = IdentityAndTiming(data);
            Measurements(data);
            Capabilities(data);
            Timeline(data, clock);
            data.Phases = PhaseReader.Read(data, Utf8.GetString(read("phases.csv", 8 * 1024 * 1024)));
            return data;
        }

        /// <summary>Reports invalid data when checkpoint evidence violates a schema condition.</summary>
        private static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidDataException(message);
        }

        /// <summary>Checks every object for duplicate properties and decodes string values during the walk.</summary>
        internal static void Unique(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in value.EnumerateObject())
                {
                    Require(names.Add(field.Name), "Duplicate manifest property.");
                    Unique(field.Value);
                }
            }
            else if (value.ValueKind == JsonValueKind.Array)
                foreach (var item in value.EnumerateArray()) Unique(item);
            else if (value.ValueKind == JsonValueKind.String) _ = value.GetString();
        }

        /// <summary>Accepts only a positive sequence rendered with a four-digit minimum.</summary>
        private static bool Number(string digits, out long number) =>
            long.TryParse(digits, NumberStyles.None, Invariant, out number) && number > 0 &&
            number.ToString("D4", Invariant) == digits;

        /// <summary>Requires a non-null string property.</summary>
        private static string Text(JsonElement item, string key) =>
            item.GetProperty(key).GetString() ?? throw new InvalidDataException("Missing " + key);

        /// <summary>Requires a nonnegative integer property.</summary>
        private static long Count(JsonElement item, string key)
        {
            long number = item.GetProperty(key).GetInt64();
            Require(number >= 0, "Negative " + key);
            return number;
        }

        /// <summary>Requires each property to be present with an explicit JSON null.</summary>
        private static void Null(JsonElement item, params string[] keys)
        {
            foreach (string key in keys)
                Require(item.GetProperty(key).ValueKind == JsonValueKind.Null, "Expected a null value for " + key);
        }

        /// <summary>Rejects fields the current record kind or state omits.</summary>
        private static void Absent(JsonElement item, params string[] keys)
        {
            foreach (string key in keys)
                Require(!item.TryGetProperty(key, out _), "Unexpected " + key);
        }

        /// <summary>Allows a relative tolerance for finite serialized statistics.</summary>
        private static bool Near(double value, double expected) =>
            double.IsFinite(value) && Math.Abs(value - expected) <= Math.Abs(expected) * 1e-12;

        /// <summary>Reads the scenario tokens and nullable title from a manifest context object.</summary>
        private static ScenarioContext Context(JsonElement context) => Context(Text(context, "context"),
            Text(context, "detection"), context.GetProperty("title").GetString());

        /// <summary>Validates scenario context as read from stored evidence.</summary>
        internal static ScenarioContext Context(string kind, string detection, string? title) =>
            new ContextInfo(default) { Context = kind, Status = detection, Title = title }.Read();

        /// <summary>Accepts missing descriptions and screens supplied text for length, controls, and path-like content.</summary>
        internal static void Description(string? value, int limit)
        {
            if (value == null) return;
            Require(!string.IsNullOrWhiteSpace(value) && value.Length <= limit * 8 &&
                !value.Any(char.IsControl) && !value.Contains('\\') && !value.StartsWith("/", StringComparison.Ordinal) &&
                !value.Contains(":/") && !value.Contains(" /"), "Invalid checkpoint description.");
        }

        /// <summary>Validates ownership, references, and interval accounting before returning the stored timebase.</summary>
        private static CaptureTimebase IdentityAndTiming(CheckpointData data)
        {
            var root = data.Manifest;
            string prefix = data.SessionRef + "-C";
            Require(data.SessionId != Guid.Empty && data.CaptureId != Guid.Empty && data.SessionId != data.CaptureId &&
                (root.GetProperty("temporary_numbering").GetBoolean()
                    ? data.SessionRef == "TMP-" + data.SessionId.ToString("N").Substring(0, 12).ToUpperInvariant()
                    : data.SessionRef.StartsWith("S", StringComparison.Ordinal) && Number(data.SessionRef.Substring(1), out _)) &&
                data.CaptureRef.StartsWith(prefix, StringComparison.Ordinal) &&
                Number(data.CaptureRef.Substring(prefix.Length), out long number) && Count(root, "generation") >= number,
                "Invalid checkpoint identity.");
            Require(Version.TryParse(Text(root, "sounding_version"), out var product) && product.Revision >= 0 &&
                Text(root, "preset") == "baseline", "Invalid recorder version or preset.");
            Description(root.GetProperty("session_name").GetString(), 64);
            Description(root.GetProperty("capture_name").GetString(), 64);
            string? scenario = root.GetProperty("scenario_override").GetString();
            Require((scenario == null || ScenarioContext.SafeTitle(scenario, fromArchive: true)) &&
                data.Scenario == (scenario ?? data.LatestContext.Display) && data.Transitions >= 0,
                "Inconsistent checkpoint scenario.");
            if (Text(root, "owner") == "external")
            {
                Require(root.GetProperty("controller_guid").GetGuid() != Guid.Empty, "Missing controller identity.");
                Description(root.GetProperty("controller_name").GetString(), 64);
                Absent(root, "manual_takeover");
            }
            else
            {
                Require(Text(root, "owner") == "manual", "Unknown recording owner.");
                Null(root, "controller_guid", "controller_name");
                if (root.TryGetProperty("manual_takeover", out var transfer))
                {
                    string state = Text(transfer, "recorder_state");
                    Require(transfer.GetProperty("previous_controller_guid").GetGuid() != Guid.Empty &&
                        transfer.GetProperty("transferred_at").TryGetDateTimeOffset(out _) &&
                        (state == "armed" || state == "tail" && (data.Sequence == 0 || Text(root, "recorder_state") == "tail") ||
                            state == "frozen" && data.Sequence == 0),
                        "Invalid manual transfer.");
                }
            }
            var clock = new CaptureTimebase(root.GetProperty("origin_ticks").GetInt64(), data.Frequency,
                root.GetProperty("utc_anchor").GetDateTimeOffset());
            if (data.Sequence == 0)
            {
                Null(root, "checkpoint_sequence");
                Absent(root, "scheduled_ticks", "delay_ticks");
                Require(Text(root, "kind") == "final" && Text(root, "outcome") == "completed" &&
                    Text(root, "recorder_state") == "frozen" && clock.UtcAnchor.Offset == TimeSpan.Zero &&
                    clock.OriginTicks <= data.StartTicks && data.StartTicks <= data.CutoffTicks && clock.Frequency > 0 &&
                    Near(root.GetProperty("elapsed_seconds").GetDouble(), Elapsed(data, data.CutoffTicks)),
                    "Inconsistent final outcome or timebase.");
                long saves = Count(root, "completed_checkpoints"), failures = Count(root, "failed_checkpoints");
                decimal attempts = (decimal)saves + Count(root, "skipped_checkpoints") + failures;
                bool full = root.GetProperty("checkpoint_limit_reached").GetBoolean();
                Require((root.GetProperty("last_checkpoint_error").GetString() == null) == (failures == 0),
                    "Inconsistent checkpoint failures.");
                if (root.GetProperty("checkpoint_interval").ValueKind == JsonValueKind.Null)
                {
                    Null(root, "checkpoint_limit");
                    Require(attempts == 0 && !full, "Unexpected checkpoint attempts.");
                }
                else
                {
                    long seconds = Count(root, "checkpoint_interval"), max = Count(root, "checkpoint_limit");
                    Require(seconds >= 30 && seconds <= long.MaxValue / clock.Frequency && max >= 1 && max <= 480 &&
                        saves <= max && full == (saves == max) &&
                        attempts * seconds * clock.Frequency <= (decimal)data.CutoffTicks - data.StartTicks,
                        "Inconsistent final checkpoint accounting.");
                }
                return clock;
            }
            Absent(root, "completion", "outcome");
            long scheduled = root.GetProperty("scheduled_ticks").GetInt64();
            long interval = Count(root, "checkpoint_interval"), limit = Count(root, "checkpoint_limit");
            long completed = Count(root, "completed_checkpoints");
            Require(clock.UtcAnchor.Offset == TimeSpan.Zero && clock.OriginTicks <= data.StartTicks &&
                clock.Frequency > 0 && interval >= 30 && interval <= long.MaxValue / clock.Frequency &&
                limit >= 1 && limit <= 480 && completed < limit &&
                (decimal)completed + Count(root, "skipped_checkpoints") + Count(root, "failed_checkpoints") + 1 == data.Sequence,
                "Inconsistent checkpoint accounting.");
            long period = interval * data.Frequency;
            Require((decimal)scheduled - data.StartTicks == (decimal)data.Sequence * period &&
                data.CutoffTicks >= scheduled && (decimal)data.CutoffTicks - scheduled < period &&
                Count(root, "delay_ticks") == (decimal)data.CutoffTicks - scheduled &&
                Near(root.GetProperty("elapsed_seconds").GetDouble(), Elapsed(data, data.CutoffTicks)),
                "Inconsistent checkpoint schedule.");
            return clock;
        }

        /// <summary>Converts the forward distance from capture start using the recorded frequency.</summary>
        private static double Elapsed(CheckpointData data, long ticks) =>
            unchecked((ulong)(ticks - data.StartTicks)) / (double)data.Frequency;

        /// <summary>Checks retention capacity and reconstructs the total from retained and overwritten entries.</summary>
        private static long Ring(JsonElement root, string key, string loss, int capacity)
        {
            long retained = Count(root, key), lost = Count(root, loss);
            Require(retained <= capacity && (lost == 0 || retained == capacity), "Inconsistent retention for " + key);
            return checked(retained + lost);
        }

        /// <summary>Checks frame coverage and cutoff state, and compares ranks with cumulative threshold counts when all valid frames are retained.</summary>
        private static void Measurements(CheckpointData data)
        {
            var r = data.Manifest;
            long frames = Count(r, "total_frames"), valid = Count(r, "valid_frames"), kept = Count(r, "frames");
            long overwritten = Count(r, "frames_overwritten"), trimmed = Count(r, "frames_trimmed");
            long drops = Count(r, "tail_frame_drops"), hitches = Count(r, "hitches");
            long gaps = Count(r, "frame_discontinuities");
            ulong observed = r.GetProperty("observed_ticks").GetUInt64(), missing = r.GetProperty("unobserved_ticks").GetUInt64();
            Require((decimal)observed + missing == (decimal)data.CutoffTicks - data.StartTicks &&
                (decimal)kept + overwritten + trimmed + drops == frames && kept <= CaptureHistory.FrameCapacity &&
                (drops == 0 || kept == CaptureHistory.FrameCapacity) &&
                (overwritten == 0 || kept + trimmed >= CaptureHistory.FrameCapacity) &&
                valid <= frames && hitches <= valid && gaps <= frames && (ulong)gaps <= missing,
                "Inconsistent frame coverage.");
            string state = Text(r, "recorder_state"), mode = Text(r, "mode");
            Require(mode == "continuous" || mode == "freeze-on-hitch", "Unknown recording mode.");
            if (r.TryGetProperty("requested_duration_seconds", out var duration))
            {
                long seconds = duration.GetInt64();
                decimal elapsed = (decimal)data.CutoffTicks - data.StartTicks;
                Require(mode == "continuous" && seconds > 0 && seconds <= long.MaxValue / data.Frequency &&
                    data.StartTicks <= long.MaxValue - seconds * data.Frequency, "Invalid Run duration.");
                decimal late = elapsed - seconds * data.Frequency;
                if (data.Sequence == 0)
                {
                    string cause = Text(r, "run_cutoff_reason");
                    Require((late >= 0 ? cause == "scheduled" || cause == "early_stop" && Text(r, "completion") == "TailElapsed"
                            : cause == "early_stop" || cause == "user_interrupted") &&
                        Near(r.GetProperty("overshoot_seconds").GetDouble(), (double)Math.Max(0, late) / data.Frequency),
                        "Inconsistent Run cutoff.");
                }
                else Require(late < 0, "Checkpoint at or after Run cutoff.");
            }
            if (state == "armed" || data.Sequence == 0 && r.GetProperty("trigger").ValueKind == JsonValueKind.Null)
            {
                Null(r, "trigger", "trigger_ticks", "tail_end_ticks");
                Require(!r.GetProperty("short_prehistory").GetBoolean() && drops == 0 && trimmed == 0 &&
                    (mode == "continuous" || hitches == 0), "Unexpected freeze while Armed.");
            }
            else
            {
                string reason = Text(r, "trigger");
                long trigger = r.GetProperty("trigger_ticks").GetInt64(), end = r.GetProperty("tail_end_ticks").GetInt64();
                _ = r.GetProperty("short_prehistory").GetBoolean();
                Require((state == "tail" || data.Sequence == 0) && (reason == "Manual" || reason == "Hitch" && mode == "freeze-on-hitch" && hitches > 0) &&
                    trigger >= data.StartTicks && trigger <= data.CutoffTicks &&
                    (data.Sequence == 0 ? data.CutoffTicks <= end &&
                        (Text(r, "completion") != "TailElapsed" || data.CutoffTicks == end) : data.CutoffTicks < end) &&
                    end == Math.Min(long.MaxValue, trigger + 2m * data.Frequency), "Invalid protected Tail.");
            }

            ulong min = 0, max = 0;
            if (valid == 0)
            {
                Require(observed == 0, "Unattributed observation time.");
                Null(r, "average_fps", "mean_ticks", "minimum_ticks", "worst_ticks", "hitches_per_observed_minute");
            }
            else
            {
                min = r.GetProperty("minimum_ticks").GetUInt64();
                max = r.GetProperty("worst_ticks").GetUInt64();
                Require(min > 0 && min <= max && observed > 0 &&
                    (decimal)min * (valid - 1) + max <= observed && (decimal)max * (valid - 1) + min >= observed &&
                    Near(r.GetProperty("average_fps").GetDouble(), valid * (double)data.Frequency / observed) &&
                    Near(r.GetProperty("mean_ticks").GetDouble(), observed / (double)valid) &&
                    Near(r.GetProperty("hitches_per_observed_minute").GetDouble(), hitches * 60d * data.Frequency / observed),
                    "Invalid cumulative pacing statistics.");
            }
            var ranks = r.GetProperty("percentiles");
            long samples = Count(ranks, "samples");
            bool full = samples != 0 && samples == valid;
            Require(Text(ranks, "method") == "nearest_rank" && samples <= kept && samples <= valid &&
                valid - samples <= frames - kept && ranks.GetProperty("full_capture_available").GetBoolean() == full &&
                Text(ranks, "scope") == (samples == 0 ? "unavailable" : full ? "capture" : "retained_frames"),
                "Invalid percentile scope.");
            ulong p50 = 0, p95 = 0, p99 = 0;
            if (samples == 0) Null(ranks, "first_frame", "last_frame", "p50_ticks", "p95_ticks", "p99_ticks");
            else
            {
                long first = Count(ranks, "first_frame"), last = Count(ranks, "last_frame");
                Require(first > overwritten + trimmed && last <= frames - drops && last - first + 1 >= samples,
                    "Percentiles refer to missing frames.");
                p50 = ranks.GetProperty("p50_ticks").GetUInt64();
                p95 = ranks.GetProperty("p95_ticks").GetUInt64();
                p99 = ranks.GetProperty("p99_ticks").GetUInt64();
                Require(min <= p50 && p50 <= p95 && p95 <= p99 && p99 <= max &&
                    (samples > 1 || p50 == p99) && (samples > 19 || p95 == p99) &&
                    (!full || (samples > 2 || p50 == min) && (samples > 99 || p99 == max)),
                    "Inconsistent percentile values.");
            }

            long previous = hitches;
            CheckThreshold(hitches, (ulong)((data.Frequency - 1) / 20));
            foreach (int fps in new[] { 30, 60, 120 })
            {
                string key = "over_" + fps.ToString(Invariant) + "fps_budget";
                long count = Count(r, key);
                Require(count >= previous && count <= valid, "Inconsistent frame budgets.");
                previous = count;
                if (valid == 0) Null(r, key + "_percent");
                else Require(Near(r.GetProperty(key + "_percent").GetDouble(), count * 100d / valid), "Invalid budget percentage.");
                CheckThreshold(count, (ulong)(data.Frequency / fps));
            }

            void CheckThreshold(long count, ulong threshold)
            {
                if (valid == 0) return;
                Require((count > 0) == (max > threshold) && (count == valid) == (min > threshold),
                    "Frame extrema contradict threshold counts.");
                // Whole-capture threshold counts constrain ranks only when
                // every valid frame is retained.
                if (!full) return;
                long below = valid - count;
                Require((p50 > threshold) == (50 * valid > 100 * below) &&
                    (p95 > threshold) == (95 * valid > 100 * below) &&
                    (p99 > threshold) == (99 * valid > 100 * below), "Percentiles contradict threshold counts.");
            }
        }

        /// <summary>Checks the measurement contract and derives each provider's expected observation count.</summary>
        private static void Capabilities(CheckpointData data)
        {
            var r = data.Manifest;
            var c = r.GetProperty("capabilities");
            foreach (string key in new[] { "game_version", "unity_version", "graphics_api", "compatibility" })
                Description(c.GetProperty(key).GetString(), 96);
            foreach (string key in new[] { "width_px", "height_px", "target_fps", "vsync_count" })
                if (c.GetProperty(key).ValueKind != JsonValueKind.Null) _ = c.GetProperty(key).GetInt32();
            if (c.GetProperty("frame_timing_enabled").ValueKind != JsonValueKind.Null)
                _ = c.GetProperty("frame_timing_enabled").GetBoolean();
            string? hash = c.GetProperty("scripts_sha256").GetString(), issue = c.GetProperty("gpu_timing_issue").GetString();
            Require((hash == null || hash.Length == 64 && hash.All(Uri.IsHexDigit)) &&
                (issue == null || issue == "unverified_wine_d3d12_clock") &&
                Text(c, "gpu_alignment") == "receipt_only" && Text(c, "measurement") == "frame_interval" &&
                Count(c, "hitch_threshold_ms") == 50 && Count(c, "frame_capacity") == CaptureHistory.FrameCapacity &&
                Count(c, "gpu_capacity") == CaptureHistory.GpuCapacity && Count(c, "bookmark_capacity") == MarkerHistory.Capacity &&
                Count(c, "automatic_event_capacity") == MarkerHistory.Capacity && Count(c, "segment_capacity") == 512,
                "Inconsistent measurement capabilities.");

            long frames = Count(r, "total_frames"), gpu = Ring(r, "gpu_samples", "gpu_overwritten", CaptureHistory.GpuCapacity);
            long memory = Ring(r, "memory_samples", "memory_overwritten", 7200);
            long trends = Ring(r, "trend_buckets", "trends_overwritten", 120);
            Require(gpu <= frames && (decimal)trends <= (decimal)frames + memory &&
                (trends > 0) == (frames > 0 || memory > 0), "Invalid sample coverage.");
            var seen = new HashSet<Metric>();
            foreach (var provider in c.GetProperty("providers").EnumerateArray())
            {
                string id = Text(provider, "id");
                Require(Enum.TryParse(id, out Metric metric) && metric >= Metric.MainThread &&
                    metric <= Metric.WorkingSet && metric.ToString() == id && seen.Add(metric), "Invalid provider ID.");
                var definition = CounterCatalog.Describe(metric);
                Require(Text(provider, "source") == definition.Source && Text(provider, "name") == definition.Name &&
                    Text(provider, "unit") == definition.Unit && Text(provider, "cadence") == definition.Cadence,
                    "Invalid provider definition.");
                long expected = metric == Metric.Gpu ? gpu : metric >= Metric.GcUsed ? memory : frames - Count(r, "tail_frame_drops");
                Provider(data, provider, metric, expected, issue);
            }
            Require(seen.Count == (int)Metric.WorkingSet + 1, "Missing measurement provider.");
        }

        /// <summary>Decodes a canonical missing-sample reason, with null representing a valid observation.</summary>
        private static Missing Reason(string? reason)
        {
            if (reason == null) return Missing.None;
            Require(Enum.TryParse(reason, out Missing value) && value != Missing.None &&
                Enum.IsDefined(typeof(Missing), value) && reason == value.ToString(), "Invalid provider reason.");
            return value;
        }

        /// <summary>Checks provider counts, change ticks, and memory endpoints against the expected coverage.</summary>
        private static void Provider(CheckpointData data, JsonElement p, Metric metric, long expected, string? gpuIssue)
        {
            long valid = Count(p, "valid"), missing = Count(p, "unavailable"), changes = Count(p, "status_changes");
            string? reason = p.GetProperty("reason").GetString();
            bool limited = metric == Metric.Gpu && gpuIssue != null && reason == gpuIssue;
            var latest = limited ? Missing.None : Reason(reason);
            string state = limited ? "limited" : latest == Missing.None ? "available" :
                latest == Missing.Unavailable || latest == Missing.NoSample ? "unverified" : "unavailable";
            Require(Text(p, "state") == state && (decimal)valid + missing == expected &&
                changes <= Math.Max(0, expected - 1) &&
                (expected == 0 ? latest == Missing.Unavailable : latest == Missing.None ? valid > 0 : missing > 0) &&
                !(metric == Metric.Gpu && gpuIssue != null && state == "available"), "Inconsistent provider coverage.");
            if (missing == 0) Absent(p, "last_failure");
            else
            {
                var failure = Reason(Text(p, "last_failure"));
                Require(latest == Missing.None || latest == failure, "Contradictory provider failure.");
            }
            if (changes == 0) Absent(p, "last_change_ticks");
            if (metric < Metric.GcUsed || valid == 0)
                Absent(p, "first", "last", "minimum", "maximum", "first_ticks", "last_ticks", "minimum_ticks",
                    "maximum_ticks", "net_change");
            if (expected == 0)
            {
                Absent(p, "first_observation_ticks", "last_observation_ticks", "initial_reason");
                return;
            }
            long Tick(string name) => p.GetProperty(name).GetInt64();
            long start = Tick("first_observation_ticks"), end = Tick("last_observation_ticks");
            var firstReason = Reason(p.GetProperty("initial_reason").GetString());
            Require(start >= data.StartTicks && end >= start && end <= data.CutoffTicks && (expected > 1 || start == end) &&
                (metric < Metric.GcUsed || (decimal)end - start >= (decimal)(expected - 1) * data.Frequency) &&
                (firstReason == Missing.None ? valid > 0 : missing > 0) &&
                (changes == 0 ? firstReason == latest && (valid == 0 || missing == 0) :
                    missing > 0 && Tick("last_change_ticks") >= start && Tick("last_change_ticks") <= end &&
                    (changes > 1 || firstReason != latest)), "Invalid provider timeline.");
            if (metric < Metric.GcUsed || valid == 0) return;
            long first = Count(p, "first"), last = Count(p, "last"), min = Count(p, "minimum"), max = Count(p, "maximum");
            long a = Tick("first_ticks"), b = Tick("last_ticks");
            Require(min <= first && first <= max && min <= last && last <= max && start <= a && a <= b && b <= end &&
                Tick("minimum_ticks") >= a && Tick("minimum_ticks") <= b &&
                Tick("maximum_ticks") >= a && Tick("maximum_ticks") <= b &&
                (a == start) == (firstReason == Missing.None) && (b == end) == (latest == Missing.None) &&
                (decimal)b - a >= (decimal)(valid - 1) * data.Frequency, "Inconsistent memory samples.");
            if (valid == 1)
            {
                Null(p, "net_change");
                Require(min == max && a == b, "Inconsistent single memory observation.");
            }
            else Require(Tick("net_change") == last - first, "Invalid memory change.");
        }

        /// <summary>Checks segment and marker order and reconciles retained rows with the recorded loss counts.</summary>
        private static void Timeline(CheckpointData data, CaptureTimebase clock)
        {
            var root = data.Manifest;
            long total = Count(root, "segment_count");
            var list = root.GetProperty("segments");
            int length = list.GetArrayLength();
            Require(total > 0 && length >= Math.Min(512, total) && length <= 512 + 2 * MarkerHistory.Capacity +
                (data.Sequence == 0 ? CaptureHistory.FrameCapacity + 7200 + 120 : 0) &&
                total - length == Count(root, "segments_omitted"), "Invalid segment coverage.");
            var segments = list.EnumerateArray().ToArray();
            var older = new HashSet<long>();
            long previous = 0, time = data.StartTicks;
            foreach (var segment in segments)
            {
                long id = Count(segment, "segment"), tick = segment.GetProperty("start_ticks").GetInt64();
                string? boundary = segment.GetProperty("frame_boundary").GetString();
                Require(id > previous && id <= total && (id <= total - 511 || id == previous + 1) &&
                    tick >= time && tick <= data.CutoffTicks && (id != 1 || tick == data.StartTicks) &&
                    Count(segment, "start_us") == clock.ToMicroseconds(tick) &&
                    (boundary == null || boundary == "player_loop_start" || boundary == "update_fallback") &&
                    segment.GetProperty("possible_misalignment").GetBoolean() == (boundary == "update_fallback"),
                    "Invalid segment order, timestamp, or frame source.");
                if (id <= total - 512) older.Add(id);
                previous = id;
                time = tick;
            }
            Require(previous == total, "Missing current segment.");

            long events = Ring(root, "automatic_events", "automatic_events_overwritten", MarkerHistory.Capacity);
            long bookmarks = Ring(root, "bookmarks", "bookmarks_overwritten", MarkerHistory.Capacity);
            long lost = Count(root, "automatic_events_overwritten"), ordinal = Count(root, "bookmarks_overwritten");
            long missingHitches = Count(root, "hitches"), missingChanges = data.Transitions;
            int missingTransfers = root.TryGetProperty("manual_takeover", out var transfer) &&
                Text(transfer, "recorder_state") != "frozen" ? 1 : 0;
            long frames = Count(root, "total_frames"), previousHitch = 0;
            var csv = new CaptureCsv(data.MarkerHeader, CheckpointSnapshot.MarkerHeader);
            int index = 0, seen = 0;
            time = data.StartTicks;
            var context = data.InitialContext;
            // A gap in the automatic ring can hide a scenario transition.
            // Resume continuity checks once a retained automatic event establishes the context.
            bool track = lost == 0;
            foreach (string line in data.MarkerRows)
            {
                csv.Read(line);
                long segment = csv.Long("segment"), tick = csv.Long("ticks");
                while (index < length && Count(segments[index], "segment") < segment) index++;
                Require(index < length && Count(segments[index], "segment") == segment &&
                    tick >= time && tick >= segments[index].GetProperty("start_ticks").GetInt64() &&
                    tick <= (index + 1 == length ? data.CutoffTicks : segments[index + 1].GetProperty("start_ticks").GetInt64()) &&
                    csv.Long("time_us") == clock.ToMicroseconds(tick) &&
                    csv.Real("elapsed_seconds") is double elapsed && Near(elapsed, Elapsed(data, tick)) &&
                    csv["coverage"] == "baseline", "Invalid marker timeline.");
                older.Remove(segment);
                time = tick;
                // An early bookmark may precede the first heartbeat that names this boundary.
                string? source = segments[index].GetProperty("frame_boundary").GetString();
                Require(csv["frame_boundary"] == "" || csv["frame_boundary"] == source, "Conflicting marker boundary.");
                var kind = csv.Token<MarkerKind>("kind");
                var current = Context(csv["context"], csv["detection"], Label(csv["title"]));
                var before = current;
                if (kind == MarkerKind.ScenarioChanged)
                {
                    before = Context(csv["previous_context"], csv["previous_detection"], Label(csv["previous_title"]));
                    Require(before.Confirmed && current.Confirmed && !Refines(before, current) &&
                        (before.Kind != current.Kind || current.Title != null), "Invalid scenario transition.");
                    missingChanges--;
                }
                else Empty(csv, "previous_context", "previous_detection", "previous_title");
                if (track) Require(Refines(context, before), "Inconsistent marker context.");
                context = current;
                bool user = kind == MarkerKind.Manual || kind == MarkerKind.External;
                Mission(csv, frames, kind);
                if (user)
                {
                    Bookmark(csv, kind, checked(++ordinal));
                    continue;
                }
                track = true;
                seen++;
                Require(csv["origin"] == "automatic", "Invalid automatic event origin.");
                Empty(csv, "marker_ref", "label", "category", "note", "created_at", "received_at", "applied_at");
                if (kind == MarkerKind.ManualTakeover) missingTransfers--;
                if (kind != MarkerKind.Hitch)
                {
                    Empty(csv, "start_ticks", "frame");
                    continue;
                }
                long start = csv.Long("start_ticks"), frame = csv.Long("frame");
                decimal duration = (decimal)tick - start;
                Require(frame > previousHitch && start >= segments[index].GetProperty("start_ticks").GetInt64() &&
                    duration * 20 >= data.Frequency && duration <= root.GetProperty("worst_ticks").GetUInt64() &&
                    csv["frame_boundary"] == (source ?? ""), "Invalid hitch marker.");
                previousHitch = frame;
                missingHitches--;
            }
            Require((data.Sequence == 0 || older.Count == 0) && ordinal == bookmarks && seen == events - lost &&
                missingChanges >= 0 && missingHitches >= 0 && missingTransfers >= 0 &&
                (decimal)missingChanges + missingHitches + missingTransfers <= lost,
                "Missing or duplicated retained markers.");
            Require((!track || Refines(context, data.LatestContext)) &&
                (data.Transitions == 0 ? Refines(data.InitialContext, data.LatestContext) :
                    data.InitialContext.Kind != ScenarioKind.Disabled && data.LatestContext.Confirmed),
                "Inconsistent scenario history.");
        }

        /// <summary>Recognizes context continuity when detection first confirms the scenario or fills in its title.</summary>
        private static bool Refines(ScenarioContext from, ScenarioContext to) =>
            from.Kind == ScenarioKind.Unknown && to.Confirmed ||
            from.Kind == to.Kind && (from.Title == null || from.Title == to.Title);

        /// <summary>Rejects data in columns that must be empty for the marker kind.</summary>
        private static void Empty(CaptureCsv csv, params string[] keys)
        {
            foreach (string key in keys) Require(csv[key].Length == 0, "Unexpected marker " + key);
        }

        /// <summary>Decodes a spreadsheet-protected CSV cell, returning null for an empty cell.</summary>
        internal static string? Label(string cell)
        {
            if (cell.Length == 0) return null;
            bool escaped = cell[0] == '\'';
            string value = escaped ? cell.Substring(1) : cell;
            string trimmed = value.TrimStart();
            bool protectedText = value.StartsWith("'", StringComparison.Ordinal) ||
                trimmed.Length > 0 && "=+-@".IndexOf(trimmed[0]) >= 0;
            Require(escaped == protectedText, "Invalid CSV label protection.");
            return value;
        }

        /// <summary>Validates bookmark numbering, descriptions, and timestamps for manual and external origins.</summary>
        private static void Bookmark(CaptureCsv csv, MarkerKind kind, long ordinal)
        {
            string? label = Label(csv["label"]), category = Label(csv["category"]);
            bool external = kind == MarkerKind.External;
            Require(csv["origin"] == (external ? "external" : "manual") &&
                csv["marker_ref"] == "M" + ordinal.ToString("D4", Invariant) &&
                label != null && category != null && Stamp("applied_at"), "Invalid bookmark metadata.");
            Description(label, 96);
            Description(category, 32);
            Description(Label(csv["note"]), 256);
            Empty(csv, "start_ticks");
            if (external) Require(Stamp("created_at") && Stamp("received_at"), "Invalid external bookmark timestamp.");
            else Empty(csv, "created_at", "received_at");

            bool Stamp(string name) => DateTimeOffset.TryParseExact(csv[name], "O", Invariant, DateTimeStyles.None, out _);
        }

        /// <summary>Checks marker frame and mission fields, allowing achieved compression only on a hitch during play.</summary>
        private static void Mission(CaptureCsv csv, long frames, MarkerKind kind)
        {
            long? frame = csv.Optional("frame");
            var status = csv.Token<MissionStatus>("mission_status");
            double? seconds = csv.Real("mission_seconds"), speed = csv.Real("requested_compression");
            double? achieved = csv.Real("achieved_compression");
            bool known = status == MissionStatus.Paused || status == MissionStatus.Playing;
            Require((frame.HasValue ? frame >= 1 && frame <= frames : status == MissionStatus.Unavailable) &&
                (known ? seconds >= 0 && speed >= 0 : seconds == null && speed == null) &&
                (achieved == null || kind == MarkerKind.Hitch && status == MissionStatus.Playing && achieved >= 0),
                "Inconsistent marker frame or mission context.");
        }
    }
}
