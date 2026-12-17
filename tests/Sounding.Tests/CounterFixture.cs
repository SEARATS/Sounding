// Sounding · Counter and inspection fixture
//
// Purpose
//   Check provider evidence through sampling, observation, and cutoff.
// Responsibilities
//   Preserve zero values and failure reasons, count reads, and measure warmed allocations.
// Design references
//   Sections 30 and 146 of the development specification.

using System.Text.Json;
using Sounding;

internal static class CounterFixture
{
    /// <summary>Counts samples, disabled sources, failed reads, and observer work on one capture.</summary>
    internal static void Run()
    {
        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }
        Require(System.Runtime.CompilerServices.Unsafe.SizeOf<CounterValue>() == sizeof(long),
            "A counter value should occupy a single 64-bit slot.");
        foreach (long reading in new[] { 0L, 1L, long.MaxValue })
        {
            var sample = new CounterValue(reading);
            Require(sample.Value == reading && sample.Reason == Missing.None, "Lost a valid reading.");
        }
        foreach (var reason in Enum.GetValues<Missing>())
        {
            if (reason == Missing.None) continue;
            var missing = CounterValue.Absent(reason);
            Require(missing.Value == null && missing.Reason == reason, "Lost a missing-data reason.");
        }
        Require(default(CounterValue).Reason == Missing.Unavailable &&
            new CounterValue(long.MinValue).Reason == Missing.Sentinel, "Invalid default or negative sentinel.");

        RecorderFixture.Run();
        long now = 0;
        int draws = 0, batches = 0, privateReads = 0, memory = 0, graphics = 0, starts = 0;
        var set = new CounterSet();
        set.Bind(Metric.DrawCalls, () => ++draws > 1 ? throw new IOException() : new CounterValue(3));
        set.Bind(Metric.Batches, () => { batches++; return new CounterValue(0L); });
        set.Bind(Metric.Gpu, () => new CounterValue(now <= 20 ? 0L : 1500000L));
        set.Bind(Metric.GcUsed, () => new CounterValue(++memory));
        set.Bind(Metric.Graphics, () => ++graphics > 1 ? throw new InvalidOperationException() : new CounterValue(123));
        set.Bind(Metric.PrivateBytes, () => ++privateReads > 1 ? throw new IOException() : new CounterValue(456));
        set.Disable(Metric.WorkingSet, Missing.UnverifiedPlatform);
        set.Disable(Metric.MainThread, Missing.WrongUnit);
        CaptureSampling? source = null;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch), s =>
        {
            starts++;
            source = s;
            s.Counters = set;
        });
        session.StartCapture();
        var initial = new ControlSnapshot(session, 1);
        Require(initial.MeasurementWarning && set.Initial(Metric.MainThread).Reason == Missing.WrongUnit &&
            set.Initial(Metric.Batches).Reason == Missing.NoSample && draws + batches + privateReads + memory + graphics == 0,
            "Initial coverage lost a binding failure or polled a counter.");
        void Pulse()
        {
            now += 10;
            source!.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        }

        // Keep Enum.GetValues setup out of the method the JIT recompiles during this loop.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        long MeasurePulseAllocations()
        {
            long before = AllocationCheck.Begin();
            for (int i = 0; i < 10000; i++) Pulse();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        for (int i = 0; i < 204; i++) Pulse();
        var history = session.History!;
        Require(history.Frames[0].Counters.DrawCalls.Value == 3 &&
            history.Frames[1].Counters.DrawCalls.Reason == Missing.ReadFailed &&
            history.Frames[2].Counters.Batches.Value == 0 && history.Frames[2].Counters.MainThread.Reason == Missing.WrongUnit &&
            history.Gpu[0].Duration.Reason == Missing.Sentinel && history.Gpu[1].Duration.Value == 1500000 &&
            history.Gpu[1].ReceivedTicks == 30, "Invalid frame, zero, GPU, or unit accounting.");
        Require(history.Memory.Count == 3 && history.Memory[0].Counters.PrivateBytes.Value == 456 &&
            history.Memory[1].Counters.PrivateBytes.Reason == Missing.ReadFailed &&
            history.Memory[1].Counters.WorkingSet.Reason == Missing.UnverifiedPlatform &&
            history.Memory[1].Counters.Graphics.Reason == Missing.ReadFailed && history.Memory[2].ManagedUsedBytes == 3,
            "1 Hz counter errors suppressed healthy data or appeared as zero.");
        var readings = (draws, batches, privateReads, memory, graphics);
        var id = session.CaptureId;
        for (int i = 0; i < 10; i++)
        {
            var observation = new ControlSnapshot(session, 1);
            using var doc = JsonDocument.Parse(observation.Encode(new ControlSettings(true, []), "0.9.0", "game", "engine"));
            var providers = doc.RootElement.GetProperty("capabilities").GetProperty("providers");
            Require(providers[(int)Metric.Batches].GetProperty("state").GetString() == "available" &&
                providers[(int)Metric.DrawCalls].GetProperty("reason").GetString() == "ReadFailed" &&
                providers[(int)Metric.WorkingSet].GetProperty("state").GetString() == "unverified",
                "Snapshot lost zero, failed, or unverified readings.");
        }
        Require(readings == (draws, batches, privateReads, memory, graphics) && session.CaptureId == id && starts == 1,
            "Inspection changed sampling or capture identity.");
        Console.WriteLine("  Ten inspections preserved one capture, valid zero, and failed counters with zero extra reads.");
        long bytes = MeasurePulseAllocations();
        session.Stop();
        for (int i = 0; i < 10000; i++) Pulse();
        Require(bytes == 0, $"Counter sampling allocated {bytes} bytes over 10000 warmed pulses.");
        Require(draws == 2 && privateReads == 2 && graphics == 2 && memory == 103 &&
            session.Frozen!.Frames[4095].Number == 10203 && session.Frozen.Gpu.Count == 4096 &&
            session.Frozen.Catalog == set.Catalog && CounterCatalog.Describe(Metric.Gpu).Unit == "ns",
            "Sampling continued after cutoff, retried failed reads, or lost data.");
        Console.WriteLine("PASS counters: 10203 frames, 103 memory samples, independent failures, preserved zeros, separate GPU history, and zero warmed allocations");
    }
}
