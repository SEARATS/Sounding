// Sounding · Retail counter adapters
//
// Purpose
//   Translate available Unity and process counters into typed observations for one capture.
// Responsibilities
//   Verify units and representation at attachment, drain fresh values, and isolate unavailable sources.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;

namespace Sounding
{
    internal static class RetailCounters
    {
        /// <summary>Binds supported providers once per arm and registers native handles for capture cleanup.</summary>
        internal static CounterSet Attach(CaptureSampling sampling)
        {
            var counters = new CounterSet();
            try
            {
                counters.Catalog.UnityVersion = Application.unityVersion;
                counters.Catalog.GraphicsApi = SystemInfo.graphicsDeviceType.ToString();
                counters.Catalog.FrameTimingEnabled = FrameTimingManager.IsFeatureEnabled();
            }
            catch (Exception) { /* Optional environment metadata stays unknown. */ }

            var handles = new List<ProfilerRecorderHandle>();
            var metrics = new Dictionary<string, Metric>(StringComparer.Ordinal);
            for (var metric = Metric.MainThread; metric <= Metric.Audio; metric++)
            {
                metrics.Add(CounterCatalog.Describe(metric).Name, metric);
                counters.Disable(metric, Missing.NotAdvertised);
            }
            try { ProfilerRecorderHandle.GetAvailable(handles); }
            catch (Exception)
            {
                foreach (var metric in metrics.Values) counters.Disable(metric, Missing.ReadFailed);
                handles.Clear();
            }

            foreach (var handle in handles)
            {
                ProfilerRecorderDescription description;
                Metric metric;
                try
                {
                    description = ProfilerRecorderHandle.GetDescription(handle);
                    if (!metrics.TryGetValue(description.Name, out metric)) continue;
                }
                catch (Exception) { continue; }
                try
                {
                    var unit = CounterCatalog.Describe(metric).Unit;
                    var expected = unit == "ns" ? ProfilerMarkerDataUnit.TimeNanoseconds :
                        unit == "count" ? ProfilerMarkerDataUnit.Count : ProfilerMarkerDataUnit.Bytes;
                    if (description.UnitType != expected)
                    {
                        counters.Disable(metric, Missing.WrongUnit);
                        continue;
                    }
                    var type = description.DataType;
                    bool floatingTiming = expected == ProfilerMarkerDataUnit.TimeNanoseconds &&
                        (type == ProfilerMarkerDataType.Float || type == ProfilerMarkerDataType.Double);
                    if (!floatingTiming && type != ProfilerMarkerDataType.Int32 && type != ProfilerMarkerDataType.UInt32 &&
                        type != ProfilerMarkerDataType.Int64 && type != ProfilerMarkerDataType.UInt64)
                    {
                        counters.Disable(metric, Missing.UnsupportedType);
                        continue;
                    }
                    var reader = new Recorder(handle, floatingTiming);
                    sampling.Own(reader);
                    reader.Start();
                    counters.Bind(metric, reader.Read);
                    metrics.Remove(description.Name);
                }
                catch (Exception) { counters.Disable(metric, Missing.ReadFailed); }
            }

            counters.Bind(Metric.Collections, () => new CounterValue(GC.CollectionCount(0)));
            ProcessMemory.Bind(counters);
            try { counters.Catalog.CheckGpuClock(SystemInfo.graphicsDeviceName); }
            catch (Exception) { /* Optional adapter metadata must not stop the other counters. */ }
            return counters;
        }

        private sealed class Recorder : IDisposable
        {
            private ProfilerRecorder recorder;
            private readonly List<ProfilerRecorderSample> latest = new List<ProfilerRecorderSample>(1);
            private readonly bool floatingTiming;

            /// <summary>Retains only the latest Unity sample and remembers how to read fractional timing values.</summary>
            internal Recorder(ProfilerRecorderHandle handle, bool floatingTiming)
            {
                this.floatingTiming = floatingTiming;
                recorder = new ProfilerRecorder(handle, 1, ProfilerRecorderOptions.WrapAroundWhenCapacityReached);
            }

            /// <summary>Rejects an invalid handle before starting collection.</summary>
            internal void Start()
            {
                if (!recorder.Valid) throw new InvalidOperationException();
                recorder.Start();
            }
            /// <summary>Drains one fresh observation, restarts a stopped recorder, and rounds valid timings to nanoseconds.</summary>
            internal CounterValue Read()
            {
                // Drain only fresh samples. Reset() alone stops the recorder.
                // The sample struct exposes only a long, so read floating durations first.
                double ns = floatingTiming && recorder.Count != 0 ? recorder.LastValueAsDouble : double.NaN;
                latest.Clear();
                recorder.CopyTo(latest, true);
                if (!recorder.IsRunning) recorder.Start();
                if (latest.Count == 0) return CounterValue.Absent(Missing.NoSample);
                if (!floatingTiming) return new CounterValue(latest[0].Value);
                if (!(ns >= 0 && ns < 9223372036854775808d))
                    return CounterValue.Absent(Missing.Sentinel);
                return new CounterValue((long)Math.Round(ns, MidpointRounding.AwayFromZero));
            }
            /// <summary>Releases the underlying recorder if its handle remains valid.</summary>
            public void Dispose()
            {
                if (recorder.Valid) recorder.Dispose();
            }
        }
    }

    internal static class ProcessMemory
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryInfo
        {
            public uint Size, PageFaults;
            public UIntPtr PeakWorkingSet, WorkingSet, PeakPaged, Paged, PeakNonPaged, NonPaged,
                Pagefile, PeakPagefile, PrivateUsage;
        }

        /// <summary>Looks up a loaded Windows module without acquiring a reference.</summary>
        [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandle(string name);
        /// <summary>Checks an export by name without calling the returned address.</summary>
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
        /// <summary>Requests the process memory counters using the supplied structure size in bytes.</summary>
        [DllImport("psapi.dll")]
        private static extern bool GetProcessMemoryInfo(IntPtr process, ref MemoryInfo info, uint size);

        /// <summary>Leaves process metrics unverified unless the 64-bit Windows probe succeeds without a Wine export.</summary>
        internal static void Bind(CounterSet counters)
        {
            counters.Disable(Metric.PrivateBytes, Missing.UnverifiedPlatform);
            counters.Disable(Metric.WorkingSet, Missing.UnverifiedPlatform);
            try
            {
                if (Environment.OSVersion.Platform != PlatformID.Win32NT || IntPtr.Size != 8) return;
                var ntdll = GetModuleHandle("ntdll.dll");
                if (ntdll == IntPtr.Zero) return;
                if (GetProcAddress(ntdll, "wine_get_version") != IntPtr.Zero)
                {
                    counters.Catalog.Compatibility = CounterCatalog.Wine;
                    return;
                }
                counters.Catalog.Compatibility = "Windows x64 (no Wine export)";
                counters.Bind(Metric.PrivateBytes, () => Read(true));
                counters.Bind(Metric.WorkingSet, () => Read(false));
            }
            catch (Exception) { /* Unconfirmed platform. Do not publish Windows semantics. */ }
        }

        /// <summary>Reads private committed bytes or the resident working set and propagates probe failure.</summary>
        private static CounterValue Read(bool committed)
        {
            var info = new MemoryInfo { Size = (uint)Marshal.SizeOf<MemoryInfo>() };
            // The current-process pseudo-handle requires no cleanup.
            if (!GetProcessMemoryInfo(new IntPtr(-1), ref info, info.Size))
                throw new InvalidOperationException();
            return new CounterValue(checked((long)(committed ? info.PrivateUsage : info.WorkingSet).ToUInt64()));
        }
    }
}
