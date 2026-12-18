// -----------------------------------------------------------------------------
// Sounding
// Checkpoint and final snapshots
// -----------------------------------------------------------------------------
//
// Purpose
//   Record measurements and their limits at a single capture cutoff.
//
// Responsibilities
//   - Maintain cumulative totals and bounded provider histories.
//   - Write the manifest, marker table, and phase table shared by checkpoints and finals.
//
// Threading and performance
//   The game thread copies checkpoint data at the cutoff. The writer builds a final
//   snapshot from frozen history and sorts its own copy of the retained durations.
//
// -----------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Sounding
{
    internal sealed class CheckpointMeasurements
    {
        internal const int TransitionCapacity = 8;
        private const int Metrics = (int)Metric.WorkingSet + 1;
        private const int Reasons = (int)Missing.UnverifiedPlatform + 1;
        // Keep detailed history outside Provider so its snapshot cannot retain live arrays.
        private readonly Transition[] transitions = new Transition[Metrics * TransitionCapacity];
        private readonly Failure[] failures = new Failure[Metrics * Reasons];
        internal readonly CaptureSegment?[] Segments = new CaptureSegment?[512];
        internal readonly Provider[] Providers = new Provider[Metrics];
        internal readonly PhaseTotals Totals = new PhaseTotals();
        internal long Valid => Totals.Frames.Valid;
        internal long Discontinuities;

        /// <summary>Retains the segment in a ring sized for the latest 512 descriptors.</summary>
        internal void Segment(CaptureSegment segment) =>
            Segments[(segment.Number - 1) % Segments.Length] = segment;

        /// <summary>Attributes a GPU observation to its receipt tick.</summary>
        internal void Gpu(long ticks, CounterValue sample) => Observe(Metric.Gpu, ticks, sample);

        /// <summary>Updates provider coverage for the counters sampled with a frame.</summary>
        internal void Counters(long ticks, FrameCounters frame)
        {
            Observe(Metric.MainThread, ticks, frame.MainThread);
            Observe(Metric.RenderThread, ticks, frame.RenderThread);
            Observe(Metric.DrawCalls, ticks, frame.DrawCalls);
            Observe(Metric.Batches, ticks, frame.Batches);
            Observe(Metric.Triangles, ticks, frame.Triangles);
        }

        /// <summary>Records memory values in cumulative phase totals and tracks coverage for each memory provider.</summary>
        internal void Memory(long ticks, long segment, MemoryCounters memory)
        {
            Totals.Observe(ticks, segment, 0, memory);
            Observe(Metric.GcUsed, ticks, memory.GcUsed);
            Observe(Metric.GcReserved, ticks, memory.GcReserved);
            Observe(Metric.TotalUsed, ticks, memory.TotalUsed);
            Observe(Metric.TotalReserved, ticks, memory.TotalReserved);
            Observe(Metric.Graphics, ticks, memory.Graphics);
            Observe(Metric.Audio, ticks, memory.Audio);
            Observe(Metric.Collections, ticks, memory.Collections);
            Observe(Metric.PrivateBytes, ticks, memory.PrivateBytes);
            Observe(Metric.WorkingSet, ticks, memory.WorkingSet);
        }

        internal struct Provider
        {
            internal long Valid, Unavailable, Changes, Started, Observed, Changed;
            internal Missing Initial, Latest, Failure;
        }

        internal struct Transition
        {
            internal long Ticks, Observation;
            internal Missing Reason;
        }

        internal struct Failure
        {
            internal long Count, First, Last;
        }

        /// <summary>Maps a provider and transition index into that provider's ring.</summary>
        private static int Slot(Metric metric, long index) =>
            (int)metric * TransitionCapacity + (int)(index % TransitionCapacity);

        /// <summary>Returns a retained provider transition by its absolute index.</summary>
        internal Transition Change(Metric metric, long index) => transitions[Slot(metric, index)];
        /// <summary>Returns the count and endpoint ticks for one provider failure reason.</summary>
        internal Failure Failures(Metric metric, Missing reason) => failures[(int)metric * Reasons + (int)reason];

        /// <summary>Updates cumulative provider coverage and retains only the latest reason changes in the ring.</summary>
        private void Observe(Metric metric, long ticks, CounterValue sample)
        {
            ref var p = ref Providers[(int)metric];
            var status = sample.Reason;
            if (p.Valid == 0 && p.Unavailable == 0)
            {
                p.Started = ticks;
                p.Initial = status;
            }
            else if (p.Latest != status)
            {
                // The observation number resolves ties and makes repeated samples countable.
                transitions[Slot(metric, p.Changes++)] = new Transition
                    { Ticks = ticks, Observation = p.Valid + p.Unavailable + 1, Reason = status };
                p.Changed = ticks;
            }
            p.Latest = status;
            p.Observed = ticks;
            if (status != Missing.None)
            {
                p.Unavailable++;
                p.Failure = status;
                ref var failure = ref failures[(int)metric * Reasons + (int)status];
                if (failure.Count++ == 0) failure.First = ticks;
                failure.Last = ticks;
                return;
            }
            p.Valid++;
        }
    }

    internal sealed class CheckpointSnapshot
    {
        internal const string MarkerHeader = CaptureTables.Markers +
            ",origin,marker_ref,label,category,note,created_at,received_at,applied_at,elapsed_seconds,frame,start_ticks" +
            ",mission_status,mission_seconds,requested_compression,achieved_compression,frame_boundary,coverage" +
            ",context,detection,title,previous_context,previous_detection,previous_title";

#if !SOUNDING_READER
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly CaptureTimebase clock;
        private readonly CaptureSegment last;
        private readonly CaptureSegment?[] segments;
        private readonly CheckpointMeasurements.Provider[] providers;
        private readonly CaptureSession.Transfer? takeover;
        private readonly Guid? controller;
        private readonly RecordingMode mode;
        private readonly CaptureState state;
        private readonly CaptureTrigger? trigger;
        private readonly long? triggerTicks, tailEnd;
        private readonly bool shortPrehistory, temporary;
        private readonly string? sessionRef, sessionName, captureName, scenario, controllerName;
        private readonly string? game, unity, graphics, compatibility, gpuIssue, scriptsHash;
        private readonly int? width, height, frameCap, vsync;
        private readonly bool? frameTiming;
        private readonly ScenarioContext initial, latest;
        private readonly long transitions, sequence, start, scheduled, cutoff, interval, skipped, failed;
        private readonly long? requestedSeconds;
        private readonly string? runReason;
        private readonly int limit, completed;
        private readonly long totalFrames, valid, hitches, above30, above60, above120, discontinuities;
        private readonly ulong observed, minimum, worst;
        private readonly long overwritten, trimmed, tailDrops, eventLoss, bookmarkLoss;
        private readonly long? firstRetained, lastRetained;
        private readonly int memory, gpu, trends, retainedValid;
        private readonly long memoryLoss, gpuLoss, trendLoss;
        private readonly ulong[] durations;
        private readonly ulong retainedTotal;
        private readonly int retainedAbove, retainedHitches;
        private readonly CaptureMarker[] automatic, user;
        private readonly Bookmark[] bookmarks;
        private readonly FocusedSelection? focused;

        /// <summary>Seals active capture data and schedule accounting at the current game-thread cutoff.</summary>
        internal CheckpointSnapshot(CaptureSession session, long sequence, long scheduledTicks, long cutoffTicks,
            long intervalSeconds, int limit, int completed, long skipped, long failed)
            : this(session.History ?? throw new InvalidOperationException(),
                session.CurrentSegment ?? throw new InvalidOperationException(), session.Clock.Timebase, cutoffTicks)
        {
            this.sequence = sequence;
            scheduled = scheduledTicks;
            interval = intervalSeconds;
            this.limit = limit;
            this.completed = completed;
            this.skipped = skipped;
            this.failed = failed;
            controller = session.Controller;
            controllerName = session.ControllerName;
            takeover = session.Takeover;
            state = session.State;
            if (scenario == null && !session.External && session.ReadManualScenario?.Invoke() is string title &&
                !string.IsNullOrWhiteSpace(title) && ScenarioContext.SafeTitle(title))
                scenario = title;
        }

        private readonly CaptureManifest? final;
        internal readonly PhaseSnapshot Statistics;
        /// <summary>Builds final evidence on the writer from a frozen recording and its export metadata.</summary>
        internal CheckpointSnapshot(FrozenCapture capture, CaptureManifest manifest)
            : this(capture.History, capture.LastSegment, capture.Timebase, capture.CutoffTicks)
        {
            final = manifest;
            state = CaptureState.Frozen;
            controller = capture.Controller;
            controllerName = capture.ControllerName;
            takeover = capture.Takeover;
            scenario = manifest.ScenarioOverride;
            completed = manifest.CompletedCheckpoints;
            skipped = manifest.SkippedCheckpoints;
            failed = manifest.FailedCheckpoints;
        }

        /// <summary>Copies the bounded histories and cumulative totals needed to describe the selected cutoff.</summary>
        private CheckpointSnapshot(CaptureHistory history, CaptureSegment current, CaptureTimebase timebase, long cutoffTicks)
        {
            focused = history.Focused;
            Statistics = history.Statistics(cutoffTicks);
            var totals = history.Measurements;
            last = current;
            clock = timebase;
            cutoff = cutoffTicks;
            sessionRef = last.CaptureRef!.Substring(0, last.CaptureRef.LastIndexOf("-C", StringComparison.Ordinal));
            temporary = sessionRef.StartsWith("TMP-", StringComparison.Ordinal);
            sessionName = history.SessionName;
            captureName = history.CaptureName;
            mode = history.Mode;
            start = history.StartTicks;
            requestedSeconds = history.RequestedSeconds;
            runReason = history.RunCutoffReason;
            trigger = history.Trigger;
            triggerTicks = history.TriggerTicks;
            tailEnd = history.TailEndTicks;
            shortPrehistory = history.ShortPrehistory;
            scenario = history.Scenario;
            initial = history.InitialContext;
            latest = history.LatestContext;
            transitions = history.Transitions;
            totalFrames = history.TotalFrames;
            valid = totals.Valid;
            observed = history.TotalTicks;
            minimum = Statistics.Capture.Minimum ?? 0;
            worst = history.WorstTicks;
            above30 = Statistics.Capture.Above30;
            above60 = history.AboveBudget;
            above120 = Statistics.Capture.Above120;
            hitches = history.Hitches;
            discontinuities = totals.Discontinuities;
            overwritten = history.Frames.Overwritten;
            trimmed = history.TrimmedFrames;
            tailDrops = history.TailFrameDrops;
            eventLoss = history.Automatic.Overwritten;
            bookmarkLoss = history.Bookmarks.Overwritten;
            memory = history.Memory.Count;
            memoryLoss = history.Memory.Overwritten;
            gpu = history.Gpu.Count;
            gpuLoss = history.Gpu.Overwritten;
            trends = history.Trends.Count;
            trendLoss = history.Trends.Overwritten;
            durations = new ulong[history.Frames.Count];
            for (int i = 0; i < durations.Length; i++)
            {
                var frame = history.Frames[i];
                if (frame.EndTicks <= frame.StartTicks) continue;
                firstRetained ??= frame.Number;
                lastRetained = frame.Number;
                ulong duration = unchecked((ulong)(frame.EndTicks - frame.StartTicks));
                durations[retainedValid++] = duration;
                retainedTotal += duration;
                if (duration > (ulong)clock.Frequency / 60) retainedAbove++;
                if (frame.IsHitch) retainedHitches++;
            }
            automatic = Copy(history.Automatic);
            user = Copy(history.User);
            bookmarks = Copy(history.Bookmarks);
            segments = (CaptureSegment?[])totals.Segments.Clone();
            providers = (CheckpointMeasurements.Provider[])totals.Providers.Clone();
            var catalog = history.Catalog;
            scriptsHash = history.ScriptsHash;
            game = catalog?.GameVersion;
            unity = catalog?.UnityVersion;
            graphics = catalog?.GraphicsApi;
            compatibility = catalog?.Compatibility;
            gpuIssue = catalog?.GpuTimingIssue;
            frameTiming = catalog?.FrameTimingEnabled;
            width = catalog?.Width;
            height = catalog?.Height;
            frameCap = catalog?.FrameCap;
            vsync = catalog?.VSync;
        }

        /// <summary>Copies a history view in index order so serialization can run after live sampling resumes.</summary>
        private static T[] Copy<T>(IHistoryView<T> source) where T : struct
        {
            var result = new T[source.Count];
            for (int i = 0; i < result.Length; i++) result[i] = source[i];
            return result;
        }

        /// <summary>Emits the manifest, markers, and phases shared by checkpoints and finals, leaving stream ownership with the publisher.</summary>
        internal void Write(Action<string, Action<Stream>> save)
        {
            save("manifest.json", Manifest);
            save("markers.csv", stream => Csv(stream, MarkerHeader, Markers));
            save("phases.csv", stream => Csv(stream, PhaseTable.Header, row => PhaseTable.Write(row, Statistics, clock.Frequency)));
        }

        /// <summary>Subtracts ordered ticks in unsigned space to preserve distances beyond the signed range.</summary>
        private static ulong Distance(long from, long to) => unchecked((ulong)(to - from));
        /// <summary>Measures seconds from capture start using the captured frequency.</summary>
        private double Elapsed(long ticks) => Distance(start, ticks) / (double)clock.Frequency;

        /// <summary>Writes stored clocks and metadata for the selected kind of evidence, checkpoint or final.</summary>
        private void Manifest(Stream stream)
        {
            var json = new Utf8JsonWriter(stream);
            json.WriteStartObject();
            json.WriteString("schema_version", focused == null ? "2.0" : "2.1");
            json.WriteString("kind", final == null ? "checkpoint" : "final");
            json.WriteString("sounding_version", ProductVersion.Value);
            json.WriteString("session_ref", sessionRef);
            json.WriteString("session_guid", last.SessionId);
            json.WriteString("session_name", sessionName);
            json.WriteString("capture_ref", last.CaptureRef);
            json.WriteString("capture_guid", last.CaptureId);
            json.WriteString("capture_name", captureName);
            json.WriteBoolean("temporary_numbering", temporary);
            json.WriteNumber("generation", last.Generation);
            json.WriteString("owner", controller.HasValue ? "external" : "manual");
            json.WriteString("controller_guid", controller?.ToString("D"));
            json.WriteString("controller_name", controllerName);
            if (takeover != null)
            {
                json.WriteStartObject("manual_takeover");
                json.WriteString("transferred_at", takeover.At);
                json.WriteString("previous_controller_guid", takeover.Previous);
                json.WriteString("recorder_state", takeover.State.ToString().ToLowerInvariant());
                json.WriteEndObject();
            }
            json.WriteString("mode", mode.WireName());
            json.WriteString("preset", focused == null ? "baseline" : "focused");
            focused?.Write(json);
            json.WriteString("recorder_state", state.ToString().ToLowerInvariant());
            json.WriteString("scenario", scenario ?? latest.Display);
            json.WriteString("scenario_override", scenario);
            Context(json, "initial_context", initial);
            Context(json, "latest_context", latest);
            json.WriteNumber("scenario_transitions", transitions);
            if (final == null)
            {
                json.WriteNumber("checkpoint_interval", interval);
                json.WriteNumber("checkpoint_limit", limit);
                json.WriteNumber("checkpoint_sequence", sequence);
                json.WriteNumber("scheduled_ticks", scheduled);
                json.WriteNumber("delay_ticks", Distance(scheduled, cutoff));
            }
            else FinalFormat.Metadata(json, final);
            json.WriteNumber("completed_checkpoints", completed);
            json.WriteNumber("skipped_checkpoints", skipped);
            json.WriteNumber("failed_checkpoints", failed);
            json.WriteNumber("frequency_hz", clock.Frequency);
            json.WriteNumber("origin_ticks", clock.OriginTicks);
            json.WriteString("utc_anchor", clock.UtcAnchor);
            // Carry each offset with a transferred recording, even across a daylight saving transition.
            long startOffset = checked((long)(((decimal)start - clock.OriginTicks) * TimeSpan.TicksPerSecond / clock.Frequency));
            json.WriteString("session_start_local", clock.UtcAnchor.ToLocalTime());
            json.WriteString("capture_start_local", clock.UtcAnchor.AddTicks(startOffset).ToLocalTime());
            json.WriteNumber("start_ticks", start);
            json.WriteNumber("cutoff_ticks", cutoff);
            json.WriteNumber("elapsed_seconds", Elapsed(cutoff));
            if (requestedSeconds is long seconds)
            {
                json.WriteNumber("requested_duration_seconds", seconds);
                if (final != null)
                {
                    json.WriteString("run_cutoff_reason", runReason);
                    json.WriteNumber("overshoot_seconds", Math.Max(0, cutoff - start - seconds * clock.Frequency) / (double)clock.Frequency);
                }
            }
            json.WriteString("trigger", trigger?.ToString());
            Optional(json, "trigger_ticks", triggerTicks);
            Optional(json, "tail_end_ticks", tailEnd);
            json.WriteBoolean("short_prehistory", shortPrehistory);
            Measurements(json);
            Capabilities(json);
            Segments(json);
            json.WriteEndObject();
            json.Dispose();
        }

        /// <summary>Writes a nullable integer as a number or an explicit JSON null.</summary>
        private static void Optional(Utf8JsonWriter json, string name, long? value)
        {
            if (value.HasValue) json.WriteNumber(name, value.Value);
            else json.WriteNull(name);
        }

        /// <summary>Writes scenario kind, detection status, and nullable title together.</summary>
        private static void Context(Utf8JsonWriter json, string name, ScenarioContext context)
        {
            json.WriteStartObject(name);
            json.WriteString("context", context.Context);
            json.WriteString("detection", context.Status);
            json.WriteString("title", context.Title);
            json.WriteEndObject();
        }

        /// <summary>Writes cumulative frame totals and identifies when percentile ranks cover only retained observations.</summary>
        private void Measurements(Utf8JsonWriter json)
        {
            json.WriteNumber("phase_count", Statistics.Phases.Count);
            json.WriteNumber("total_frames", totalFrames);
            json.WriteNumber("valid_frames", valid);
            json.WriteNumber("frames", durations.Length);
            json.WriteNumber("frames_overwritten", overwritten);
            json.WriteNumber("frames_trimmed", trimmed);
            json.WriteNumber("tail_frame_drops", tailDrops);
            json.WriteNumber("observed_ticks", observed);
            json.WriteNumber("unobserved_ticks", Distance(start, cutoff) - observed);
            json.WriteNumber("frame_discontinuities", discontinuities);
            json.WriteNumber("hitches", hitches);
            if (valid > 0)
            {
                json.WriteNumber("average_fps", valid * (double)clock.Frequency / observed);
                json.WriteNumber("mean_ticks", observed / (double)valid);
                json.WriteNumber("minimum_ticks", minimum);
                json.WriteNumber("worst_ticks", worst);
                json.WriteNumber("hitches_per_observed_minute", hitches * 60d * clock.Frequency / observed);
            }
            else
            {
                json.WriteNull("average_fps");
                json.WriteNull("mean_ticks");
                json.WriteNull("minimum_ticks");
                json.WriteNull("worst_ticks");
                json.WriteNull("hitches_per_observed_minute");
            }
            Budget("over_30fps_budget", above30);
            Budget("over_60fps_budget", above60);
            Budget("over_120fps_budget", above120);
            void Budget(string key, long count)
            {
                json.WriteNumber(key, count);
                if (valid > 0) json.WriteNumber(key + "_percent", count * 100d / valid);
                else json.WriteNull(key + "_percent");
            }

            // Exact nearest ranks apply to valid observations only. A protected Tail
            // may lose the newest frames as well as those trimmed from the start.
            Array.Sort(durations, 0, retainedValid);
            bool full = retainedValid > 0 && retainedValid == valid;
            json.WriteStartObject("percentiles");
            json.WriteString("method", "nearest_rank");
            json.WriteString("scope", retainedValid == 0 ? "unavailable" : full ? "capture" : "retained_frames");
            json.WriteBoolean("full_capture_available", full);
            json.WriteNumber("samples", retainedValid);
            Optional(json, "first_frame", firstRetained);
            Optional(json, "last_frame", lastRetained);
            Rank("p50_ticks", 50);
            Rank("p95_ticks", 95);
            Rank("p99_ticks", 99);
            json.WriteEndObject();
            void Rank(string key, int percent)
            {
                if (retainedValid == 0) json.WriteNull(key);
                else json.WriteNumber(key, durations[(percent * retainedValid - 1) / 100]);
            }

            if (final != null)
            {
                json.WriteStartObject("summary");
                json.WriteString("scope", "retained_frames");
                json.WriteNumber("frames", retainedValid);
                json.WriteNumber("total_ticks", retainedTotal);
                if (retainedValid == 0) json.WriteNull("max_ticks");
                else json.WriteNumber("max_ticks", durations[retainedValid - 1]);
                json.WriteNumber("over_60fps_budget", retainedAbove);
                json.WriteNumber("hitches", retainedHitches);
                json.WriteString("rank_reason", retainedValid == 0 ? "NoSample" : null);
                json.WriteEndObject();
            }
            json.WriteNumber("automatic_events", automatic.Length);
            json.WriteNumber("automatic_events_overwritten", eventLoss);
            json.WriteNumber("bookmarks", bookmarks.Length);
            json.WriteNumber("bookmarks_overwritten", bookmarkLoss);
            json.WriteNumber("memory_samples", memory);
            json.WriteNumber("memory_overwritten", memoryLoss);
            json.WriteNumber("gpu_samples", gpu);
            json.WriteNumber("gpu_overwritten", gpuLoss);
            json.WriteNumber("trend_buckets", trends);
            json.WriteNumber("trends_overwritten", trendLoss);
        }

        /// <summary>Writes the final's segment catalog or gathers the descriptors needed by the checkpoint.</summary>
        private void Segments(Utf8JsonWriter json)
        {
            // Keep the latest 512 segment descriptions, plus every older segment still
            // referenced by a retained marker. Missing descriptors are counted explicitly.
            var retained = new SortedDictionary<long, CaptureSegment>();
            void Include(CaptureSegment segment)
            {
                if (segment.Boundary.HasValue || !retained.ContainsKey(segment.Number))
                    retained[segment.Number] = segment;
            }
            if (final != null)
            {
                json.WriteNumber("segment_count", last.Number);
                json.WriteNumber("segments_omitted", last.Number - final.Segments.Length);
                WriteSegments(json, final.Segments);
                return;
            }
            foreach (var item in automatic) Include(item.Segment);
            foreach (var item in user) Include(item.Segment);
            foreach (var segment in segments) if (segment != null) Include(segment);
            Include(last);
            json.WriteNumber("segment_count", last.Number);
            json.WriteNumber("segments_omitted", last.Number - retained.Count);
            WriteSegments(json, retained.Values.Select(item => new SegmentInfo(item, clock)));
        }

        /// <summary>Writes segment timing and boundary metadata, flushing at intervals for large catalogs.</summary>
        private static void WriteSegments(Utf8JsonWriter json, IEnumerable<SegmentInfo> items)
        {
            json.WriteStartArray("segments");
            int written = 0;
            foreach (var segment in items)
            {
                json.WriteStartObject();
                json.WriteNumber("segment", segment.Number);
                json.WriteNumber("start_ticks", segment.Start);
                json.WriteNumber("start_us", segment.StartUs);
                json.WriteString("frame_boundary", segment.Boundary);
                json.WriteBoolean("possible_misalignment", segment.Misaligned);
                json.WriteEndObject();
                if (++written % 128 == 0) json.Flush();
            }
            json.WriteEndArray();
        }

        /// <summary>Writes the sampled configuration and provider coverage, including the GPU receipt-only timing limit.</summary>
        private void Capabilities(Utf8JsonWriter json)
        {
            json.WriteStartObject("capabilities");
            json.WriteString("game_version", CaptureManifest.Label(game));
            json.WriteString("unity_version", CaptureManifest.Label(unity));
            json.WriteString("graphics_api", CaptureManifest.Label(graphics));
            json.WriteString("compatibility", CaptureManifest.Label(compatibility));
            json.WriteString("scripts_sha256", scriptsHash != null && scriptsHash.Length == 64 &&
                scriptsHash.All(Uri.IsHexDigit) ? scriptsHash : null);
            Optional(json, "width_px", width);
            Optional(json, "height_px", height);
            Optional(json, "target_fps", frameCap);
            Optional(json, "vsync_count", vsync);
            if (frameTiming.HasValue) json.WriteBoolean("frame_timing_enabled", frameTiming.Value);
            else json.WriteNull("frame_timing_enabled");
            json.WriteString("gpu_alignment", "receipt_only");
            json.WriteString("gpu_timing_issue", gpuIssue);
            json.WriteString("measurement", "frame_interval");
            json.WriteNumber("hitch_threshold_ms", 50);
            json.WriteNumber("frame_capacity", CaptureHistory.FrameCapacity);
            json.WriteNumber("gpu_capacity", CaptureHistory.GpuCapacity);
            json.WriteNumber("bookmark_capacity", MarkerHistory.Capacity);
            json.WriteNumber("automatic_event_capacity", MarkerHistory.Capacity);
            json.WriteNumber("segment_capacity", segments.Length);
            json.WriteStartArray("providers");
            for (int i = 0; i < providers.Length; i++)
            {
                var key = (Metric)i;
                var definition = CounterCatalog.Describe(key);
                var p = providers[i];
                bool limited = key == Metric.Gpu && gpuIssue != null && p.Latest == Missing.None;
                json.WriteStartObject();
                json.WriteString("id", key.ToString());
                json.WriteString("source", definition.Source);
                json.WriteString("name", definition.Name);
                json.WriteString("unit", definition.Unit);
                json.WriteString("cadence", definition.Cadence);
                json.WriteString("state", limited ? "limited" : p.Latest == Missing.None ? "available" :
                    p.Latest == Missing.Unavailable || p.Latest == Missing.NoSample ? "unverified" : "unavailable");
                json.WriteString("reason", limited ? gpuIssue : p.Latest == Missing.None ? null : p.Latest.ToString());
                json.WriteNumber("valid", p.Valid);
                json.WriteNumber("unavailable", p.Unavailable);
                json.WriteNumber("status_changes", p.Changes);
                if (p.Valid > 0 || p.Unavailable > 0)
                {
                    json.WriteNumber("first_observation_ticks", p.Started);
                    json.WriteNumber("last_observation_ticks", p.Observed);
                    json.WriteString("initial_reason", p.Initial == Missing.None ? null : p.Initial.ToString());
                }
                if (p.Changes > 0) json.WriteNumber("last_change_ticks", p.Changed);
                if (p.Unavailable > 0) json.WriteString("last_failure", p.Failure.ToString());
                if (p.Valid > 0 && key >= Metric.GcUsed)
                {
                    var memory = Statistics.Capture.Memory(key);
                    json.WriteNumber("first", memory.First!.Value);
                    json.WriteNumber("first_ticks", memory.FirstAt!.Value);
                    json.WriteNumber("last", memory.Last!.Value);
                    json.WriteNumber("last_ticks", memory.LastAt!.Value);
                    json.WriteNumber("minimum", memory.Minimum!.Value);
                    json.WriteNumber("minimum_ticks", memory.MinimumAt!.Value);
                    json.WriteNumber("maximum", memory.Maximum!.Value);
                    json.WriteNumber("maximum_ticks", memory.MaximumAt!.Value);
                    // Schema 2.0 keeps the established whole-recording endpoint delta.
                    if (p.Valid > 1) json.WriteNumber("net_change", memory.Last!.Value - memory.First!.Value);
                    else json.WriteNull("net_change");
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }

        /// <summary>Writes a UTF-8 table with CRLF rows and leaves the supplied stream open.</summary>
        private static void Csv(Stream stream, string header, Action<CaptureTables.Row>? emit)
        {
            var text = new StreamWriter(stream, new UTF8Encoding(false, true), 8192, true) { NewLine = "\r\n" };
            text.WriteLine(header);
            emit?.Invoke(new CaptureTables.Row(text));
            text.Flush();
        }

        /// <summary>Merges automatic events and bookmarks by recorded order so equal ticks preserve occurrence order.</summary>
        private void Markers(CaptureTables.Row row)
        {
            int a = 0, u = 0;
            while (a < automatic.Length || u < user.Length)
            {
                bool isUser = u < user.Length && (a == automatic.Length || user[u].Order < automatic[a].Order);
                Bookmark? mark = isUser ? bookmarks[u] : (Bookmark?)null;
                var item = isUser ? user[u++] : automatic[a++];
                row.Number(item.Segment.Number);
                row.Number(clock.ToMicroseconds(item.Ticks));
                row.Number(item.Ticks);
                row.Field(item.Kind.ToString());
                row.Field(mark?.Origin ?? "automatic");
                row.Field(mark?.Reference);
                Label(mark?.Label);
                Label(mark?.Category);
                Label(mark?.Note);
                row.Field(mark?.Created);
                row.Field(mark?.Received);
                row.Field(mark?.Applied);
                row.Field(Elapsed(item.Ticks).ToString("R", Invariant));
                row.Optional(mark?.Frame ?? item.Frame);
                row.Optional(item.Start);
                row.Field(mark?.Context ?? item.Mission.Status.ToString());
                row.Field((mark?.Mission ?? item.Mission.Seconds)?.ToString("R", Invariant));
                row.Field((mark?.Compression ?? item.Mission.Requested)?.ToString("R", Invariant));
                row.Field(item.Mission.Achieved?.ToString("R", Invariant));
                row.Field(item.Segment.BoundaryLabel);
                row.Field("baseline");
                row.Field(item.Current.Context);
                row.Field(item.Current.Status);
                Label(item.Current.Title);
                bool change = item.Kind == MarkerKind.ScenarioChanged;
                row.Field(change ? item.Previous.Context : null);
                row.Field(change ? item.Previous.Status : null);
                Label(change ? item.Previous.Title : null);
                row.End();
            }

            void Label(string? value) => PhaseTable.Label(row, value);
        }
#endif
    }
}
