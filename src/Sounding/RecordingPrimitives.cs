// Sounding · Portable recording identities and observations
//
// Purpose
//   Interpret the same frame, mission, and segment evidence on both native clients and in the recorder.
// Responsibilities
//   Keep published data independent of Unity callbacks, bindings, and capture ownership.
// Design references
//   Sections 20, 36, 39, and 148.

using System;
using System.Globalization;

namespace Sounding
{
    internal enum FrameBoundary { PlayerLoopStart, UpdateFallback }
    internal enum MarkerKind { Manual, BoundaryChanged, FrameSkipped, SceneChanged, ClockReset, MissionChanged, Hitch, PanelShown, PanelHidden, OverlayShown, OverlayHidden, External, ManualTakeover, ScenarioChanged }
    internal readonly struct CaptureMarker
    {
        internal readonly long Order;
        internal readonly ScenarioContext Previous, Current;
        internal readonly long? Frame, Start;
        internal readonly MissionReading Mission;

        /// <summary>Preserves the original event position, frame context, and mission reading.</summary>
        internal CaptureMarker(CaptureSegment segment, long ticks, MarkerKind kind, long order = 0,
            ScenarioContext previous = default, ScenarioContext current = default,
            long? frame = null, long? start = null, MissionReading mission = default)
        {
            Order = order;
            Previous = previous;
            Current = current;
            Frame = frame;
            Start = start;
            Mission = mission;
            Segment = segment;
            Ticks = ticks;
            Kind = kind;
        }
        internal CaptureSegment Segment { get; }
        internal long Ticks { get; }
        internal MarkerKind Kind { get; }
    }

    internal enum MissionStatus { Unavailable, Identifying, UnknownBuild, BindingFailed, OutsideMission, ReadFailed, Paused, Playing }

    internal readonly struct MissionReading
    {
        /// <summary>Retains explicit absence separately from a measured zero on the mission clock.</summary>
        internal MissionReading(MissionStatus status, double? seconds = null, float? requested = null, double? achieved = null,
            bool awaitingClock = false)
        {
            Status = status;
            Seconds = seconds;
            Requested = requested;
            Achieved = achieved;
            AwaitingClock = awaitingClock;
        }

        internal bool AwaitingClock { get; }
        internal MissionStatus Status { get; }
        internal double? Seconds { get; }
        internal float? Requested { get; }
        internal double? Achieved { get; }
    }

    internal enum CaptureFormat { Compressed, Uncompressed }
    internal enum CaptureState { Idle, Arming, Armed, Tail, Closing, Frozen, Writing, Disposed }

    // Immutable so a retained record keeps its identity across segment changes and re-arms.
    internal sealed class CaptureSegment
    {
        /// <summary>Identifies a contiguous interval within one capture and its sampling boundary.</summary>
        internal CaptureSegment(Guid sessionId, Guid captureId, long generation, long number, long startTicks,
            FrameBoundary? boundary = null, string? captureRef = null)
        {
            SessionId = sessionId;
            CaptureId = captureId;
            CaptureRef = captureRef;
            Generation = generation;
            Number = number;
            StartTicks = startTicks;
            Boundary = boundary;
        }

        internal Guid SessionId { get; }
        internal Guid CaptureId { get; }
        internal string? CaptureRef { get; }
        internal long Generation { get; }
        internal long Number { get; }
        internal long StartTicks { get; }
        internal FrameBoundary? Boundary { get; }
        internal string? BoundaryLabel => Boundary == FrameBoundary.PlayerLoopStart ? "player_loop_start" :
            Boundary == FrameBoundary.UpdateFallback ? "update_fallback" : null;
        internal bool PossibleFrameMisalignment => Boundary == FrameBoundary.UpdateFallback;
    }

    internal enum CaptureCompletion { Stopped, TailElapsed }

    internal static class CaptureDirectory
    {
        // ISO 8601 basic UTC, at the same precision as the manifest's start_us.
        private const string Format = "yyyyMMdd'T'HHmmss.ffffff'Z'";

        /// <summary>Reconstructs the legacy timestamp from the recording clock anchor.</summary>
        internal static string Timestamp(DateTimeOffset anchor, long startUs) =>
            anchor.AddTicks(checked(startUs * 10)).ToString(Format, CultureInfo.InvariantCulture);

        /// <summary>Recognizes both legacy GUID names and timestamped capture directories.</summary>
        internal static bool TryParse(string name, out Guid id, out string? timestamp)
        {
            timestamp = null;
            int separator = name.IndexOf('_');
            if (separator < 0) return Guid.TryParseExact(name, "N", out id); // Legacy folder.
            timestamp = name.Substring(0, separator);
            return Guid.TryParseExact(name.Substring(separator + 1), "N", out id) &&
                DateTimeOffset.TryParseExact(timestamp, Format, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out _);
        }
    }

    internal static class FrameLookup
    {
        /// <summary>Searches ordered retained frames without assuming every intervening number survived.</summary>
        internal static FrameRecord? Find(IHistoryView<FrameRecord> rows, long number)
        {
            int left = 0, right = rows.Count - 1;
            while (left <= right)
            {
                int middle = left + (right - left) / 2;
                var frame = rows[middle];
                if (frame.Number == number) return frame;
                if (frame.Number < number) left = middle + 1;
                else right = middle - 1;
            }
            return null;
        }
    }
}
