// Sounding · Investigation phase history
//
// Purpose
//   Retain nested boundaries and elapsed coverage within one capture.
// Responsibilities
//   Enforce phase limits, close the active stack, and account for truncated intervals.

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
        internal readonly int Number;
        internal readonly string Id;
        internal readonly string? ParentId;
        internal readonly int Depth;
        internal readonly Bookmark Marker;

        /// <summary>Freezes the Begin identity, ancestry, and bookmark independently of any later End.</summary>
        internal PhaseStart(int number, string? parentId, int depth, Bookmark marker)
        {
            Number = number;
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

        internal readonly int Parent;
        internal readonly PhaseTotals Own = new PhaseTotals();
        internal readonly CoverageEdge Opening;
        internal CoverageEdge Closing;
        internal int LastDescendant, Run;
        internal CompletedRanks InclusiveRanks, ExclusiveRanks;

        /// <summary>Captures the parent number and coverage baseline before sampling this phase.</summary>
        internal InvestigationPhase(PhaseStart start, int parent, CoverageEdge opening)
        {
            Start = start;
            Parent = parent;
            Opening = opening;
        }

        /// <summary>Closes the phase at an explicit End bookmark.</summary>
        internal void Complete(Bookmark marker)
        {
            End = marker;
            EndTicks = marker.Ticks;
            EndSegment = marker.Segment;
        }

        /// <summary>Records the applied cutoff without fabricating an End bookmark.</summary>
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
        private readonly CaptureHistory history;
        private InvestigationPhase[]? records;
        private InvestigationPhase? beforeChange;
        private long? changedAt;
        private NextInterval? next;
        private ulong[]? scratch;

        /// <summary>Links one phase stack to its capture's cumulative and retained measurements.</summary>
        internal PhaseHistory(CaptureHistory history) => this.history = history;

        // A tick belongs to the scope in effect immediately before all its
        // boundaries, independent of the order in which the callbacks arrive.
        /// <summary>Saves the pre-change owner once per tick and shares the next interval across unresolved edges.</summary>
        private CoverageEdge Boundary(long ticks)
        {
            if (changedAt != ticks)
            {
                changedAt = ticks;
                beforeChange = Active;
            }
            return new CoverageEdge(ticks, history.TotalTicks, next ??= new NextInterval());
        }

        /// <summary>Selects the innermost phase whose open-left, closed-right interval contains the tick.</summary>
        private InvestigationPhase? Owner(long ticks) => changedAt == ticks ? beforeChange : Active;

        /// <summary>Resolves pending coverage edges and charges one whole positive interval to at most one leaf.</summary>
        internal int Frame(long start, long end, ulong duration, ulong frequency, bool hitch)
        {
            var owner = Owner(end);
            if (next != null)
            {
                next.Owner = owner?.Start.Number ?? 0;
                next.Start = start;
                next.End = end;
                next = null;
            }
            if (owner == null) return 0;
            owner.Own.Frames.Add(duration, frequency, hitch);
            return owner.Start.Number;
        }

        /// <summary>Applies the same boundary tie rule to the memory sample and records its exclusive run.</summary>
        internal void Memory(long ticks, long segment, in MemoryCounters values)
        {
            var owner = Owner(ticks);
            if (owner != null) owner.Own.Observe(ticks, segment, owner.Run, values);
        }

        private readonly int[] stack = new int[DepthLimit];
        internal int Count { get; private set; }
        internal int Depth { get; private set; }
        internal int Truncated { get; private set; }
        internal InvestigationPhase this[int index] => index >= 0 && index < Count
            ? records![index] : throw new ArgumentOutOfRangeException(nameof(index));
        internal InvestigationPhase? Active => Depth == 0 ? null : this[stack[Depth - 1]];
        // Count one boundary on push and one on pop, even for repeated names.
        internal int Version => Count * 2 - Depth;

        /// <summary>Returns the rejection reason for an invalid push or pop, or null without mutating the stack.</summary>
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

        /// <summary>Pushes an accepted Begin with the next capture-local ID and the current phase as parent.</summary>
        internal PhaseStart Begin(Bookmark marker)
        {
            records ??= new InvestigationPhase[Capacity];
            var start = new PhaseStart(Count + 1, Active?.Start.Id, Depth + 1, marker);
            records[Count] = new InvestigationPhase(start, Active?.Start.Number ?? 0, Boundary(marker.Ticks));
            stack[Depth] = Count;
            Depth++;
            Count++;
            return start;
        }

        /// <summary>Completes the innermost phase and returns its original Begin identity.</summary>
        internal PhaseStart End(Bookmark marker)
        {
            var current = Active!;
            current.Complete(marker);
            Close(current, marker.Ticks);
            return current.Start;
        }

        /// <summary>Counts and closes only the phases still open at the applied cutoff.</summary>
        internal void Truncate(long ticks, long segment, CaptureCompletion reason)
        {
            Truncated += Depth;
            while (Active is InvestigationPhase current)
            {
                current.Truncate(ticks, segment, reason);
                Close(current, ticks);
            }
        }

        /// <summary>Seals subtree bounds and available ranks, then resumes the parent after the child interval.</summary>
        private void Close(InvestigationPhase current, long ticks)
        {
            current.Closing = Boundary(ticks);
            current.LastDescendant = Count;
            Depth--;
            if (Active is InvestigationPhase parent && ticks > current.Start.Marker.Ticks) parent.Run++;

            // Only the three ranks and their adjacent values survive the raw ring.
            int first = current.Start.Number;
            var frames = history.Frames;
            if (frames.Count == 0) return;
            var work = scratch ??= new ulong[CaptureHistory.FrameCapacity];
            current.InclusiveRanks = CompletedRanks.Read(frames, work, first, Count, current.Start.Marker.Ticks);
            current.ExclusiveRanks = first == Count ? current.InclusiveRanks :
                CompletedRanks.Read(frames, work, first, first, current.Start.Marker.Ticks);
        }

        /// <summary>Copies open phases from outermost to innermost for a stable control observation.</summary>
        internal PhaseStart[] Snapshot()
        {
            if (Depth == 0) return Array.Empty<PhaseStart>();
            var copy = new PhaseStart[Depth];
            for (int i = 0; i < Depth; i++) copy[i] = this[stack[i]].Start;
            return copy;
        }
    }
}
