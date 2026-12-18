// Sounding · Capture manifest
//
// Purpose
//   Preserve the original capture description and recording boundaries.
// Responsibilities
//   Define persisted fields and populate them when exporting a frozen capture.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;

namespace Sounding
{
    /// <summary>Median warmed batch totals in stopwatch ticks, separate from recorded calls.</summary>
    internal readonly struct ProbeCalibration
    {
        internal readonly int Batch, Rounds;
        internal readonly long Bare, Timed, Spans;
        internal double Floor => (double)Spans / Batch;

        /// <summary>Preserves wall costs separately from the empty duration observed inside the wrapper.</summary>
        internal ProbeCalibration(int batch, int rounds, long bare, long timed, long spans)
        {
            Batch = batch;
            Rounds = rounds;
            Bare = bare;
            Timed = timed;
            Spans = spans;
        }
    }

    // Wire names and versions are shared with the offline reader. No live objects enter the serializer.
    [DataContract]
    internal struct Bookmark
    {
        [DataMember(Name = "marker_ref")] internal string Reference;
        [DataMember(Name = "label")] internal string Label;
        [DataMember(Name = "category")] internal string Category;
        [DataMember(Name = "note")] internal string Note;
        [DataMember(Name = "origin")] internal string Origin;
        [DataMember(Name = "created_at")] internal string? Created;
        [DataMember(Name = "received_at")] internal string? Received;
        [DataMember(Name = "applied_at")] internal string Applied;
        [DataMember(Name = "ticks")] internal long Ticks;
        [DataMember(Name = "segment")] internal long Segment;
        [DataMember(Name = "elapsed_seconds")] internal double Elapsed;
        [DataMember(Name = "frame")] internal long? Frame;
        [DataMember(Name = "mission_seconds")] internal double? Mission;
        [DataMember(Name = "requested_compression")] internal float? Compression;
        [DataMember(Name = "context")] internal string Context;
    }

