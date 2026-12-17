// Sounding · Counter observations
//
// Purpose
//   Keep measured values distinct from missing or unverified observations.
// Responsibilities
//   Describe providers, expose binding failures, and read active counters on their sampling cadence.

using System;

namespace Sounding
{
    internal enum Missing { Unavailable, None, NotAdvertised, WrongUnit, UnsupportedType, NoSample, Sentinel, ReadFailed, UnverifiedPlatform }
    internal enum Metric
    {
        MainThread, RenderThread, Gpu, DrawCalls, Batches, Triangles,
        GcUsed, GcReserved, TotalUsed, TotalReserved, Graphics, Audio, Collections, PrivateBytes, WorkingSet
    }

    internal readonly struct CounterValue
    {
        // All measured quantities are nonnegative. Complement the value so every
        // valid reading occupies a negative slot, including zero and long.MaxValue.
        // Nonnegative slots hold missing reasons. A zeroed buffer starts unavailable.
        private readonly long encoded;
        /// <summary>Preserves nonnegative measurements and classifies negative readings as sentinels.</summary>
        internal CounterValue(long value) => encoded = value < 0 ? (long)Missing.Sentinel : ~value;
        /// <summary>Stores a missing reason in the same slot as a measurement.</summary>
        private CounterValue(Missing reason) => encoded = (long)reason;

        /// <summary>Creates an absent observation and rejects the reason reserved for valid measurements.</summary>
        internal static CounterValue Absent(Missing reason) => reason == Missing.None
            ? throw new ArgumentException("A missing sample requires a reason.", nameof(reason))
            : new CounterValue(reason);

        internal long? Value => encoded < 0 ? ~encoded : (long?)null;
        internal Missing Reason => encoded < 0 ? Missing.None : (Missing)encoded;
    }

    internal readonly struct FrameCounters
    {
        internal readonly CounterValue MainThread, RenderThread, DrawCalls, Batches, Triangles;
        /// <summary>Groups supplied CPU timings and rendering counts for a recorded frame.</summary>
        internal FrameCounters(CounterValue main, CounterValue render, CounterValue draws, CounterValue batches,
            CounterValue triangles)
        {
            MainThread = main;
            RenderThread = render;
            DrawCalls = draws;
            Batches = batches;
            Triangles = triangles;
        }

        /// <summary>Samples the five frame providers independently of GPU receipt timing.</summary>
        internal FrameCounters(CounterSet set)
        {
            MainThread = set.Read(Metric.MainThread);
            RenderThread = set.Read(Metric.RenderThread);
            DrawCalls = set.Read(Metric.DrawCalls);
            Batches = set.Read(Metric.Batches);
            Triangles = set.Read(Metric.Triangles);
        }
    }

    internal readonly struct GpuObservation
    {
        // Only the time Sounding received this value is known.
        internal readonly long ReceivedTicks;
        internal readonly CounterValue Duration;
        /// <summary>Associates GPU duration with the receiving tick without assigning it to a rendered frame.</summary>
        internal GpuObservation(long ticks, CounterValue duration)
        {
            ReceivedTicks = ticks;
            Duration = duration;
        }
    }

    internal readonly struct MemoryCounters
    {
        internal readonly CounterValue GcUsed, GcReserved, TotalUsed, TotalReserved, Graphics, Audio,
            Collections, PrivateBytes, WorkingSet;

        /// <summary>Retains managed usage alone and leaves other sources unavailable.</summary>
        internal MemoryCounters(CounterValue managed) : this() => GcUsed = managed;
        /// <summary>Groups memory readings in bytes with the collection count at one observation.</summary>
        internal MemoryCounters(CounterValue used, CounterValue reserved, CounterValue totalUsed, CounterValue totalReserved,
            CounterValue graphics, CounterValue audio, CounterValue collections, CounterValue privateBytes, CounterValue workingSet)
        {
            GcUsed = used;
            GcReserved = reserved;
            TotalUsed = totalUsed;
            TotalReserved = totalReserved;
            Graphics = graphics;
            Audio = audio;
            Collections = collections;
            PrivateBytes = privateBytes;
            WorkingSet = workingSet;
        }

        /// <summary>Reads the slower memory and collection providers together when a sample is due.</summary>
        internal MemoryCounters(CounterSet set)
        {
            GcUsed = set.Read(Metric.GcUsed);
            GcReserved = set.Read(Metric.GcReserved);
            TotalUsed = set.Read(Metric.TotalUsed);
            TotalReserved = set.Read(Metric.TotalReserved);
            Graphics = set.Read(Metric.Graphics);
            Audio = set.Read(Metric.Audio);
            Collections = set.Read(Metric.Collections);
            PrivateBytes = set.Read(Metric.PrivateBytes);
            WorkingSet = set.Read(Metric.WorkingSet);
        }
    }

