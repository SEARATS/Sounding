// Sounding · Recording metadata
//
// Purpose
//   Keep whole-recording totals and scenario history when older frames roll out.
// Responsibilities
//   Reconcile cumulative counts with retained evidence and restore the context
//   of individual hitches and scenario changes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;

namespace Sounding
{
    // Lifetime totals can outlast the raw samples. After rollover the final's
    // retained-window percentiles describe only the frames still in frames.csv.
    [DataContract]
    internal sealed class RecordingInfo
    {
        [DataMember(Name = "mode", IsRequired = true)] internal string Mode;
        [DataMember(Name = "initial_context", IsRequired = true)] internal ContextInfo Initial;
        [DataMember(Name = "latest_context", IsRequired = true)] internal ContextInfo Latest;
        [DataMember(Name = "scenario_transitions", IsRequired = true)] internal long Transitions;
        [DataMember(Name = "frames", IsRequired = true)] internal long Frames;
        [DataMember(Name = "total_ticks", IsRequired = true)] internal ulong TotalTicks;
        [DataMember(Name = "worst_ticks", IsRequired = true)] internal ulong WorstTicks;
        [DataMember(Name = "over_60fps_budget", IsRequired = true)] internal long AboveBudget;
        [DataMember(Name = "hitches", IsRequired = true)] internal long Hitches;
        [DataMember(Name = "frames_trimmed", IsRequired = true)] internal long Trimmed;
        [DataMember(Name = "automatic_events_overwritten", IsRequired = true)] internal long EventsLost;
        [DataMember(Name = "event_details", IsRequired = true)] internal EventDetail[] Details;

        /// <summary>Reads cumulative totals at the checkpoint cutoff. Checkpoint events have their own rows.</summary>
        internal RecordingInfo(CheckpointData data)
        {
            var root = data.Manifest;
            Mode = root.GetProperty("mode").GetString()!;
            Initial = new ContextInfo(data.InitialContext);
            Latest = new ContextInfo(data.LatestContext);
            Transitions = data.Transitions;
            Frames = root.GetProperty("total_frames").GetInt64();
            TotalTicks = root.GetProperty("observed_ticks").GetUInt64();
            WorstTicks = root.GetProperty("worst_ticks").ValueKind == System.Text.Json.JsonValueKind.Null ?
                0 : root.GetProperty("worst_ticks").GetUInt64();
            AboveBudget = root.GetProperty("over_60fps_budget").GetInt64();
            Hitches = root.GetProperty("hitches").GetInt64();
            Trimmed = root.GetProperty("frames_trimmed").GetInt64();
            EventsLost = root.GetProperty("automatic_events_overwritten").GetInt64();
            Details = Array.Empty<EventDetail>();
        }

#if !SOUNDING_READER
        /// <summary>Collects the frozen totals and indexes event details by position in the exported marker list.</summary>
        internal RecordingInfo(FrozenCapture data)
        {
            Mode = data.Mode.WireName();
            Initial = new ContextInfo(data.InitialContext);
            Latest = new ContextInfo(data.LatestContext);
            Transitions = data.Transitions;
            Frames = data.TotalFrames;
            TotalTicks = data.TotalTicks;
            WorstTicks = data.WorstTicks;
            AboveBudget = data.AboveBudget;
            Hitches = data.Hitches;
            Trimmed = data.TrimmedFrames;
            EventsLost = data.Automatic.Overwritten;
            var details = new List<EventDetail>();
            for (int i = 0; i < data.Markers.Count; i++)
            {
                var marker = data.Markers[i];
                if (marker.Kind == MarkerKind.Hitch || marker.Kind == MarkerKind.ScenarioChanged)
                    details.Add(new EventDetail(i, marker, data.StartTicks, data.Timebase.Frequency));
            }
            Details = details.ToArray();
        }

#endif
        /// <summary>Reconciles frame and marker losses and checks that cumulative totals cover the retained samples.</summary>
        internal void Validate(CaptureReader capture)
        {
            var manifest = capture.Manifest;
            var frames = capture.Frames;
            var stats = capture.Statistics;
            if ((Mode != "continuous" && Mode != "freeze-on-hitch") ||
                Mode == "continuous" && manifest.Trigger == "Hitch" ||
                Initial == null || Latest == null || Transitions < 0 || Frames < 0 || Trimmed < 0 ||
                Frames != (decimal)frames.Count + frames.Overwritten + Trimmed + manifest.TailFrameDrops ||
                Hitches < stats.Hitches || Hitches > Frames || AboveBudget < stats.AboveBudget || AboveBudget > Frames ||
                WorstTicks < (stats.Maximum ?? 0) || WorstTicks > TotalTicks || TotalTicks < stats.TotalTicks ||
                TotalTicks > (decimal)manifest.End - manifest.Start ||
                EventsLost < 0 || manifest.BookmarksOverwritten < 0 ||
                (decimal)EventsLost + manifest.BookmarksOverwritten != capture.Markers.Overwritten ||
                manifest.Bookmarks == null || manifest.Bookmarks.Length > MarkerHistory.Capacity ||
                capture.Markers.Count - manifest.Bookmarks.Length > MarkerHistory.Capacity)
                throw new InvalidDataException("Inconsistent recording totals.");
            Initial.Read();
            Latest.Read();
        }
    }

