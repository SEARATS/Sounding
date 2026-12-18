// Sounding · Invocation timing
//
// Purpose
//   Measure the work inside selected intervals independently of call entry and completion counts.
// Responsibilities
//   Follow only recorded same-lane edges. Subtract direct children once and expose evidence gaps.
//   Keep all reduction, indexing, and interval sorting outside measured callbacks.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Sounding
{
    /// <summary>One observation. Sequence numbers and parent references are local to this capture and lane.</summary>
    internal readonly struct Invocation
    {
        internal readonly (Guid Capture, long Generation, int Thread, int Lane, long Sequence) Id;
        internal readonly long ParentSequence, Children;
        internal readonly ProbeMethod Method;
        internal readonly long Start;
        internal readonly long? End;
        internal readonly bool Threw, NearFloor, Truncated;

        /// <summary>Retains entry identity and the available exit evidence in absolute session ticks.</summary>
        internal Invocation((Guid, long, int, int, long) id, long parent, ProbeMethod method,
            long start, long? end, long children, bool threw, bool nearFloor, bool truncated = false)
        {
            Id = id;
            ParentSequence = parent;
            Method = method;
            Start = start;
            End = end;
            Children = children;
            Threw = threw;
            NearFloor = nearFloor;
            Truncated = truncated;
        }
    }

    /// <summary>One invocation in a selection, including zero-cost ancestors needed for context.</summary>
    internal sealed class InvocationTiming
    {
        internal readonly Invocation Call;
        internal readonly bool Entered, WholeCall;
        internal readonly long? Inclusive;
        internal InvocationTiming? Parent { get; private set; }
        internal bool MissingParent => Call.ParentSequence != 0 && Parent == null;

        private readonly bool inScope;
        private int children;
        private long childTicks;
        private long? lastChildEnd;
        private bool childGap;

        // A missing parent affects ancestry. A missing child affects subtraction on this call.
        internal long? Self => childGap || children != Call.Children ? null : Inclusive - childTicks;

        /// <summary>Clips elapsed work to disjoint slices while preserving a zero-tick call at its entry.</summary>
        private InvocationTiming(Invocation call, List<(long Start, long End)> slices)
        {
            Call = call;
            if (call.End >= call.Start) Inclusive = 0;
            foreach (var slice in slices)
            {
                if (slice.End <= call.Start) continue;
                inScope |= slice.Start <= call.Start || call.End == null || slice.Start < call.End;
                if (slice.Start <= call.Start)
                {
                    Entered = true;
                    WholeCall = call.End >= call.Start && call.End <= slice.End;
                }
                if (Inclusive == null || slice.Start >= call.End) break;
                Inclusive += Math.Min(slice.End, call.End!.Value) - Math.Max(slice.Start, call.Start);
            }
        }

        /// <summary>Counts entries and adds overlapping work by thread, definition, and entry revision.</summary>
        /// <param name="rows">One reduction, including its out-of-scope context.</param>
        /// <returns>Contributing groups only. A missing duration makes that metric unavailable for its group.</returns>
        internal static IEnumerable<((Guid Capture, long Generation, int Thread, int Slot) Lane,
            ProbeMethod Method, int Entries, long? Inclusive, long? Self)> ByMethod(IEnumerable<InvocationTiming> rows)
        {
            foreach (var group in rows.Where(row => row.inScope).GroupBy(row =>
            {
                var id = row.Call.Id;
                return (Lane: (id.Capture, id.Generation, id.Thread, id.Lane), row.Call.Method.Key, row.Call.Method.Revision);
            }))
            {
                int entries = 0;
                long? inclusive = 0, self = 0;
                foreach (var row in group)
                {
                    if (row.Entered) entries++;
                    inclusive = checked(inclusive + row.Inclusive);
                    self = checked(self + row.Self);
                }
                yield return (group.Key.Lane, group.First().Call.Method, entries, inclusive, self);
            }
        }

        /// <summary>Computes per-invocation costs over the union of the selected half-open intervals.</summary>
        /// <param name="calls">Retained entries with unique identities, including any known out-of-scope parents.</param>
        /// <param name="intervals">Start and end ticks on the session clock. Empty intervals contribute nothing.</param>
        /// <returns>Rows in entry sequence order within each lane. Sum Entered separately from ticks.
        /// Null duration means unavailable. Only whole calls with valid durations qualify as complete samples.</returns>
        /// <exception cref="ArgumentException">An interval is reversed or an invocation identity is duplicated.</exception>
        internal static InvocationTiming[] Reduce(IEnumerable<Invocation> calls, params (long Start, long End)[] intervals)
        {
            var slices = new List<(long Start, long End)>();
            foreach (var slice in intervals.OrderBy(s => s.Start))
            {
                if (slice.End < slice.Start) throw new ArgumentException("Reversed time interval.", nameof(intervals));
                if (slice.Start == slice.End) continue;
                int last = slices.Count - 1;
                if (last < 0 || slice.Start > slices[last].End) slices.Add(slice);
                else slices[last] = (slices[last].Start, Math.Max(slices[last].End, slice.End));
            }

            var rows = calls.OrderBy(c => c.Id.Sequence).Select(c => new InvocationTiming(c, slices)).ToArray();
            var byId = rows.ToDictionary(row => row.Call.Id);
            foreach (var row in rows)
            {
                if (row.Call.ParentSequence == 0) continue;
                var id = row.Call.Id;
                id.Sequence = row.Call.ParentSequence;
                if (byId.TryGetValue(id, out var parent)) parent.Include(row);
            }
            return rows;
        }

        /// <summary>Accepts only enclosing parents. Direct siblings on a stack have disjoint intervals.</summary>
        private void Include(InvocationTiming child)
        {
            if (child.Call.Id.Sequence <= Call.Id.Sequence || child.Call.Start < Call.Start ||
                child.Call.End > Call.End || child.Call.Start > Call.End || child.Call.Start < lastChildEnd)
            {
                childGap = true;
                return;
            }
            child.Parent = this;
            children++;
            if (child.Inclusive == null) childGap = true;
            else childTicks += child.Inclusive.Value;
            lastChildEnd = child.Call.End;
        }
    }
}