    [DataContract]
    internal sealed class CaptureManifest
    {
        internal ProbeCalibration? Calibration;
        internal MethodHistory? Methods { get; private set; }
        [DataMember(Name = "schema_major", IsRequired = true)] internal int Major = 1;
        [DataMember(Name = "schema_minor", IsRequired = true)] internal int Minor = 1;
        [DataMember(Name = "session_id", IsRequired = true)] internal string SessionId = "";
        [DataMember(Name = "capture_id", IsRequired = true)] internal string CaptureId = "";
        [DataMember(Name = "generation", IsRequired = true)] internal long Generation;
        [DataMember(Name = "kind")] internal string Kind = "final";
        [DataMember(Name = "mode")] internal string Mode = "baseline";
        [DataMember(Name = "session_ref")] internal string? SessionRef;
        [DataMember(Name = "capture_ref")] internal string? CaptureRef;
        [DataMember(Name = "checkpoint_interval")] internal long? CheckpointInterval;
        [DataMember(Name = "checkpoint_limit")] internal int? CheckpointLimit;
        [DataMember(Name = "checkpoint_limit_reached")] internal bool CheckpointLimitReached;
        [DataMember(Name = "completed_checkpoints")] internal int CompletedCheckpoints;
        [DataMember(Name = "skipped_checkpoints")] internal long SkippedCheckpoints;
        [DataMember(Name = "failed_checkpoints")] internal long FailedCheckpoints;
        [DataMember(Name = "last_checkpoint_error")] internal string? CheckpointError;
        [DataMember(Name = "frequency_hz", IsRequired = true)] internal long Frequency;
        [DataMember(Name = "origin_ticks", IsRequired = true)] internal long Origin;
        [DataMember(Name = "utc_anchor")] internal string Anchor = "";
        [DataMember(Name = "start_us")] internal long StartUs;
        [DataMember(Name = "end_us")] internal long EndUs;
        [DataMember(Name = "start_ticks")] internal long Start;
        [DataMember(Name = "end_ticks")] internal long End;
        [DataMember(Name = "completion")] internal string Completion = "";
        [DataMember(Name = "trigger")] internal string? Trigger;
        [DataMember(Name = "trigger_us")] internal long? TriggerUs;
        [DataMember(Name = "trigger_ticks")] internal long? TriggerTicks;
        [DataMember(Name = "short_prehistory")] internal bool ShortPrehistory;
        [DataMember(Name = "tail_frame_drops")] internal long TailFrameDrops;
        [DataMember(Name = "selected_frame")] internal long? SelectedFrame;
        [DataMember(Name = "scenario")] internal string Scenario = "";
        [DataMember(Name = "scenario_override")] internal string? ScenarioOverride;
        [DataMember(Name = "session_name")] internal string? SessionName;
        [DataMember(Name = "capture_name")] internal string? CaptureName;
        [DataMember(Name = "recording", EmitDefaultValue = false)] internal RecordingInfo? Recording;
        [DataMember(Name = "bookmarks")] internal Bookmark[]? Bookmarks;
        [DataMember(Name = "bookmarks_overwritten")] internal long BookmarksOverwritten;
        [DataMember(Name = "sounding_version")] internal string Version = ProductVersion.Value;
        [DataMember(Name = "writer_assembly")] internal string? WriterAssembly;
        [DataMember(Name = "scripts_sha256")] internal string? Hash;
        internal string? KeelVersion, BepInExVersion;
        [DataMember(Name = "game_version")] internal string? GameVersion;
        [DataMember(Name = "width_px")] internal int? Width;
        [DataMember(Name = "height_px")] internal int? Height;
        [DataMember(Name = "target_fps")] internal int? FrameCap;
        [DataMember(Name = "vsync_count")] internal int? VSync;
        [DataMember(Name = "bepinex_plugin_ids")] internal string[]? PluginIds;
        [DataMember(Name = "gpu_alignment")] internal string GpuAlignment = "receipt_only";
        [DataMember(Name = "gpu_timing_issue", EmitDefaultValue = false)] internal string? GpuTimingIssue;
        [DataMember(Name = "linux_rss")] internal string Rss = "UnverifiedPlatform";
        [DataMember(Name = "unit_count")] internal string Units = "Unavailable";
        [DataMember(Name = "unity_version")] internal string? Unity;
        [DataMember(Name = "graphics_api")] internal string? Graphics;
        [DataMember(Name = "compatibility")] internal string? Compatibility;
        [DataMember(Name = "frame_timing_enabled")] internal bool? TimingEnabled;
        [DataMember(Name = "player_os")] internal string? PlayerOs;
        [DataMember(Name = "player_arch")] internal string? Architecture;
        [DataMember(Name = "host_os")] internal string? Host;
        [DataMember(Name = "coverage_id")] internal int Coverage = 1;
        [DataMember(Name = "detail_enabled")] internal bool Detail = false;
        [DataMember(Name = "segments")] internal SegmentInfo[] Segments = Array.Empty<SegmentInfo>();
        [DataMember(Name = "counters")] internal CounterDefinition[] Counters = Array.Empty<CounterDefinition>();
        [DataMember(Name = "tables")] internal TableInfo[] Tables = Array.Empty<TableInfo>();

#if !SOUNDING_READER
        /// <summary>Builds final metadata from frozen evidence and requires any selected frame to still be retained.</summary>
        internal static CaptureManifest Create(FrozenCapture data, string scenario, long? selection)
        {
            var clock = data.Timebase;
            var last = data.LastSegment;
            var catalog = data.Catalog;
            var segments = new SortedDictionary<long, CaptureSegment>();
            void Add(CaptureSegment segment)
            {
                // A bookmark before the first heartbeat can refer to the initial, unlabeled segment.
                if (segment.Boundary.HasValue || !segments.ContainsKey(segment.Number))
                    segments[segment.Number] = segment;
            }
            bool found = false;
            for (int i = 0; i < data.Frames.Count; i++)
            {
                var frame = data.Frames[i];
                Add(frame.Segment);
                if (frame.Number == selection) found = true;
            }
            if (selection.HasValue && !found) throw new ArgumentOutOfRangeException(nameof(selection));
            for (int i = 0; i < data.Memory.Count; i++) Add(data.Memory[i].Segment);
            for (int i = 0; i < data.Markers.Count; i++) Add(data.Markers[i].Segment);
            for (int i = 0; i < data.Trends.Count; i++) Add(data.Trends[i].Segment);
            foreach (var segment in data.Measurements.Segments) if (segment != null) Add(segment);
            Add(last);

            var definitions = new List<CounterDefinition>();
            if (catalog != null)
                for (var key = Metric.MainThread; key <= Metric.WorkingSet; key++)
                    definitions.Add(new CounterDefinition(key, CounterCatalog.Describe(key)));

            string? description = data.Scenario ?? (ScenarioContext.SafeTitle(scenario) ? scenario : null);
            var checkpoints = data.Checkpoints;
            return new CaptureManifest
            {
                Major = 2, Minor = 0,
                SessionRef = last.CaptureRef is string reference ? reference.Substring(0, reference.LastIndexOf("-C", StringComparison.Ordinal)) : null, CaptureRef = last.CaptureRef,
                CheckpointInterval = checkpoints?.Options.Interval, CheckpointLimit = checkpoints?.Options.Limit,
                CheckpointLimitReached = checkpoints?.AtLimit ?? false, CompletedCheckpoints = checkpoints?.Completed ?? 0,
                SkippedCheckpoints = checkpoints?.Skipped ?? 0, FailedCheckpoints = checkpoints?.Failed ?? 0,
                CheckpointError = checkpoints?.Error,
                SessionId = last.SessionId.ToString("N"), CaptureId = last.CaptureId.ToString("N"),
                Generation = last.Generation, Origin = clock.OriginTicks, Frequency = clock.Frequency,
                Anchor = clock.UtcAnchor.ToString("O", CultureInfo.InvariantCulture),
                Calibration = data.History.Calibration,
                Methods = data.Methods,
                Start = data.StartTicks, StartUs = clock.ToMicroseconds(data.StartTicks),
                End = data.CutoffTicks, EndUs = clock.ToMicroseconds(data.CutoffTicks),
                Completion = data.Completion.ToString(), Trigger = data.Trigger?.ToString(),
                TriggerTicks = data.TriggerTicks,
                TriggerUs = data.TriggerTicks is long ticks ? clock.ToMicroseconds(ticks) : (long?)null,
                ShortPrehistory = data.ShortPrehistory, TailFrameDrops = data.TailFrameDrops,
                SelectedFrame = selection, Recording = new RecordingInfo(data),
                Scenario = description ?? (string.IsNullOrWhiteSpace(scenario) ? data.LatestContext.Display : "Unspecified"),
                ScenarioOverride = description ?? (string.IsNullOrWhiteSpace(scenario) ? null : "Unspecified"), SessionName = data.SessionName, CaptureName = data.CaptureName,
                Bookmarks = Enumerable.Range(0, data.Bookmarks.Count).Select(i => data.Bookmarks[i]).ToArray(),
                BookmarksOverwritten = data.Bookmarks.Overwritten,
                WriterAssembly = typeof(CaptureManifest).Assembly.GetName().Name,
                Hash = data.ScriptsHash is string hash && hash.Length == 64 && hash.All(Uri.IsHexDigit) ? hash : null,
                KeelVersion = Label(catalog?.KeelVersion), BepInExVersion = Label(catalog?.BepInExVersion),
                GameVersion = Label(catalog?.GameVersion), Width = catalog?.Width, Height = catalog?.Height,
                FrameCap = catalog?.FrameCap, VSync = catalog?.VSync,
                PluginIds = catalog?.PluginIds?.Select(Label).OfType<string>().OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                Unity = Label(catalog?.UnityVersion), Graphics = Label(catalog?.GraphicsApi),
                GpuTimingIssue = catalog?.GpuTimingIssue,
                Compatibility = Label(catalog?.Compatibility), TimingEnabled = catalog?.FrameTimingEnabled,
                PlayerOs = catalog?.Compatibility == null ? null : "Windows",
                Architecture = catalog?.Compatibility == null ? null : "x64",
                Host = catalog?.Compatibility == "Windows x64 (no Wine export)" ? "Windows" : null,
                Segments = segments.Values.Select(s => new SegmentInfo(s, clock)).ToArray(),
                Counters = definitions.ToArray()
            };
        }

#endif
        /// <summary>Filters labels to 96 UTF-16 units and a limited character set, excluding the current account and machine names.</summary>
        internal static string? Label(string? text)
        {
            if (string.IsNullOrWhiteSpace(text) || text!.Length > 96) return null;
            string user = Environment.UserName;
            if (user.Length > 0 && text.IndexOf(user, StringComparison.OrdinalIgnoreCase) >= 0) return null;
            string machine = Environment.MachineName;
            if (machine.Length > 0 && text.IndexOf(machine, StringComparison.OrdinalIgnoreCase) >= 0) return null;
            foreach (char c in text)
                if (!char.IsLetterOrDigit(c) && " .,()_+@=-\"'".IndexOf(c) < 0) return null;
            return text;
        }
    }

