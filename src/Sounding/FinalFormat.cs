// Sounding · Final recording format
//
// Purpose
//   Connect the final manifest to the common cumulative recording schema.
// Responsibilities
//   Combine final metadata and retained measurement tables with the shared
//   manifest, markers, and phases. Check statistics against available rows.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Sounding
{
    // The final summary and percentiles describe retained frames. Cumulative fields
    // describe the full recording, including observations lost from retained tables.
    internal static class FinalFormat
    {
#if !SOUNDING_READER
        /// <summary>Writes retained measurement rows, shared checkpoint-format evidence, and the final capability report.</summary>
        internal static void Write(FrozenCapture capture, CaptureManifest manifest, Action<string, Action<Stream>> save)
        {
            CaptureTables.Write(capture, manifest, save);
            new CheckpointSnapshot(capture, manifest).Write(save);
            save("capabilities.json", output => FinalCapabilities.Write(output, capture, manifest));
        }

        /// <summary>Adds final publication metadata and table counts to the shared manifest.</summary>
        internal static void Metadata(Utf8JsonWriter json, CaptureManifest m)
        {
            void Number(string key, long? value)
            {
                if (value.HasValue) json.WriteNumber(key, value.Value);
                else json.WriteNull(key);
            }
            json.WriteString("outcome", "completed");
            json.WriteString("completion", m.Completion);
            json.WriteNull("checkpoint_sequence");
            Number("checkpoint_interval", m.CheckpointInterval);
            Number("checkpoint_limit", m.CheckpointLimit);
            json.WriteBoolean("checkpoint_limit_reached", m.CheckpointLimitReached);
            json.WriteString("last_checkpoint_error", m.CheckpointError);
            json.WriteNumber("start_us", m.StartUs);
            json.WriteNumber("cutoff_us", m.EndUs);
            Number("trigger_us", m.TriggerUs);
            Number("selected_frame", m.SelectedFrame);
            json.WriteString("writer_assembly", m.WriterAssembly);
            json.WriteString("keel_version", m.KeelVersion);
            json.WriteString("bepinex_version", m.BepInExVersion);
            json.WriteString("player_os", m.PlayerOs);
            json.WriteString("player_arch", m.Architecture);
            json.WriteString("host_os", m.Host);
            json.WriteString("linux_rss", m.Rss);
            json.WriteString("unit_count", m.Units);
            json.WriteBoolean("detail_enabled", m.Detail);
            json.WriteNumber("coverage_id", m.Coverage);
            m.Methods?.Write(json, m.Start, m.End);
            if (m.Calibration is ProbeCalibration probe)
            {
                json.WriteStartObject("probe_calibration");
                json.WriteNumber("calls_per_batch", probe.Batch);
                json.WriteNumber("rounds", probe.Rounds);
                json.WriteNumber("bare_ticks", probe.Bare);
                json.WriteNumber("timed_ticks", probe.Timed);
                json.WriteNumber("span_ticks", probe.Spans);
                json.WriteNumber("floor_ticks_per_call", probe.Floor);
                json.WriteEndObject();
            }
            if (m.PluginIds == null) json.WriteNull("bepinex_plugin_ids");
            else
            {
                json.WriteStartArray("bepinex_plugin_ids");
                foreach (string name in m.PluginIds) json.WriteStringValue(name);
                json.WriteEndArray();
            }
            json.WriteStartArray("tables");
            foreach (var table in m.Tables)
            {
                json.WriteStartObject();
                json.WriteString("file", table.File);
                json.WriteNumber("rows", table.Rows);
                json.WriteNumber("overwritten", table.Overwritten);
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }

#endif
        /// <summary>Loads shared checkpoint-format evidence and checks that final table counts agree with its coverage.</summary>
        internal static CaptureManifest Read(RecordingSource source, JsonElement root, Version version,
            out IReadOnlyList<PhaseSummary> phases)
        {
            var data = CheckpointReader.ReadEvidence(root, source.ReadBytes);
            var c = root.GetProperty("capabilities");
            string? Text(string name) => root.GetProperty(name).GetString();
            long? Optional(string name) => root.GetProperty(name).ValueKind == JsonValueKind.Null ?
                (long?)null : root.GetProperty(name).GetInt64();
            int? Display(string name) => c.GetProperty(name).ValueKind == JsonValueKind.Null ?
                (int?)null : c.GetProperty(name).GetInt32();
            var clock = new CaptureTimebase(root.GetProperty("origin_ticks").GetInt64(), data.Frequency,
                root.GetProperty("utc_anchor").GetDateTimeOffset());
            long generation = root.GetProperty("generation").GetInt64();
            var segments = root.GetProperty("segments").EnumerateArray().Select(s => new SegmentInfo(
                new CaptureSegment(data.SessionId, data.CaptureId, generation, s.GetProperty("segment").GetInt64(),
                    s.GetProperty("start_ticks").GetInt64(), s.GetProperty("frame_boundary").GetString() switch
                    {
                        "player_loop_start" => FrameBoundary.PlayerLoopStart,
                        "update_fallback" => FrameBoundary.UpdateFallback,
                        _ => (FrameBoundary?)null
                    }), clock)).ToArray();
            var tables = root.GetProperty("tables").EnumerateArray().Select(t => new TableInfo(
                t.GetProperty("file").GetString()!, t.GetProperty("rows").GetInt32(), t.GetProperty("overwritten").GetInt64())).ToArray();
            Require(tables.All(t => !string.IsNullOrEmpty(t.File) && t.Rows >= 0 && t.Overwritten >= 0) &&
                tables.Select(t => t.File).Distinct(StringComparer.Ordinal).Count() == tables.Length, "Invalid final table inventory.");
            long N(string key) => root.GetProperty(key).GetInt64();
            void Check(string name, long count, long loss) =>
                Require(tables.Any(t => t.File == name && t.Rows == count && t.Overwritten == loss),
                    "Inconsistent coverage for " + name);
            phases = data.Phases;
            Check("phases.csv", phases.Count, 0);
            Check("markers.csv", N("automatic_events") + N("bookmarks"),
                checked(N("automatic_events_overwritten") + N("bookmarks_overwritten")));
            Check("frames.csv", N("frames"), N("frames_overwritten"));
            Check("memory.csv", N("memory_samples"), N("memory_overwritten"));
            Check("trends.csv", N("trend_buckets"), N("trends_overwritten"));
            Check("gpu.csv", N("gpu_samples"), N("gpu_overwritten"));
            Require(!root.GetProperty("detail_enabled").GetBoolean() && N("coverage_id") == 1, "Unsupported baseline coverage.");
            var definitions = c.GetProperty("providers").EnumerateArray()
                .Select(p => Enum.Parse<Metric>(p.GetProperty("id").GetString()!))
                .Select(key => new CounterDefinition(key, CounterCatalog.Describe(key))).ToArray();
            ProbeCalibration? calibration = null;
            if (root.TryGetProperty("probe_calibration", out var probe))
            {
                var sample = new ProbeCalibration(probe.GetProperty("calls_per_batch").GetInt32(),
                    probe.GetProperty("rounds").GetInt32(), probe.GetProperty("bare_ticks").GetInt64(),
                    probe.GetProperty("timed_ticks").GetInt64(), probe.GetProperty("span_ticks").GetInt64());
                Require(sample.Batch > 0 && sample.Rounds > 0 && sample.Bare >= 0 && sample.Timed >= sample.Spans &&
                    sample.Spans >= 0 && probe.GetProperty("floor_ticks_per_call").GetDouble() == sample.Floor,
                    "Invalid probe calibration.");
                calibration = sample;
            }
            return new CaptureManifest
            {
                Calibration = calibration,
                Major = version.Major, Minor = version.Minor, Version = Text("sounding_version")!,
                SessionRef = data.SessionRef, CaptureRef = data.CaptureRef, Generation = generation,
                SessionId = data.SessionId.ToString("N"), CaptureId = data.CaptureId.ToString("N"),
                SessionName = Text("session_name"), CaptureName = Text("capture_name"),
                Start = data.StartTicks, End = data.CutoffTicks, StartUs = N("start_us"), EndUs = N("cutoff_us"),
                Frequency = data.Frequency, Origin = clock.OriginTicks, Anchor = clock.UtcAnchor.ToString("O", CultureInfo.InvariantCulture),
                Completion = Text("completion")!, Trigger = Text("trigger"), TriggerTicks = Optional("trigger_ticks"),
                TriggerUs = Optional("trigger_us"), ShortPrehistory = root.GetProperty("short_prehistory").GetBoolean(),
                SelectedFrame = Optional("selected_frame"), Scenario = data.Scenario, ScenarioOverride = Text("scenario_override"),
                Recording = new RecordingInfo(data), TailFrameDrops = N("tail_frame_drops"),
                CheckpointInterval = Optional("checkpoint_interval"), CheckpointLimit = checked((int?)Optional("checkpoint_limit")),
                CompletedCheckpoints = checked((int)N("completed_checkpoints")), SkippedCheckpoints = N("skipped_checkpoints"),
                FailedCheckpoints = N("failed_checkpoints"), CheckpointError = Text("last_checkpoint_error"),
                CheckpointLimitReached = root.GetProperty("checkpoint_limit_reached").GetBoolean(),
                BookmarksOverwritten = N("bookmarks_overwritten"), WriterAssembly = Text("writer_assembly"),
                KeelVersion = Text("keel_version"), BepInExVersion = Text("bepinex_version"),
                PlayerOs = Text("player_os"), Architecture = Text("player_arch"), Host = Text("host_os"),
                Rss = Text("linux_rss")!, Units = Text("unit_count")!,
                PluginIds = root.GetProperty("bepinex_plugin_ids").ValueKind == JsonValueKind.Null ? null :
                    root.GetProperty("bepinex_plugin_ids").EnumerateArray().Select(p => p.GetString() ??
                    throw new InvalidDataException("Missing plugin name.")).ToArray(),
                GameVersion = c.GetProperty("game_version").GetString(), Unity = c.GetProperty("unity_version").GetString(),
                Graphics = c.GetProperty("graphics_api").GetString(), Compatibility = c.GetProperty("compatibility").GetString(),
                Hash = c.GetProperty("scripts_sha256").GetString(), GpuTimingIssue = c.GetProperty("gpu_timing_issue").GetString(),
                Width = Display("width_px"), Height = Display("height_px"), FrameCap = Display("target_fps"), VSync = Display("vsync_count"),
                TimingEnabled = c.GetProperty("frame_timing_enabled").ValueKind == JsonValueKind.Null ?
                    (bool?)null : c.GetProperty("frame_timing_enabled").GetBoolean(),
                Tables = tables, Segments = segments, Counters = definitions
            };
        }

        /// <summary>Rejects evidence when the final recording violates a format invariant.</summary>
        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        /// <summary>Restores a marker and collects manual or external bookmarks for the decoded manifest.</summary>
        internal static CaptureMarker Marker(CaptureCsv row, int index, CaptureSegment segment, long ticks,
            MarkerKind kind, List<Bookmark> bookmarks)
        {
            string? Empty(string key) => row[key].Length == 0 ? null : row[key];
            var current = CheckpointReader.Context(row["context"], row["detection"], CheckpointReader.Label(row["title"]));
            var previous = kind == MarkerKind.ScenarioChanged ? CheckpointReader.Context(row["previous_context"],
                row["previous_detection"], CheckpointReader.Label(row["previous_title"])) : default;
            var mission = new MissionReading(row.Token<MissionStatus>("mission_status"), row.Real("mission_seconds"),
                (float?)row.Real("requested_compression"), row.Real("achieved_compression"));
            if (kind == MarkerKind.Manual || kind == MarkerKind.External)
            {
                bookmarks.Add(new Bookmark
                {
                    Reference = row["marker_ref"], Label = CheckpointReader.Label(row["label"])!,
                    Category = CheckpointReader.Label(row["category"])!, Note = CheckpointReader.Label(row["note"]) ?? "",
                    Origin = row["origin"], Created = Empty("created_at"), Received = Empty("received_at"),
                    Applied = row["applied_at"], Ticks = ticks, Segment = segment.Number,
                    Elapsed = row.Real("elapsed_seconds")!.Value, Frame = row.Optional("frame"),
                    Mission = mission.Seconds, Compression = mission.Requested, Context = row["mission_status"]
                });
            }
            return new CaptureMarker(segment, ticks, kind, index, previous, current, row.Optional("frame"),
                row.Optional("start_ticks"), mission);
        }

        /// <summary>Checks trends and provider accounting using the available frame, memory, and GPU observations.</summary>
        private static void ValidateSamples(CaptureReader capture, JsonElement root)
        {
            // Recompute complete histories. With rollover, the retained observations
            // can bound the cumulative totals but cannot establish omitted values.
            var totals = new CheckpointMeasurements();
            var buckets = new Dictionary<(long Segment, ulong Minute), TrendBucket>();
            var clock = capture.Timebase;
            (long, ulong) Key(CaptureSegment segment, long ticks) =>
                (segment.Number, unchecked((ulong)(ticks - segment.StartTicks)) / (ulong)clock.Frequency / 60);
            for (int i = 0; i < capture.Frames.Count; i++)
            {
                var f = capture.Frames[i];
                totals.Counters(f.EndTicks, f.Counters);
                var key = Key(f.Segment, f.EndTicks);
                buckets.TryGetValue(key, out var b);
                ulong duration = unchecked((ulong)(f.EndTicks - f.StartTicks));
                b.FrameCount++;
                b.TotalFrameTicks += duration;
                b.WorstFrameTicks = Math.Max(b.WorstFrameTicks, duration);
                if (f.IsHitch) b.Hitches++;
                buckets[key] = b;
            }
            for (int i = 0; i < capture.Memory.Count; i++)
            {
                var sample = capture.Memory[i];
                totals.Memory(sample.Ticks, sample.Segment.Number, sample.Counters);
                if (i > 0) Require((decimal)sample.Ticks - capture.Memory[i - 1].Ticks >= clock.Frequency,
                    "Memory observations are too close together.");
                var key = Key(sample.Segment, sample.Ticks);
                buckets.TryGetValue(key, out var b);
                if (sample.ManagedUsedBytes is long value)
                {
                    b.MinManagedUsedBytes = Math.Min(value, b.MinManagedUsedBytes ?? value);
                    b.MaxManagedUsedBytes = Math.Max(value, b.MaxManagedUsedBytes ?? value);
                }
                buckets[key] = b;
            }
            for (int i = 0; i < capture.Gpu.Count; i++)
            {
                var sample = capture.Gpu[i];
                totals.Gpu(sample.ReceivedTicks, sample.Duration);
            }

            var trends = capture.Trends;
            bool allFrames = capture.Frames.Count == capture.Manifest.Recording!.Frames;
            bool allMemory = capture.Memory.Overwritten == 0;
            for (int i = 0; i < trends.Count; i++)
            {
                var actual = trends[i];
                if (i > 0)
                {
                    var prior = trends[i - 1];
                    Require(prior.Segment.Number < actual.Segment.Number || prior.Segment.Number == actual.Segment.Number &&
                        prior.Minute < actual.Minute, "Duplicate or out-of-order trend.");
                }
                var key = (actual.Segment.Number, actual.Minute);
                bool found = buckets.TryGetValue(key, out var saved);
                Require(found || !allFrames || !allMemory, "Trend has no corresponding observations.");
                if (allFrames)
                    Require(saved.FrameCount == actual.FrameCount && saved.TotalFrameTicks == actual.TotalFrameTicks &&
                        saved.WorstFrameTicks == actual.WorstFrameTicks && saved.Hitches == actual.Hitches,
                        "Trend disagrees with retained frames.");
                if (allMemory)
                    Require(saved.MinManagedUsedBytes == actual.MinManagedUsedBytes &&
                        saved.MaxManagedUsedBytes == actual.MaxManagedUsedBytes, "Trend disagrees with retained memory.");
                buckets.Remove(key);
            }
            Require(buckets.Count <= trends.Overwritten, "Missing trend coverage.");
            foreach (var provider in root.GetProperty("capabilities").GetProperty("providers").EnumerateArray())
            {
                var key = Enum.Parse<Metric>(provider.GetProperty("id").GetString()!);
                var saved = totals.Providers[(int)key];
                long Count(string field) => provider.GetProperty(field).GetInt64();
                Require(saved.Valid <= Count("valid") && saved.Unavailable <= Count("unavailable") &&
                    saved.Changes <= Count("status_changes"), "Provider totals exclude retained samples.");
                bool complete = key == Metric.Gpu ? capture.Gpu.Overwritten == 0 :
                    key >= Metric.GcUsed ? allMemory : capture.Frames.Overwritten == 0 && capture.Manifest.Recording.Trimmed == 0;
                if (!complete || saved.Valid + saved.Unavailable == 0) continue;
                Require(saved.Changes == Count("status_changes") &&
                    saved.Started == Count("first_observation_ticks") && saved.Observed == Count("last_observation_ticks") &&
                    provider.GetProperty("initial_reason").GetString() == (saved.Initial == Missing.None ? null : saved.Initial.ToString()) &&
                    (saved.Changes == 0 || saved.Changed == Count("last_change_ticks")) &&
                    (saved.Unavailable == 0 || provider.GetProperty("last_failure").GetString() == saved.Failure.ToString()),
                    "Provider history disagrees with observations.");
                if (key >= Metric.GcUsed && saved.Valid > 0)
                {
                    var measured = totals.Totals.Memory[key - Metric.GcUsed];
                    Require(measured.First == Count("first") && measured.Last == Count("last") &&
                        measured.Minimum == Count("minimum") && measured.Maximum == Count("maximum") &&
                        measured.FirstAt == Count("first_ticks") && measured.LastAt == Count("last_ticks") &&
                        measured.MinimumAt == Count("minimum_ticks") && measured.MaximumAt == Count("maximum_ticks"),
                        "Memory summary disagrees with observations.");
                }
            }
        }

        /// <summary>Checks phases, retained-frame statistics, and cumulative claims supported by complete histories.</summary>
        internal static void Validate(CaptureReader capture, JsonElement root)
        {
            ValidateSamples(capture, root);
            PhaseValidation.Recalculate(capture);
            var stats = capture.Statistics;
            var summary = root.GetProperty("summary");
            var ranks = root.GetProperty("percentiles");
            static ulong? Rank(JsonElement item, string key) => item.GetProperty(key).ValueKind == JsonValueKind.Null ?
                (ulong?)null : item.GetProperty(key).GetUInt64();
            Require(summary.GetProperty("scope").GetString() == "retained_frames" &&
                summary.GetProperty("frames").GetInt32() == stats.Count &&
                summary.GetProperty("total_ticks").GetUInt64() == stats.TotalTicks &&
                Rank(summary, "max_ticks") == stats.Maximum && summary.GetProperty("hitches").GetInt32() == stats.Hitches &&
                summary.GetProperty("over_60fps_budget").GetInt32() == stats.AboveBudget &&
                summary.GetProperty("rank_reason").GetString() == (stats.Count == 0 ? "NoSample" : null) &&
                ranks.GetProperty("samples").GetInt32() == stats.Count && Rank(ranks, "p50_ticks") == stats.Median &&
                Rank(ranks, "p95_ticks") == stats.P95 && Rank(ranks, "p99_ticks") == stats.P99,
                "Final statistics disagree with retained frames.");
            var frames = capture.Frames;
            var m = capture.Manifest;
            var info = m.Recording!;
            long first = checked(frames.Overwritten + info.Trimmed + 1);
            ulong? minimum = null, firstValid = null, lastValid = null;
            long gaps = 0, above30 = 0, above120 = 0;
            for (int i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                Require(frame.Number == first + i, "Unexpected retained frame sequence.");
                if (i != 0 || first == 1)
                {
                    long prior = i == 0 || frames[i - 1].Segment.Number != frame.Segment.Number ?
                        frame.Segment.StartTicks : frames[i - 1].EndTicks;
                    if (frame.StartTicks != prior) gaps++;
                }
                if (frame.EndTicks == frame.StartTicks) continue;
                ulong duration = unchecked((ulong)(frame.EndTicks - frame.StartTicks));
                minimum = Math.Min(minimum ?? duration, duration);
                firstValid ??= (ulong)frame.Number;
                lastValid = (ulong)frame.Number;
                if (duration > (ulong)m.Frequency / 30) above30++;
                if (duration > (ulong)m.Frequency / 120) above120++;
            }
            Require(firstValid == Rank(ranks, "first_frame") && lastValid == Rank(ranks, "last_frame"),
                "Incorrect percentile interval.");
            if (frames.Count == info.Frames)
                Require(stats.Count == root.GetProperty("valid_frames").GetInt64() && stats.TotalTicks == info.TotalTicks &&
                    stats.Hitches == info.Hitches && stats.AboveBudget == info.AboveBudget &&
                    above30 == root.GetProperty("over_30fps_budget").GetInt64() &&
                    above120 == root.GetProperty("over_120fps_budget").GetInt64() &&
                    gaps == root.GetProperty("frame_discontinuities").GetInt64() &&
                    minimum == Rank(root, "minimum_ticks") && stats.Maximum == Rank(root, "worst_ticks"),
                    "Cumulative statistics disagree with the complete frame history.");
            for (int i = 0; i < capture.Markers.Count; i++)
            {
                var marker = capture.Markers[i];
                if (marker.Kind != MarkerKind.Hitch || !(marker.Frame is long id) ||
                    id < first || id - first >= frames.Count) continue;
                var frame = frames[(int)(id - first)];
                Require(frame.IsHitch && frame.StartTicks == marker.Start && frame.EndTicks == marker.Ticks &&
                    frame.Segment.Number == marker.Segment.Number && frame.Mission.Equals(marker.Mission),
                    "Hitch does not match its retained frame.");
            }
        }
    }
}
