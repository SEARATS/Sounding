// Sounding · Capture-owned Harmony hooks
//
// Purpose
//   Time a selected wrapper without changing its inputs, result, or exception.
// Responsibilities
//   Bind a slot before sampling, close each call once, and remove only this owner's patches.
// Threading and performance
//   The game thread creates closed hook types once per slot. Their static fields let
//   callbacks reach the current counter and invocation trace without reflection.

using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace Sounding
{
    /// <summary>Diagnostic counts for one installed target. No reference to a session or another generation.</summary>
    internal sealed class ProbeCounts
    {
        internal long Calls, Exceptions, Ticks, NearFloor;
        internal double Floor;
        internal volatile bool Closed;
        internal InvocationTrace? Trace;
        internal int Slot;
    }

    internal struct ProbeCall
    {
        internal ProbeCounts? Counts;
        internal long Start;
        internal InvocationLane? Lane;
        internal int Sequence;
    }

    internal abstract class ProbeHook : IDisposable
    {
        internal const string Owner = "dev.sewerlabs.sounding.probes";
        private static readonly Harmony Patcher = new Harmony(Owner);
        private MethodInfo? target;
        internal readonly ProbeCounts Counts = new ProbeCounts();

        // Encode the slot number as a type. Reuse at most 256 closed types across
        // captures. A delayed finalizer uses its own state, never the new binding.
        private sealed class Zero<T> { }
        private sealed class One<T> { }

        /// <summary>Allocates a binding for an index in the bounded installation plan.</summary>
        internal static ProbeHook Create(int slot)
        {
            Type tag = typeof(object);
            for (; slot > 0; slot >>= 1)
                tag = ((slot & 1) == 0 ? typeof(Zero<>) : typeof(One<>)).MakeGenericType(tag);
            return (ProbeHook)Activator.CreateInstance(typeof(Site<>).MakeGenericType(tag), true)!;
        }

        /// <summary>Rejects an occupied slot or owner before acquiring responsibility for this method.</summary>
        internal void Install(MethodInfo method)
        {
            if (method.IsGenericMethod || method.ContainsGenericParameters || method.IsAbstract ||
                method.GetMethodBody() == null || method.ReturnType.IsByRef)
                throw new NotSupportedException("Probe requires a concrete managed method with a value or void return.");
            if (Harmony.GetPatchInfo(method)?.Owners.Contains(Owner) == true)
                throw new InvalidOperationException("Probe owner already present.");
            Bind();
            // HarmonyX can add registrations and then throw while rebuilding the wrapper.
            target = method;
            var type = GetType();
            var prefix = new HarmonyMethod(type.GetMethod(nameof(Site<object>.Prefix))!) { priority = Priority.First };
            var finalizer = new HarmonyMethod(type.GetMethod(nameof(Site<object>.Finalizer))!) { priority = Priority.Last };
            Patcher.Patch(method, prefix: prefix, finalizer: finalizer);
            var info = Harmony.GetPatchInfo(method);
            if (info == null || info.Prefixes.Count(p => p.owner == Owner) != 1 ||
                info.Finalizers.Count(p => p.owner == Owner) != 1)
                throw new InvalidOperationException("Incomplete probe installation.");
        }

        /// <summary>Publishes this slot's fresh counters unless another capture still owns it.</summary>
        protected abstract void Bind();

        /// <summary>Releases this binding only after Harmony has rebuilt the peer chain.</summary>
        protected abstract void Unbind();

        /// <summary>Stops counting before detachment. A failed wrapper rebuild remains pending for retry.</summary>
        public void Dispose()
        {
            Counts.Closed = true;
            if (target == null) return;
            // Keep the closed slot reserved while a failed detachment could still dispatch.
            Patcher.Unpatch(target, HarmonyPatchType.All, Owner);
            if (Harmony.GetPatchInfo(target)?.Owners.Contains(Owner) == true)
                throw new InvalidOperationException("Probe detachment incomplete.");
            Unbind();
            target = null;
        }

        private sealed class Site<T> : ProbeHook
        {
            private static ProbeCounts? current;

            /// <summary>Admits only one live binding per slot.</summary>
            protected override void Bind()
            {
                if (Interlocked.CompareExchange(ref current, Counts, null) != null)
                    throw new InvalidOperationException("Probe slot already in use.");
            }

            /// <summary>Allows teardown retry without clearing a later binding.</summary>
            protected override void Unbind() => Interlocked.CompareExchange(ref current, null, Counts);

            /// <summary>Starts a wrapper interval even when a peer subsequently skips the original.</summary>
            public static void Prefix(out ProbeCall __state)
            {
                __state = default;
                var counts = Volatile.Read(ref current);
                if (counts == null || counts.Closed) return;
                counts.Trace!.Enter(counts.Slot, ref __state);
                __state.Counts = counts;
            }

            /// <summary>Consumes the state once, even if a peer finalizer throws and Harmony revisits the chain.</summary>
            public static void Finalizer(ref ProbeCall __state, Exception? __exception)
            {
                var counts = __state.Counts;
                __state.Counts = null;
                if (counts == null || counts.Closed) return;
                long end = counts.Trace!.Clock.ReadTicks();
                long elapsed = end - __state.Start;
                __state.Lane?.Exit(__state.Sequence, end, __exception != null, elapsed <= counts.Floor);
                Interlocked.Add(ref counts.Ticks, elapsed);
                if (elapsed <= counts.Floor) Interlocked.Increment(ref counts.NearFloor);
                if (__exception != null) Interlocked.Increment(ref counts.Exceptions);
                Interlocked.Increment(ref counts.Calls);
            }
        }
    }
}
