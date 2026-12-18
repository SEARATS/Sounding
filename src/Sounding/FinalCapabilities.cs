// Sounding · Historical capabilities
//
// Purpose
//   Explain what each provider could measure during a recording.
// Responsibilities
//   Write the recorded environment, coverage, and provider histories. Read
//   the optional report against the manifest and its compact capability fields.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Sounding
{
    // Supplementary evidence for a single final. The manifest remains independently
    // usable when this file is missing, incompatible, or damaged.
    internal static class FinalCapabilities
    {
        private const string FileType = "sounding.capture.capabilities";
        private const int PluginLimit = 64;
        internal const int MaximumBytes = 128 * 1024;

#if !SOUNDING_READER
        /// <summary>Writes the recording’s environment, coverage, and bounded provider histories.</summary>
        internal static void Write(Stream stream, FrozenCapture capture, CaptureManifest manifest)
        {
            var json = new Utf8JsonWriter(stream);
            json.WriteStartObject();
            json.WriteString("file_type", FileType);
            json.WriteString("schema_version", "2.0");
            json.WriteString("sounding_version", manifest.Version);
            json.WriteString("session_guid", capture.LastSegment.SessionId);
            json.WriteString("session_ref", manifest.SessionRef);
            json.WriteString("capture_guid", capture.LastSegment.CaptureId);
            json.WriteString("capture_ref", manifest.CaptureRef);
            json.WriteNumber("start_ticks", capture.StartTicks);
            json.WriteNumber("cutoff_ticks", capture.CutoffTicks);
            json.WriteNumber("frequency_hz", capture.Timebase.Frequency);
            json.WriteString("mode", capture.Mode.WireName());
            json.WriteString("preset", capture.History.Focused == null ? "baseline" : "focused");
            json.WriteBoolean("detail_enabled", manifest.Detail);
            Optional(json, "checkpoint_interval", manifest.CheckpointInterval);
            Optional(json, "checkpoint_limit", manifest.CheckpointLimit);
            EnvironmentInfo(json, manifest);
            Coverage(json, capture);
            json.WriteStartArray("providers");
            for (var key = Metric.MainThread; key <= Metric.WorkingSet; key++)
            {
                Provider(json, key, capture.Measurements, key == Metric.Gpu ? manifest.GpuTimingIssue : null);
                if ((int)key % 4 == 3) json.Flush();
            }
            json.WriteEndArray();
            json.WriteEndObject();
            json.Dispose();
        }

        /// <summary>Writes the named integer or an explicit JSON null.</summary>
        private static void Optional(Utf8JsonWriter json, string key, long? value)
        {
            if (value.HasValue) json.WriteNumber(key, value.Value);
            else json.WriteNull(key);
        }

        /// <summary>Writes the recorded environment and reports how many plugin IDs exceeded the report limit.</summary>
        private static void EnvironmentInfo(Utf8JsonWriter json, CaptureManifest m)
        {
            // CaptureManifest.Create already applied the recording host's privacy filter.
            json.WriteStartObject("environment");
            json.WriteString("game_version", m.GameVersion);
            json.WriteString("unity_version", m.Unity);
            json.WriteString("scripts_sha256", m.Hash);
            json.WriteString("keel_version", m.KeelVersion);
            json.WriteString("bepinex_version", m.BepInExVersion);
            json.WriteString("writer_assembly", m.WriterAssembly);
            json.WriteString("player_os", m.PlayerOs);
            json.WriteString("player_arch", m.Architecture);
            json.WriteString("host_os", m.Host);
            json.WriteString("compatibility", m.Compatibility);
            json.WriteString("graphics_api", m.Graphics);
            Optional(json, "width_px", m.Width);
            Optional(json, "height_px", m.Height);
            Optional(json, "target_fps", m.FrameCap);
            Optional(json, "vsync_count", m.VSync);
            if (m.TimingEnabled.HasValue) json.WriteBoolean("frame_timing_enabled", m.TimingEnabled.Value);
            else json.WriteNull("frame_timing_enabled");
            json.WriteString("gpu_alignment", m.GpuAlignment);
            json.WriteString("gpu_timing_issue", m.GpuTimingIssue);
            json.WriteString("linux_rss", m.Rss);
            json.WriteString("unit_count", m.Units);
            if (m.PluginIds == null) json.WriteNull("bepinex_plugin_ids");
            else
            {
                json.WriteStartArray("bepinex_plugin_ids");
                foreach (string id in m.PluginIds.Take(PluginLimit)) json.WriteStringValue(id);
                json.WriteEndArray();
            }
            json.WriteNumber("plugin_ids_omitted", Math.Max(0, (m.PluginIds?.Length ?? 0) - PluginLimit));
            json.WriteEndObject();
        }

        /// <summary>Describes the recording’s measurement limits, observed time, and losses alongside retained counts.</summary>
        private static void Coverage(Utf8JsonWriter json, FrozenCapture capture)
        {
            json.WriteStartObject("coverage");
            json.WriteString("measurement", "frame_interval");
            json.WriteString("unit", "ticks");
            json.WriteNumber("hitch_threshold_ms", 50);
            json.WriteStartArray("budgets_fps");
            json.WriteNumberValue(30);
            json.WriteNumberValue(60);
            json.WriteNumberValue(120);
            json.WriteEndArray();
            json.WriteNumber("frame_capacity", CaptureHistory.FrameCapacity);
            json.WriteNumber("gpu_capacity", CaptureHistory.GpuCapacity);
            json.WriteNumber("memory_capacity", 7200);
            json.WriteNumber("trend_capacity", 120);
            json.WriteNumber("automatic_event_capacity", MarkerHistory.Capacity);
            json.WriteNumber("bookmark_capacity", MarkerHistory.Capacity);
            json.WriteNumber("segment_capacity", capture.Measurements.Segments.Length);
            json.WriteNumber("transition_capacity_per_provider", CheckpointMeasurements.TransitionCapacity);
            json.WriteNumber("segment_count", capture.LastSegment.Number);
            json.WriteString("last_frame_boundary", capture.LastSegment.BoundaryLabel);
            json.WriteBoolean("possible_misalignment", capture.LastSegment.PossibleFrameMisalignment);
            json.WriteNumber("total_frames", capture.TotalFrames);
            json.WriteNumber("valid_frames", capture.Measurements.Valid);
            json.WriteNumber("observed_ticks", capture.TotalTicks);
            ulong elapsed = unchecked((ulong)(capture.CutoffTicks - capture.StartTicks));
            json.WriteNumber("unobserved_ticks", elapsed - capture.TotalTicks);
            json.WriteNumber("frame_discontinuities", capture.Measurements.Discontinuities);
            json.WriteNumber("frames", capture.Frames.Count);
            json.WriteNumber("frames_overwritten", capture.Frames.Overwritten);
            json.WriteNumber("frames_trimmed", capture.TrimmedFrames);
            json.WriteNumber("tail_frame_drops", capture.TailFrameDrops);
            json.WriteBoolean("short_prehistory", capture.ShortPrehistory);
            json.WriteNumber("memory_samples", capture.Memory.Count);
            json.WriteNumber("memory_overwritten", capture.Memory.Overwritten);
            json.WriteNumber("gpu_samples", capture.Gpu.Count);
            json.WriteNumber("gpu_overwritten", capture.Gpu.Overwritten);
            json.WriteNumber("trends_overwritten", capture.Trends.Overwritten);
            json.WriteNumber("automatic_events_overwritten", capture.Automatic.Overwritten);
            json.WriteNumber("bookmarks_overwritten", capture.Bookmarks.Overwritten);
            json.WriteEndObject();
        }

#endif
        /// <summary>Maps a missing reason or known limitation to the report’s provider state.</summary>
        private static string State(Missing reason, string? limitation) =>
            reason == Missing.None ? limitation == null ? "available" : "limited" :
            reason == Missing.Unavailable || reason == Missing.NoSample ? "unverified" : "unavailable";

        /// <summary>Uses the failure reason for an absent reading and any known limitation for an available reading.</summary>
        private static string? Reason(Missing reason, string? limitation) =>
            reason == Missing.None ? limitation : reason.ToString();

#if !SOUNDING_READER
        /// <summary>Writes cumulative provider counts, the retained transition suffix, and failure totals by reason.</summary>
        private static void Provider(Utf8JsonWriter json, Metric key, CheckpointMeasurements measurements, string? limitation)
        {
            var definition = CounterCatalog.Describe(key);
            var p = measurements.Providers[(int)key];
            bool observed = p.Valid > 0 || p.Unavailable > 0;
            json.WriteStartObject();
            json.WriteString("id", key.ToString());
            json.WriteString("source", definition.Source);
            json.WriteString("name", definition.Name);
            json.WriteString("unit", definition.Unit);
            json.WriteString("cadence", definition.Cadence);
            json.WriteNumber("valid", p.Valid);
            json.WriteNumber("unavailable", p.Unavailable);
            Optional(json, "first_observation_ticks", observed ? p.Started : (long?)null);
            Optional(json, "last_observation_ticks", observed ? p.Observed : (long?)null);
            json.WriteString("initial_state", State(p.Initial, limitation));
            json.WriteString("initial_reason", Reason(p.Initial, limitation));
            json.WriteString("state", State(p.Latest, limitation));
            json.WriteString("reason", Reason(p.Latest, limitation));
            json.WriteNumber("status_changes", p.Changes);
            long omitted = Math.Max(0, p.Changes - CheckpointMeasurements.TransitionCapacity);
            json.WriteNumber("omitted_transitions", omitted);
            json.WriteStartArray("transitions");
            for (long index = omitted; index < p.Changes; index++)
            {
                var change = measurements.Change(key, index);
                json.WriteStartObject();
                json.WriteNumber("observation", change.Observation);
                json.WriteNumber("ticks", change.Ticks);
                json.WriteString("state", State(change.Reason, limitation));
                json.WriteString("reason", Reason(change.Reason, limitation));
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("failures");
            for (var reason = Missing.Unavailable; reason <= Missing.UnverifiedPlatform; reason++)
            {
                var failure = measurements.Failures(key, reason);
                if (failure.Count == 0) continue;
                json.WriteStartObject();
                json.WriteString("reason", reason.ToString());
                json.WriteNumber("count", failure.Count);
                json.WriteNumber("first_ticks", failure.First);
                json.WriteNumber("last_ticks", failure.Last);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
#endif

        /// <summary>Reports whether the capability file agrees with the manifest evidence after parsing.</summary>
        internal static bool Validate(string path, CaptureManifest manifest, JsonElement root) =>
            Read(path, manifest, root).HasValue;

        /// <summary>Reads capability evidence from the directory containing the supplied file path.</summary>
        internal static JsonElement? Read(string path, CaptureManifest manifest, JsonElement root)
        {
            try
            {
                using var source = RecordingSource.Open(Path.GetDirectoryName(Path.GetFullPath(path))!);
                return Read(source, manifest, root);
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException ||
                error is UnauthorizedAccessException) { return null; }
        }

        /// <summary>Returns a detached report if its schema, identity, and recorded evidence agree.</summary>
        /// <remarks>
        /// Interpret the report against the stored manifest without consulting the current host or loader.
        /// Missing, incompatible, or damaged reports return null. The caller controls digest verification.
        /// </remarks>
        internal static JsonElement? Read(RecordingSource source, CaptureManifest manifest, JsonElement root)
        {
            try
            {
                var bytes = source.ReadBytes("capabilities.json", MaximumBytes);
                using var doc = JsonDocument.Parse(bytes);
                var report = doc.RootElement;
                CheckpointReader.Unique(report);
                ValidateReport(report, manifest, root);
                return report.Clone();
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException ||
                error is UnauthorizedAccessException || error is JsonException || error is KeyNotFoundException ||
                error is InvalidOperationException || error is FormatException || error is OverflowException ||
                error is ArgumentException) { return null; }
        }

        /// <summary>Rejects evidence that conflicts with the manifest or violates the report format.</summary>
        private static void Require(bool valid)
        {
            if (!valid) throw new InvalidDataException("Inconsistent supplementary capability evidence.");
        }

        /// <summary>Compares the kind and scalar value of each named field, including explicit nulls.</summary>
        private static void Same(JsonElement detail, JsonElement summary, params string[] keys)
        {
            foreach (var key in keys)
            {
                var a = detail.GetProperty(key);
                var b = summary.GetProperty(key);
                Require(a.ValueKind == b.ValueKind);
                if (a.ValueKind == JsonValueKind.String) Require(a.GetString() == b.GetString());
                else if (a.ValueKind == JsonValueKind.Number) Require(a.GetDecimal() == b.GetDecimal());
                else Require(a.ValueKind == JsonValueKind.True || a.ValueKind == JsonValueKind.False ||
                    a.ValueKind == JsonValueKind.Null);
            }
        }

        /// <summary>Reconciles the environment, coverage, and provider detail with the compact manifest evidence.</summary>
        private static void ValidateReport(JsonElement report, CaptureManifest m, JsonElement root)
        {
            string? schema = report.GetProperty("schema_version").GetString();
            Require(report.GetProperty("file_type").GetString() == FileType &&
                Version.TryParse(schema, out var version) && version.Major == 2 && version.Build == -1 &&
                version.ToString() == schema && report.GetProperty("detail_enabled").GetBoolean() == m.Detail);
            Same(report, root, "session_guid", "session_ref", "capture_guid", "capture_ref", "sounding_version",
                "mode", "preset", "start_ticks", "cutoff_ticks", "frequency_hz", "checkpoint_interval", "checkpoint_limit");
            var compact = root.GetProperty("capabilities");
            var environment = report.GetProperty("environment");
            Same(environment, compact, "game_version", "unity_version", "scripts_sha256", "compatibility", "graphics_api",
                "width_px", "height_px", "target_fps", "vsync_count", "frame_timing_enabled", "gpu_alignment", "gpu_timing_issue");
            string? Text(string key) => environment.GetProperty(key).GetString();
            Require(Text("keel_version") == m.KeelVersion && Text("bepinex_version") == m.BepInExVersion &&
                Text("writer_assembly") == m.WriterAssembly && Text("player_os") == m.PlayerOs &&
                Text("player_arch") == m.Architecture && Text("host_os") == m.Host && Text("linux_rss") == m.Rss &&
                Text("unit_count") == m.Units && environment.GetProperty("plugin_ids_omitted").GetInt32() ==
                Math.Max(0, (m.PluginIds?.Length ?? 0) - PluginLimit));
            var ids = environment.GetProperty("bepinex_plugin_ids");
            Require(m.PluginIds == null ? ids.ValueKind == JsonValueKind.Null :
                ids.EnumerateArray().Select(id => id.GetString()).SequenceEqual(m.PluginIds.Take(PluginLimit)));

            var coverage = report.GetProperty("coverage");
            Same(coverage, compact, "measurement", "hitch_threshold_ms", "frame_capacity", "gpu_capacity",
                "automatic_event_capacity", "bookmark_capacity", "segment_capacity");
            Same(coverage, root, "segment_count", "total_frames", "valid_frames", "observed_ticks", "unobserved_ticks",
                "frame_discontinuities", "frames", "frames_overwritten", "frames_trimmed", "tail_frame_drops",
                "short_prehistory", "memory_samples", "memory_overwritten", "gpu_samples", "gpu_overwritten",
                "trends_overwritten", "automatic_events_overwritten", "bookmarks_overwritten");
            var segments = root.GetProperty("segments");
            Require(segments.GetArrayLength() != 0);
            var last = segments[segments.GetArrayLength() - 1];
            Require(coverage.GetProperty("last_frame_boundary").GetString() == last.GetProperty("frame_boundary").GetString() &&
                coverage.GetProperty("possible_misalignment").GetBoolean() == last.GetProperty("possible_misalignment").GetBoolean() &&
                coverage.GetProperty("unit").GetString() == "ticks" && coverage.GetProperty("memory_capacity").GetInt32() == 7200 &&
                coverage.GetProperty("trend_capacity").GetInt32() == 120 &&
                coverage.GetProperty("budgets_fps").EnumerateArray().Select(item => item.GetInt32()).SequenceEqual(new[] { 30, 60, 120 }));
            int capacity = coverage.GetProperty("transition_capacity_per_provider").GetInt32();
            Require(capacity == CheckpointMeasurements.TransitionCapacity);
            var expected = compact.GetProperty("providers").EnumerateArray()
                .ToDictionary(item => item.GetProperty("id").GetString()!, StringComparer.Ordinal);
            foreach (var detail in report.GetProperty("providers").EnumerateArray())
            {
                string id = detail.GetProperty("id").GetString()!;
                var summary = expected[id];
                expected.Remove(id);
                Same(detail, summary, "name", "source", "unit", "cadence", "valid", "unavailable", "status_changes", "state", "reason");
                ValidateHistory(detail, summary, capacity, id == "Gpu" ? Text("gpu_timing_issue") : null);
            }
            Require(expected.Count == 0);
        }

        /// <summary>Maps a null or the stated limitation to an available reading and checks any missing reason.</summary>
        private static Missing Parse(string? value, string? limitation = null)
        {
            if (value == null || value == limitation) return Missing.None;
            Require(Enum.TryParse(value, out Missing result) && Enum.IsDefined(typeof(Missing), result) &&
                result != Missing.None && result.ToString() == value);
            return result;
        }

        /// <summary>Checks the retained transition suffix and failure totals against the provider’s observation range.</summary>
        private static void ValidateHistory(JsonElement detail, JsonElement summary, int capacity, string? limitation)
        {
            long valid = detail.GetProperty("valid").GetInt64(), missing = detail.GetProperty("unavailable").GetInt64();
            long total = checked(valid + missing), changes = detail.GetProperty("status_changes").GetInt64();
            long omitted = detail.GetProperty("omitted_transitions").GetInt64();
            var transitions = detail.GetProperty("transitions");
            Require(omitted == Math.Max(0, changes - capacity) && transitions.GetArrayLength() == changes - omitted);
            long start = 0, end = 0;
            Missing initial = Missing.Unavailable;
            if (total > 0)
            {
                Same(detail, summary, "first_observation_ticks", "last_observation_ticks");
                start = summary.GetProperty("first_observation_ticks").GetInt64();
                end = summary.GetProperty("last_observation_ticks").GetInt64();
                initial = Parse(summary.GetProperty("initial_reason").GetString());
            }
            else Require(detail.GetProperty("first_observation_ticks").ValueKind == JsonValueKind.Null &&
                detail.GetProperty("last_observation_ticks").ValueKind == JsonValueKind.Null);
            Require(detail.GetProperty("initial_state").GetString() == State(initial, limitation) &&
                detail.GetProperty("initial_reason").GetString() == Reason(initial, limitation));

            var failures = new Dictionary<Missing, CheckpointMeasurements.Failure>();
            long sum = 0, lastFailure = long.MinValue;
            foreach (var failure in detail.GetProperty("failures").EnumerateArray())
            {
                var reason = Parse(failure.GetProperty("reason").GetString());
                var f = new CheckpointMeasurements.Failure
                {
                    Count = failure.GetProperty("count").GetInt64(),
                    First = failure.GetProperty("first_ticks").GetInt64(),
                    Last = failure.GetProperty("last_ticks").GetInt64()
                };
                Require(reason != Missing.None && f.Count > 0 && f.First >= start && f.First <= f.Last && f.Last <= end &&
                    (f.Count > 1 || f.First == f.Last) && failures.TryAdd(reason, f));
                sum = checked(sum + f.Count);
                lastFailure = Math.Max(lastFailure, f.Last);
            }
            Require(sum == missing);
            if (missing > 0) Require(failures[Parse(summary.GetProperty("last_failure").GetString())].Last == lastFailure);
            if (total == 0) return;

            // Each retained change starts a run. If the middle was omitted, the first
            // observation and retained suffix still give lower bounds for each reason.
            long position = 1, ticks = start;
            Missing status = initial;
            bool gap = omitted > 0;
            if (gap) Account(1);
            foreach (var change in transitions.EnumerateArray())
            {
                long next = change.GetProperty("observation").GetInt64(), at = change.GetProperty("ticks").GetInt64();
                var reason = Parse(change.GetProperty("reason").GetString(), limitation);
                Require(next > position && next <= total && at >= ticks && at <= end && (next < total || at == end) &&
                    (gap ? next >= omitted + 2 : status != reason) &&
                    change.GetProperty("state").GetString() == State(reason, limitation) &&
                    change.GetProperty("reason").GetString() == Reason(reason, limitation));
                if (!gap) Account(next - position);
                gap = false;
                position = next;
                ticks = at;
                status = reason;
            }
            Require((changes == 0 || ticks == summary.GetProperty("last_change_ticks").GetInt64()) &&
                State(status, limitation) == detail.GetProperty("state").GetString() &&
                Reason(status, limitation) == detail.GetProperty("reason").GetString());
            if (status != Missing.None) Require(failures[status].Last == end);
            Account(total - position + 1);

            void Account(long count)
            {
                if (status == Missing.None)
                {
                    valid -= count;
                    Require(valid >= 0);
                    return;
                }
                var f = failures[status];
                Require(f.First <= ticks && ticks <= f.Last && f.Count >= count);
                f.Count -= count;
                failures[status] = f;
            }
        }
    }
}
