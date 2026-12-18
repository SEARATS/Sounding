// Sounding · Per-thread invocation recording
//
// Purpose
//   Preserve the nearest measured parent, entry binding, and interval of each instrumented call.
// Responsibilities
//   Publish immutable method evidence on the main thread and keep one stack per executing thread.
// Threading and performance
//   Each thread owns its stack. A shared ring recycles only completed entries.
//   A reader can see a missing exit without consuming partially written completion fields.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Sounding
{
    /// <summary>Detached evidence for a selected definition. A missing body leaves ownership unavailable.</summary>
    internal sealed class ProbeMethod
    {
        internal readonly (Guid Module, int Token) Key;
        internal readonly int? Revision;
        internal readonly OwnershipBasis? Basis;
        internal readonly string? Owner;
        internal readonly IReadOnlyList<string?> Candidates;

        /// <summary>Copies names at publication so a later scan cannot relabel either endpoint.</summary>
        internal ProbeMethod((Guid, int) key, int? revision, CatalogBody? body)
        {
            Key = key;
            Revision = revision;
            Basis = body?.Ownership.Basis;
            Owner = body?.Ownership.Owner?.Type.FullName;
            Candidates = Array.AsReadOnly(body?.Ownership.Candidates.Select(c => c.Type.FullName).ToArray()
                ?? Array.Empty<string?>());
        }
    }

    internal sealed class InvocationTrace
    {
        internal const int Capacity = 16 * 1024 * 1024 / 64;
        internal const int MaxThreads = 32, MaxDepth = 64;
        private const int DrainMilliseconds = 10;
        private readonly Guid capture;
        private readonly long generation;
        private readonly Lane[] lanes;
        private readonly Entry[] pool;
        private ProbeMethod[] methods;
        private long tickets, overwritten, threadDrops, depthDrops, poolDrops, suppressed, mismatches;
        private int writers, pending, open;
        private volatile bool stopping;
        internal readonly SessionClock Clock;

        // Only completed slots may be recycled. A negative stamp reserves the slot,
        // odd publishes the entry, and the next even stamp publishes the exit.
        // A new ticket always changes the stamp, including on the same lane.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size = 64)]
        internal struct Entry
        {
            internal long Stamp, Sequence, Parent, Start, End, Children;
            internal ProbeMethod Method;
            internal int Lane;
            internal bool Threw, NearFloor;
        }

        internal struct Frame
        {
            internal long Sequence;
            internal int Index;
        }

        private sealed class Lane
        {
            internal readonly Frame[] Stack = new Frame[MaxDepth];
            internal int Depth, Skipped;
            internal long Sequence;
            internal Thread? Owner;

            /// <summary>Claims a lane once. Thread objects distinguish recycled managed IDs.</summary>
            internal bool Owns(Thread thread)
            {
                var current = Volatile.Read(ref Owner);
                return current == thread || (current == null &&
                    Interlocked.CompareExchange(ref Owner, thread, null) == null);
            }
        }

        /// <summary>Preallocates one shared pool. The separate calibration needs only its own batch of calls.</summary>
        internal InvocationTrace(CaptureSegment segment, SessionClock clock, IEnumerable<(Guid, int)> keys,
            int calibrationCalls = 0)
        {
            capture = segment.CaptureId;
            generation = segment.Generation;
            Clock = clock;
            methods = keys.Select(key => new ProbeMethod(key, null, null)).ToArray();
            lanes = new Lane[calibrationCalls == 0 ? MaxThreads : 1];
            for (int i = 0; i < lanes.Length; i++) lanes[i] = new Lane();
            pool = new Entry[calibrationCalls == 0 ? Capacity : calibrationCalls];
        }

        internal int Used => (int)Math.Min(Interlocked.Read(ref tickets), pool.Length);
        internal long Overwritten => Interlocked.Read(ref overwritten);
        internal long ThreadDrops => Interlocked.Read(ref threadDrops);
        internal long DepthDrops => Interlocked.Read(ref depthDrops);
        internal long PoolDrops => Interlocked.Read(ref poolDrops);
        internal long Suppressed => Interlocked.Read(ref suppressed);
        internal long Mismatches => Interlocked.Read(ref mismatches);
        internal bool Sealed => Volatile.Read(ref writers) == int.MinValue;
        internal int Truncated => Sealed ? Volatile.Read(ref open) : 0;
        internal bool Incomplete => Overwritten != 0 || ThreadDrops != 0 || DepthDrops != 0 ||
            PoolDrops != 0 || Suppressed != 0 || Mismatches != 0 || Truncated != 0;

        /// <summary>Rebinds the entire plan in one publication, including definitions absent from this scan.</summary>
        internal void Publish(MethodCatalog catalog)
        {
            var bodies = catalog.Bodies.ToDictionary(body => body.Identity.Key);
            var next = methods.Select(method =>
            {
                bodies.TryGetValue(method.Key, out var body);
                return new ProbeMethod(method.Key, catalog.Revision, body);
            }).ToArray();
            Volatile.Write(ref methods, next);
        }

        /// <summary>Acquires permission for one short publication, never for the instrumented body or clock.</summary>
        internal bool TryBeginWrite()
        {
            int count = Volatile.Read(ref writers);
            while (count >= 0)
            {
                int prior = Interlocked.CompareExchange(ref writers, count + 1, count);
                if (prior == count) return true;
                count = prior;
            }
            return false;
        }

        /// <summary>Releases the final write before the session can expose the sealed trace.</summary>
        internal void EndWrite() => Interlocked.Decrement(ref writers);

        /// <summary>Closes admission, allows a short drain, and atomically bars every later publication.</summary>
        /// <param name="drain">Wait for exits only when keeping a recording.</param>
        /// <remarks>Only the game thread calls this once. If a writer was preempted, cleanup checks
        /// Sealed again on a later update. A game method that never returns cannot hold a write.</remarks>
        internal void Close(bool drain)
        {
            stopping = true;
            if (drain && Volatile.Read(ref pending) != 0)
                SpinWait.SpinUntil(() => Volatile.Read(ref pending) == 0, DrainMilliseconds);
            Interlocked.Add(ref writers, int.MinValue);
        }

        /// <summary>Samples the binding and clock before acquiring write access to this generation.</summary>
        internal void Enter(ProbeCounts counts, ref ProbeCall call)
        {
            ProbeMethod[] current;
            do
            {
                current = Volatile.Read(ref methods);
                call.Start = Clock.ReadTicks();
            } while (current != Volatile.Read(ref methods));

            if (!TryBeginWrite()) return;
            try
            {
                if (stopping) return;
                // A wrapper entry still establishes coverage if its span does not survive.
                if (!counts.Observed) counts.Observed = true;
                Interlocked.Increment(ref pending);
                call.Counts = counts;
                var thread = Thread.CurrentThread;
                for (int i = 0; i < lanes.Length; i++)
                {
                    if (!lanes[i].Owns(thread)) continue;
                    call.Lane = i;
                    Push(lanes[i], current[counts.Slot], ref call);
                    return;
                }
                call.Lane = -1;
                Interlocked.Increment(ref threadDrops);
            }
            finally { EndWrite(); }
        }

        /// <summary>Counts a missing direct child once and suppresses its subtree until that wrapper unwinds.</summary>
        private void Push(Lane lane, ProbeMethod method, ref ProbeCall call)
        {
            if (lane.Skipped != 0)
            {
                lane.Skipped++;
                Interlocked.Increment(ref suppressed);
                return;
            }
            long parent = 0;
            if (lane.Depth != 0)
            {
                var frame = lane.Stack[lane.Depth - 1];
                pool[frame.Index].Children++;
                parent = frame.Sequence;
            }
            if (lane.Depth == MaxDepth)
            {
                lane.Skipped++;
                Interlocked.Increment(ref depthDrops);
                return;
            }

            long ticket = Interlocked.Increment(ref tickets);
            int index = (int)((ticket - 1) % pool.Length);
            ref var entry = ref pool[index];
            long previous = Volatile.Read(ref entry.Stamp);
            // Never wait on a live call, a concurrent reservation, or a later lap.
            if (previous < 0 || (previous & 1) != 0 || previous / 2 >= ticket ||
                Interlocked.CompareExchange(ref entry.Stamp, -ticket, previous) != previous)
            {
                lane.Skipped++;
                Interlocked.Increment(ref poolDrops);
                return;
            }
            if (previous != 0) Interlocked.Increment(ref overwritten);
            call.Sequence = ++lane.Sequence;
            lane.Stack[lane.Depth++] = new Frame { Sequence = call.Sequence, Index = index };
            entry.Lane = call.Lane;
            entry.Sequence = call.Sequence;
            entry.Parent = parent;
            entry.Method = method;
            entry.Start = call.Start;
            entry.Children = 0;
            Interlocked.Increment(ref open);
            Volatile.Write(ref entry.Stamp, 2 * ticket - 1);
        }

        /// <summary>Commits stack, interval, and diagnostic counts together, or ignores the retired call entirely.</summary>
        internal void Exit(ProbeCounts counts, in ProbeCall call, bool threw)
        {
            long end = Clock.ReadTicks();
            if (!TryBeginWrite()) return;
            try
            {
                long elapsed = end - call.Start;
                bool near = elapsed <= counts.Floor;
                if (call.Lane >= 0) Pop(lanes[call.Lane], call.Sequence, end, threw, near);
                Interlocked.Add(ref counts.Ticks, elapsed);
                if (near) Interlocked.Increment(ref counts.NearFloor);
                if (threw) Interlocked.Increment(ref counts.Exceptions);
                Interlocked.Increment(ref counts.Calls);
                Interlocked.Decrement(ref pending);
            }
            finally { EndWrite(); }
        }

        /// <summary>Closes only the owning thread's top frame. An open slot cannot have changed hands.</summary>
        private void Pop(Lane lane, long sequence, long end, bool threw, bool near)
        {
            if (lane.Owner != Thread.CurrentThread ||
                (sequence == 0 ? lane.Skipped == 0 : lane.Depth == 0 || lane.Stack[lane.Depth - 1].Sequence != sequence))
            {
                Interlocked.Increment(ref mismatches);
                return;
            }
            if (sequence == 0)
            {
                lane.Skipped--;
                return;
            }
            ref var entry = ref pool[lane.Stack[--lane.Depth].Index];
            entry.End = end;
            entry.Threw = threw;
            entry.NearFloor = near;
            Interlocked.Decrement(ref open);
            Volatile.Write(ref entry.Stamp, entry.Stamp + 1);
        }

        /// <summary>Streams consistent records in physical slot order without pinning slots against callbacks.</summary>
        /// <returns>Live observations may span publications. Sealed observations are stable and mark every
        /// unfinished interval as truncated. Use invocation identity, never array position, for ancestry.</returns>
        internal IEnumerable<Invocation> Read()
        {
            int count = Used;
            for (int i = 0; i < count; i++)
                if (TryRead(ref pool[i], out var call)) yield return call;
        }

        /// <summary>Rejects a concurrent recycle and reads completion fields only after exit publication.</summary>
        private bool TryRead(ref Entry entry, out Invocation call)
        {
            while (true)
            {
                bool sealedTrace = Sealed;
                long stamp = Volatile.Read(ref entry.Stamp);
                if (stamp <= 0)
                {
                    call = default;
                    return false;
                }
                int lane = entry.Lane;
                bool complete = (stamp & 1) == 0;
                call = new Invocation((capture, generation, lanes[lane].Owner!.ManagedThreadId, lane, entry.Sequence),
                    entry.Parent, entry.Method, entry.Start, complete ? entry.End : (long?)null,
                    complete ? entry.Children : 0, complete && entry.Threw, complete && entry.NearFloor,
                    sealedTrace && !complete);
                if (Interlocked.Read(ref entry.Stamp) == stamp) return true;
            }
        }
    }
}
