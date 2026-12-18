// Sounding · Probe installation and calibration
//
// Purpose
//   Measure the empty wrapper and exercise an explicit set of selected bodies.
// Responsibilities
//   Isolate installation failures and transfer every attempted patch to capture cleanup.
//   Keep calibration out of target counts and ordinary baseline recordings.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Sounding
{
    internal sealed class ProbeRun
    {
        private const int Batch = 2048, Rounds = 5;
        private readonly Dictionary<MethodInfo, ProbeCounts> installed = new Dictionary<MethodInfo, ProbeCounts>();
        internal IReadOnlyDictionary<MethodInfo, ProbeCounts> Installed => installed;
        private readonly Dictionary<MethodInfo, string> failed = new Dictionary<MethodInfo, string>();
        internal IReadOnlyDictionary<MethodInfo, string> Failed => failed;
        internal ProbeCalibration Calibration { get; private set; }

        /// <summary>Supplies the same non-inlined body before and during calibration.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Empty() { }

        /// <summary>Times one warmed batch in stopwatch ticks, using the same call site on both paths.</summary>
        private static long Measure(Action? call, int count)
        {
            long start = Stopwatch.GetTimestamp();
            if (call == null)
                for (int i = 0; i < count; i++) Empty();
            else
                for (int i = 0; i < count; i++) call();
            return Stopwatch.GetTimestamp() - start;
        }

        /// <summary>Requires exactly one completion per warmup and timed call before admitting real targets.</summary>
        private static ProbeCalibration Calibrate(CaptureSampling sampling, Action? empty)
        {
            var hook = ProbeHook.Create(0);
            sampling.Own(hook);
            var bare = new long[Rounds];
            var timed = new long[Rounds];
            var spans = new long[Rounds];
            Measure(empty, 256);
            for (int i = 0; i < Rounds; i++) bare[i] = Measure(empty, Batch);
            hook.Install((empty ?? Empty).Method);
            Measure(empty, 256);
            for (int i = 0; i < Rounds; i++)
            {
                long start = hook.Counts.Ticks;
                timed[i] = Measure(empty, Batch);
                spans[i] = hook.Counts.Ticks - start;
            }
            if (hook.Counts.Calls != 256 + Rounds * Batch || hook.Counts.Exceptions != 0)
                throw new InvalidOperationException("Empty-call probe count mismatch.");
            hook.Dispose();
            Array.Sort(bare);
            Array.Sort(timed);
            Array.Sort(spans);
            return new ProbeCalibration(Batch, Rounds, bare[Rounds / 2], timed[Rounds / 2], spans[Rounds / 2]);
        }

        /// <summary>Installs an explicit, bounded plan on the game thread while the session is arming.</summary>
        /// <param name="sampling">Current capture's retryable registration owner.</param>
        /// <param name="targets">Selected managed methods. Duplicate entries share one installation.</param>
        /// <param name="empty">Optional offline wrapper used to simulate Harmony dispatch.</param>
        /// <remarks>Failed calibration or rollback aborts setup. An isolated target failure leaves peers available.</remarks>
        internal void Attach(CaptureSampling sampling, MethodInfo[] targets, Action? empty)
        {
            if (targets.Length == 0 || targets.Length > 256)
                throw new ArgumentOutOfRangeException(nameof(targets));
            Calibration = Calibrate(sampling, empty);
            var seen = new HashSet<MethodInfo>();
            foreach (var target in targets)
            {
                if (!seen.Add(target)) continue;
                var hook = ProbeHook.Create(installed.Count);
                hook.Counts.Closed = true;
                hook.Counts.Floor = Calibration.Floor;
                sampling.Own(hook);
                try
                {
                    hook.Install(target);
                }
                catch (Exception error)
                {
                    hook.Dispose();
                    failed.Add(target, error.GetType().Name);
                    continue;
                }
                installed.Add(target, hook.Counts);
            }
        }

        /// <summary>Opens target counters only after every provider has finished attaching.</summary>
        internal void Open()
        {
            foreach (var counts in installed.Values) counts.Closed = false;
        }

        /// <summary>Closes all admissions before a provider can run callbacks during cleanup.</summary>
        internal void Close()
        {
            foreach (var counts in installed.Values) counts.Closed = true;
        }
    }
}
