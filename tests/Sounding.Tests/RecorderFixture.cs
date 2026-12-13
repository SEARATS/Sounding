using Sounding;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;

internal static class RecorderFixture
{
    internal static void Run()
    {
        static void Check(bool pass, string message)
        {
            if (!pass) throw new InvalidDataException(message);
        }

        var draw = new ProfilerRecorderHandle("Draw Calls Count", ProfilerMarkerDataUnit.Count, ProfilerMarkerDataType.Int32);
        var heap = new ProfilerRecorderHandle("GC Used Memory", ProfilerMarkerDataUnit.Bytes, ProfilerMarkerDataType.UInt64);
        var cpu = new ProfilerRecorderHandle("CPU Main Thread Frame Time", ProfilerMarkerDataUnit.TimeNanoseconds, ProfilerMarkerDataType.Double);
        var gpu = new ProfilerRecorderHandle("GPU Frame Time", ProfilerMarkerDataUnit.TimeNanoseconds, ProfilerMarkerDataType.Float);
        var wrong = new ProfilerRecorderHandle("Triangles Count", ProfilerMarkerDataUnit.Bytes, ProfilerMarkerDataType.UInt64);
        var fractional = new ProfilerRecorderHandle("Batches Count", ProfilerMarkerDataUnit.Count, ProfilerMarkerDataType.Float);
        ProfilerRecorderHandle.Available = [draw, heap, cpu, gpu, wrong, fractional];
        using var session = new CaptureSession(new SessionClock());
        var sampling = new CaptureSampling(session);
        try
        {
            var set = RetailCounters.Attach(sampling);
            Check(set.Read(Metric.Triangles).Reason == Missing.WrongUnit &&
                set.Read(Metric.Batches).Reason == Missing.UnsupportedType, "Accepted invalid units or type.");
            draw.Publish(23);
            Check(set.Read(Metric.DrawCalls).Value == 23, "Missing first draw count.");
            draw.Publish(29);
            Check(set.Read(Metric.DrawCalls).Value == 29, "Renderer recorder stopped after the first sample.");
            Check(set.Read(Metric.MainThread).Reason == Missing.NoSample, "A supported timing must wait for its first sample.");
            long before = AllocationCheck.Begin();
            for (int i = 0; i < 10000; i++)
            {
                draw.Publish(i % 4);
                cpu.Publish(125.5);
                gpu.Publish(i);
                Check(set.Read(Metric.DrawCalls).Value == i % 4 && set.Read(Metric.MainThread).Value == 126,
                    "Recorder stopped or corrupted repeated measurements.");
                Check(set.Read(Metric.DrawCalls).Reason == Missing.NoSample &&
                    set.Read(Metric.MainThread).Reason == Missing.NoSample, "Reused an old sample.");
                var duration = set.Read(Metric.Gpu);
                Check(i == 0 ? duration.Reason == Missing.Sentinel : duration.Value == i, "GPU sentinel or duration lost.");
                if (i % 100 == 0)
                {
                    heap.Publish(i);
                    Check(set.Read(Metric.GcUsed).Value == i, "Memory recorder stopped after reading.");
                }
            }
            Check(GC.GetAllocatedBytesForCurrentThread() == before, "Recorder read allocated.");
            foreach (var value in new[] { -1d, double.NaN, double.PositiveInfinity, (double)long.MaxValue })
            {
                cpu.Publish(value);
                Check(set.Read(Metric.MainThread).Reason == Missing.Sentinel, "Converted invalid timing to a measurement.");
            }
            cpu.Publish(0);
            Check(set.Read(Metric.MainThread).Value == 0, "A valid CPU zero was lost.");
            heap.Broken = true;
            Check(set.Read(Metric.GcUsed).Reason == Missing.ReadFailed, "Recorder exception escaped.");
            draw.Publish(7);
            Check(set.Read(Metric.DrawCalls).Value == 7, "One failed recorder stopped another.");
        }
        finally
        {
            sampling.Release();
            ProfilerRecorderHandle.Available = [];
        }
        Check(!draw.Running && !heap.Running && !cpu.Running && !gpu.Running && draw.Disposed == 1,
            "Capture cleanup leaked a recorder.");
    }
}

namespace UnityEngine
{
    internal static class SystemInfo
    {
        public static string graphicsDeviceType => "fixture";
        public static string graphicsDeviceName => "fixture";
    }
    internal static class FrameTimingManager { public static bool IsFeatureEnabled() => false; }
}

namespace Unity.Profiling.LowLevel
{
    internal enum ProfilerMarkerDataType { Int32, UInt32, Int64, UInt64, Float, Double }
}

namespace Unity.Profiling.LowLevel.Unsafe
{
    internal record ProfilerRecorderDescription(string Name, ProfilerMarkerDataUnit UnitType, ProfilerMarkerDataType DataType);

    internal sealed class ProfilerRecorderHandle(string name, ProfilerMarkerDataUnit units, ProfilerMarkerDataType type)
    {
        internal static ProfilerRecorderHandle[] Available = [];
        internal readonly ProfilerRecorderDescription Description = new(name, units, type);
        internal bool Running, Fresh, Broken;
        internal int Disposed;
        internal double Value;
        internal void Publish(double value)
        {
            if (!Running) return;
            Fresh = true;
            Value = value;
        }
        public static void GetAvailable(List<ProfilerRecorderHandle> output) => output.AddRange(Available);
        public static ProfilerRecorderDescription GetDescription(ProfilerRecorderHandle handle) => handle.Description;
    }
}

namespace Unity.Profiling
{
    internal enum ProfilerMarkerDataUnit { TimeNanoseconds, Count, Bytes }
    internal enum ProfilerRecorderOptions { WrapAroundWhenCapacityReached }
    internal readonly record struct ProfilerRecorderSample(long Value);

    internal readonly struct ProfilerRecorder
    {
        private readonly ProfilerRecorderHandle handle;
        public ProfilerRecorder(ProfilerRecorderHandle handle, int capacity, ProfilerRecorderOptions options)
        {
            if (capacity != 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.handle = handle;
        }
        public bool Valid => handle.Disposed == 0;
        public bool IsRunning => handle.Running;
        public int Count => handle.Fresh ? 1 : 0;
        public long LastValue => (long)handle.Value;
        public double LastValueAsDouble => handle.Value;
        public void Start() => handle.Running = true;
        public void Reset() => handle.Running = handle.Fresh = false;
        public void CopyTo(List<ProfilerRecorderSample> output, bool reset)
        {
            if (handle.Broken) throw new InvalidOperationException();
            if (handle.Fresh) output.Add(new ProfilerRecorderSample(LastValue));
            if (!reset) return;
            handle.Fresh = false;
            // Exercise both a running drain and a drain requiring restart.
            if (handle.Description.UnitType == ProfilerMarkerDataUnit.Count) Reset();
        }
        public void Dispose() { handle.Disposed++; Reset(); }
    }
}