    [DataContract]
    internal sealed class ContextInfo
    {
        [DataMember(Name = "context", IsRequired = true)] internal string Context;
        [DataMember(Name = "detection", IsRequired = true)] internal string Status;
        [DataMember(Name = "title", IsRequired = true)] internal string? Title;

        /// <summary>Records the detection status alongside the context and any known title.</summary>
        internal ContextInfo(ScenarioContext context)
        {
            Context = context.Context;
            Status = context.Status;
            Title = context.Title;
        }

        /// <summary>Reconstructs the archived context and rejects inconsistent detection or title evidence.</summary>
        internal ScenarioContext Read()
        {
            var kind = Context switch
            {
                "main_menu" => ScenarioKind.MainMenu,
                "mission_editor" => ScenarioKind.MissionEditor,
                "scenario" => ScenarioKind.Scenario,
                "campaign_mission" => ScenarioKind.CampaignMission,
                "loading" => ScenarioKind.Loading,
                "unknown" when Status == "disabled" => ScenarioKind.Disabled,
                "unknown" => ScenarioKind.Unknown,
                _ => throw new InvalidDataException("Unknown scenario context.")
            };
            var context = new ScenarioContext(kind, Title, fromArchive: true);
            if (context.Status != Status || context.Title != Title) throw new InvalidDataException("Invalid scenario evidence.");
            return context;
        }
    }

    // A hitch can outlive the frame ring, so keep its interval and source here.
    [DataContract]
    internal sealed class EventDetail
    {
        [DataMember(Name = "marker_index", IsRequired = true)] internal int Index;
        [DataMember(Name = "elapsed_seconds", IsRequired = true)] internal double Elapsed;
        [DataMember(Name = "current", IsRequired = true)] internal ContextInfo Current;
        [DataMember(Name = "previous", EmitDefaultValue = false)] internal ContextInfo? Previous;
        [DataMember(Name = "frame", EmitDefaultValue = false)] internal long? Frame;
        [DataMember(Name = "start_ticks", EmitDefaultValue = false)] internal long? Start;
        [DataMember(Name = "boundary", EmitDefaultValue = false)] internal string? Boundary;
        [DataMember(Name = "coverage", EmitDefaultValue = false)] internal string? Coverage;
        [DataMember(Name = "mission_status", EmitDefaultValue = false)] internal string? Status;
        [DataMember(Name = "mission_seconds", EmitDefaultValue = false)] internal double? Seconds;
        [DataMember(Name = "requested", EmitDefaultValue = false)] internal float? Requested;
        [DataMember(Name = "achieved", EmitDefaultValue = false)] internal double? Achieved;

        /// <summary>Stores elapsed seconds and either both scenario contexts or the hitch interval and mission reading.</summary>
        internal EventDetail(int index, CaptureMarker marker, long start, long frequency)
        {
            Index = index;
            Elapsed = (marker.Ticks - start) / (double)frequency;
            Current = new ContextInfo(marker.Current);
            if (marker.Kind == MarkerKind.ScenarioChanged)
            {
                Previous = new ContextInfo(marker.Previous);
                return;
            }
            Frame = marker.Frame;
            Start = marker.Start;
            Boundary = marker.Segment.BoundaryLabel;
            Coverage = "baseline";
            Status = marker.Mission.Status.ToString();
            Seconds = marker.Mission.Seconds;
            Requested = marker.Mission.Requested;
            Achieved = marker.Mission.Achieved;
        }

        /// <summary>Checks the marker index and elapsed time before restoring transition or hitch evidence.</summary>
        internal CaptureMarker Read(int index, CaptureSegment segment, long ticks, MarkerKind kind, CaptureManifest manifest)
        {
            if (Index != index || Current == null ||
                (!double.IsFinite(Elapsed) || Math.Abs(Elapsed - (ticks - manifest.Start) / (double)manifest.Frequency) > 0.000001))
                throw new InvalidDataException("Inconsistent marker evidence.");
            if (kind == MarkerKind.ScenarioChanged)
            {
                if (Previous == null || !Previous.Read().Confirmed || !Current.Read().Confirmed)
                    throw new InvalidDataException("Incomplete transition evidence.");
                return new CaptureMarker(segment, ticks, kind, index, Previous.Read(), Current.Read());
            }
            if (Frame == null || Frame < 1 || Frame > manifest.Recording!.Frames || !Start.HasValue ||
                Start < segment.StartTicks || ((decimal)ticks - Start.Value) * 20 < manifest.Frequency ||
                Boundary != segment.BoundaryLabel || Coverage != "baseline" ||
                !Enum.TryParse(Status, out MissionStatus status) || status.ToString() != Status)
                throw new InvalidDataException("Invalid hitch evidence.");
            return new CaptureMarker(segment, ticks, kind, index, current: Current.Read(), frame: Frame, start: Start,
                mission: new MissionReading(status, Seconds, Requested, Achieved));
        }
    }
}
