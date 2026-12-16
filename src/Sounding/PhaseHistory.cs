using System;
using System.Globalization;

namespace Sounding
{
    internal enum PhaseAction { None, Begin, End }
    internal enum PhaseState { Active, Completed, Truncated }

    // A copy of this value can cross the control worker boundary. Ending the phase
    // must never change a pending snapshot or the reply retained for a Begin.
    internal readonly struct PhaseStart
    {
        internal readonly string Id;
        internal readonly string? ParentId;
        internal readonly int Depth;
        internal readonly Bookmark Marker;

        internal PhaseStart(int number, string? parentId, int depth, Bookmark marker)
        {
            Id = "P" + number.ToString("D4", CultureInfo.InvariantCulture);
            ParentId = parentId;
            Depth = depth;
            Marker = marker;
        }
    }

    internal sealed class InvestigationPhase
    {
        internal readonly PhaseStart Start;
        internal Bookmark? End { get; private set; }
        internal long? EndTicks { get; private set; }
        internal long? EndSegment { get; private set; }
        internal long? DurationTicks => EndTicks - Start.Marker.Ticks;
        internal CaptureCompletion? Cutoff { get; private set; }
        internal PhaseState State => End.HasValue ? PhaseState.Completed :
            Cutoff.HasValue ? PhaseState.Truncated : PhaseState.Active;

        internal InvestigationPhase(PhaseStart start) => Start = start;

        internal void Complete(Bookmark marker)
        {
            End = marker;
            EndTicks = marker.Ticks;
            EndSegment = marker.Segment;
        }

        internal void Truncate(long ticks, long segment, CaptureCompletion reason)
        {
            EndTicks = ticks;
            EndSegment = segment;
            Cutoff = reason;
        }
    }

    // One append-only record per accepted Begin. Boundary values survive both
    // marker rings and do not depend on the retention of a particular frame.
    internal sealed class PhaseHistory
    {
        internal const int Capacity = 256;
        internal const int DepthLimit = 8;
        private InvestigationPhase[]? records;
        private readonly int[] stack = new int[DepthLimit];
        internal int Count { get; private set; }
        internal int Depth { get; private set; }
        internal InvestigationPhase this[int index] => index >= 0 && index < Count
            ? records![index] : throw new ArgumentOutOfRangeException(nameof(index));
        internal InvestigationPhase? Active => Depth == 0 ? null : this[stack[Depth - 1]];
        // Count one boundary on push and one on pop, even for repeated names.
        internal int Version => Count * 2 - Depth;

        internal string? Check(PhaseAction action, string? id, string? label)
        {
            if (action == PhaseAction.Begin)
            {
                if (string.IsNullOrWhiteSpace(label) || id != null) return "invalid_parameters";
                if (Count == Capacity) return "phase_capacity_reached";
                if (Depth == DepthLimit) return "phase_depth_limit";
                return null;
            }
            if (action != PhaseAction.End) return "invalid_parameters";
            var current = Active;
            if (current == null) return "no_active_phase";
            if (id == null) return "invalid_parameters";
            return id != current.Start.Id || label != null && label != current.Start.Marker.Label
                ? "phase_mismatch" : null;
        }

        internal PhaseStart Begin(Bookmark marker)
        {
            records ??= new InvestigationPhase[Capacity];
            var start = new PhaseStart(Count + 1, Active?.Start.Id, Depth + 1, marker);
            records[Count] = new InvestigationPhase(start);
            stack[Depth] = Count;
            Depth++;
            Count++;
            return start;
        }

        internal PhaseStart End(Bookmark marker)
        {
            var current = Active!;
            current.Complete(marker);
            Depth--;
            return current.Start;
        }

        internal void Truncate(long ticks, long segment, CaptureCompletion reason)
        {
            while (Depth != 0)
                this[stack[--Depth]].Truncate(ticks, segment, reason);
        }

        internal PhaseStart[] Snapshot()
        {
            if (Depth == 0) return Array.Empty<PhaseStart>();
            var copy = new PhaseStart[Depth];
            for (int i = 0; i < Depth; i++) copy[i] = this[stack[i]].Start;
            return copy;
        }
    }
}