    internal sealed class CounterInfo
    {
        /// <summary>Records source, unit, and advertised frame or one-second cadence.</summary>
        internal CounterInfo(string source, string name, string unit, bool perFrame)
        {
            Source = source;
            Name = name;
            Unit = unit;
            Cadence = perFrame ? "frame" : "1 Hz";
        }
        internal string Source { get; }
        internal string Name { get; }
        internal string Unit { get; }
        internal string Cadence { get; }
    }

    // Plain metadata can outlive all native handles and delegates.
    internal sealed class CounterCatalog
    {
        /// <summary>Describes a Unity counter, defaulting to a once-per-second byte reading.</summary>
        private static CounterInfo Unity(string name, string unit = "bytes", bool perFrame = false) =>
            new CounterInfo("Unity ProfilerRecorder", name, unit, perFrame);

        private static readonly CounterInfo[] Definitions =
        {
            Unity("CPU Main Thread Frame Time", "ns", true), Unity("CPU Render Thread Frame Time", "ns", true),
            Unity("GPU Frame Time", "ns", true), Unity("Draw Calls Count", "count", true),
            Unity("Batches Count", "count", true), Unity("Triangles Count", "count", true),
            Unity("GC Used Memory"), Unity("GC Reserved Memory"), Unity("Total Used Memory"),
            Unity("Total Reserved Memory"), Unity("Gfx Used Memory"), Unity("Audio Used Memory"),
            new CounterInfo("System.GC", "CollectionCount(0)", "count", false),
            new CounterInfo("Windows GetProcessMemoryInfo", "PrivateUsage", "bytes", false),
            new CounterInfo("Windows GetProcessMemoryInfo", "WorkingSetSize", "bytes", false)
        };
        /// <summary>Looks up provider metadata in metric declaration order.</summary>
        internal static CounterInfo Describe(Metric metric) => Definitions[(int)metric];
        internal string? KeelVersion { get; set; }
        internal string? BepInExVersion { get; set; }
        internal string? GameVersion { get; set; }
        internal int? Width, Height, FrameCap, VSync;
        internal string[]? PluginIds;
        internal string? UnityVersion { get; set; }
        internal string? GraphicsApi { get; set; }
        internal const string Wine = "Wine detected (ntdll)";
        internal string? Compatibility { get; set; }
        internal string? GpuTimingIssue { get; private set; }

        // Wine with Mesa D3D12 reports "D3D12 (<device>)" to this D3D11 player. Its
        // timestamp precision can be too coarse to measure a frame. Preserve raw observations.
        /// <summary>Flags the known coarse GPU clock configuration without discarding raw observations.</summary>
        internal void CheckGpuClock(string? deviceName)
        {
            GpuTimingIssue = Compatibility == Wine && GraphicsApi == "Direct3D11" &&
                deviceName?.StartsWith("D3D12 (", StringComparison.OrdinalIgnoreCase) == true
                ? "unverified_wine_d3d12_clock" : null;
        }
        internal bool? FrameTimingEnabled { get; set; }
    }

    internal sealed class CounterSet
    {
        private readonly Func<CounterValue>?[] readers = new Func<CounterValue>?[(int)Metric.WorkingSet + 1];
        private readonly Missing[] failures = new Missing[(int)Metric.WorkingSet + 1];
        internal CounterCatalog Catalog { get; } = new CounterCatalog();
        /// <summary>Installs the reader for a single metric.</summary>
        internal void Bind(Metric metric, Func<CounterValue> read) => readers[(int)metric] = read;

        /// <summary>Stops future provider calls for this metric and retains the reason.</summary>
        internal void Disable(Metric metric, Missing reason)
        {
            readers[(int)metric] = null;
            failures[(int)metric] = reason;
        }

        /// <summary>Returns the binding result before the first sample without invoking the provider.</summary>
        internal CounterValue Initial(Metric metric) =>
            CounterValue.Absent(readers[(int)metric] == null ? failures[(int)metric] : Missing.NoSample);

        /// <summary>Filters GPU zeroes and disables only the failing metric when a reader throws.</summary>
        internal CounterValue Read(Metric metric)
        {
            var read = readers[(int)metric];
            if (read == null) return CounterValue.Absent(failures[(int)metric]);
            try
            {
                var sample = read();
                if (metric == Metric.Gpu && sample.Value == 0)
                    return CounterValue.Absent(Missing.Sentinel);
                return sample;
            }
            catch (Exception)
            {
                Disable(metric, Missing.ReadFailed);
                return CounterValue.Absent(Missing.ReadFailed);
            }
        }
    }
}
