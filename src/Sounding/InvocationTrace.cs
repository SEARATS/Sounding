// Sounding · Per-thread invocation recording
//
// Purpose
//   Preserve the nearest measured parent, entry binding, and interval of each instrumented call.
// Responsibilities
//   Publish immutable method evidence on the main thread and keep one stack per executing thread.
// Threading and performance
//   Callbacks write only to their own preallocated lane. Entries and exits publish separately.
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
        private readonly InvocationLane[] lanes;
        private ProbeMethod[] methods;
        private int missedThreads;
        internal readonly SessionClock Clock;

        /// <summary>Prepares one capture's lanes. The calibration control needs only the calling thread.</summary>
        internal InvocationTrace(CaptureSegment capture, SessionClock clock, IEnumerable<(Guid, int)> keys,
            int threadCount = 32)
        {
            Clock = clock;
            methods = keys.Select(key => new ProbeMethod(key, null, null)).ToArray();
            lanes = new InvocationLane[threadCount];
            for (int i = 0; i < lanes.Length; i++)
                lanes[i] = new InvocationLane(capture.CaptureId, capture.Generation, i);
        }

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

        /// <summary>Samples the binding and clock together, then reserves a sequence on this thread only.</summary>
        internal void Enter(int slot, ref ProbeCall call)
        {
            ProbeMethod[] current;
            do
            {
                current = Volatile.Read(ref methods);
                call.Start = Clock.ReadTicks();
            } while (current != Volatile.Read(ref methods));

            // Compare thread objects too. The runtime can recycle a managed ID after a thread ends.
            var thread = Thread.CurrentThread;
            foreach (var lane in lanes)
            {
                if (!lane.Owns(thread)) continue;
                call.Sequence = lane.Enter(current[slot], call.Start);
                if (call.Sequence != 0) call.Lane = lane;
                return;
            }
            Interlocked.Increment(ref missedThreads);
        }

        internal bool Incomplete => Volatile.Read(ref missedThreads) != 0 || lanes.Any(lane => lane.Incomplete);

        /// <summary>Reads published entries in sequence order within each lane, without joining worker stacks.</summary>
        internal IEnumerable<Invocation> Read() => lanes.SelectMany(lane => lane.Read());
    }

    internal sealed class InvocationLane
    {
        private readonly Guid capture;
        private readonly long generation;
        private readonly int index;
        private Thread? owner;
        private int threadId;
        private int published, top, depth;
        internal volatile bool Incomplete;

        // Append only. The previous top is both the measured parent and the return link.
        // Sequence zero denotes a known root. Slots are never recycled within this trace.
        // Fixed staging for explicit runs, enough for the warmed 11,000-call control.
        // Shared capacity, rolling retention, and truncation belong to 3.2c.
        private readonly Entry[] entries = new Entry[12 * 1024];
        private struct Entry
        {
            internal ProbeMethod Method;
            internal long Start, End;
            internal int Parent, Children;
            internal bool Threw, NearFloor, Complete;
        }

        /// <summary>Reserves an independent sequence namespace even if the runtime reuses a thread ID.</summary>
        internal InvocationLane(Guid capture, long generation, int index)
        {
            this.capture = capture;
            this.generation = generation;
            this.index = index;
        }

        /// <summary>Claims a free lane once, or checks the permanent owner of an occupied lane.</summary>
        internal bool Owns(Thread thread)
        {
            var current = Volatile.Read(ref owner);
            return current == thread || (current == null &&
                Interlocked.CompareExchange(ref owner, thread, null) == null);
        }

        /// <summary>Publishes entry before the call runs. Even a lost child prevents a false self duration.</summary>
        internal int Enter(ProbeMethod method, long start)
        {
            if (top != 0) entries[top - 1].Children++;
            int next = published + 1;
            if (next == 1) threadId = Environment.CurrentManagedThreadId;
            if (next > entries.Length || depth == 64)
            {
                Incomplete = true;
                return 0;
            }
            ref var entry = ref entries[next - 1];
            entry.Method = method;
            entry.Start = start;
            entry.Parent = top;
            top = next;
            depth++;
            Volatile.Write(ref published, next);
            return next;
        }

        /// <summary>Completes only the active invocation. An exception closes the same interval as a return.</summary>
        internal void Exit(int sequence, long end, bool threw, bool nearFloor)
        {
            if (top != sequence || owner != Thread.CurrentThread)
            {
                Incomplete = true;
                return;
            }
            ref var entry = ref entries[sequence - 1];
            top = entry.Parent;
            depth--;
            entry.End = end;
            entry.Threw = threw;
            entry.NearFloor = nearFloor;
            Volatile.Write(ref entry.Complete, true);
        }

        /// <summary>Copies a published prefix. An open record contributes an entry without a fabricated duration.</summary>
        internal IEnumerable<Invocation> Read()
        {
            int count = Volatile.Read(ref published);
            for (int i = 0; i < count; i++)
            {
                bool complete = Volatile.Read(ref entries[i].Complete);
                yield return new Invocation((capture, generation, threadId, index, i + 1),
                    entries[i].Parent, entries[i].Method, entries[i].Start,
                    complete ? entries[i].End : (long?)null, complete ? entries[i].Children : 0,
                    complete && entries[i].Threw, complete && entries[i].NearFloor);
            }
        }
    }
}