    [DataContract]
    internal sealed class SegmentInfo
    {
        [DataMember(Name = "segment")] internal long Number;
        [DataMember(Name = "start_ticks")] internal long Start;
        [DataMember(Name = "start_us")] internal long StartUs;
        [DataMember(Name = "frame_boundary")] internal string? Boundary;
        [DataMember(Name = "possible_misalignment")] internal bool Misaligned;
        /// <summary>Stores the segment boundary in original ticks and origin-relative microseconds.</summary>
        internal SegmentInfo(CaptureSegment s, CaptureTimebase clock)
        {
            Number = s.Number;
            Start = s.StartTicks;
            StartUs = clock.ToMicroseconds(Start);
            Boundary = s.BoundaryLabel;
            Misaligned = s.PossibleFrameMisalignment;
        }
    }

    [DataContract]
    internal sealed class CounterDefinition
    {
        [DataMember(Name = "metric")] internal string Key;
        [DataMember(Name = "source")] internal string Source;
        [DataMember(Name = "name")] internal string Name;
        [DataMember(Name = "unit")] internal string Unit;
        [DataMember(Name = "cadence")] internal string Cadence;
        /// <summary>Records the identifier and measurement definition from the counter catalog.</summary>
        internal CounterDefinition(Metric key, CounterInfo info)
        {
            Key = key.ToString();
            Source = info.Source;
            Name = info.Name;
            Unit = info.Unit;
            Cadence = info.Cadence;
        }
    }

    [DataContract]
    internal sealed class TableInfo
    {
        [DataMember(Name = "file")] internal string File;
        [DataMember(Name = "rows")] internal int Rows;
        [DataMember(Name = "overwritten")] internal long Overwritten;
        /// <summary>Records the exported row count and the number overwritten before export.</summary>
        internal TableInfo(string file, int rows, long overwritten)
        {
            File = file;
            Rows = rows;
            Overwritten = overwritten;
        }
    }
}
