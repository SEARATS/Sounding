// Sounding · Detail limits and retirement fixture
//
// Purpose
//   Detect stale writes, false ancestry, or invented timing after detail is lost.
// Responsibilities
//   Fill the real pool, force collisions, and control both sides of the finalizer's write boundary.

using System.Runtime.CompilerServices;
using HarmonyLib;
using Sounding;
using static WriterFixture;

internal static class DetailFixture
{
    private static readonly System.Reflection.MethodInfo Target = ((Action)Body).Method;

    /// <summary>Provides a unique method key for the simulated Harmony dispatcher.</summary>
    private static void Body() { }

    /// <summary>Dispatches the production callbacks around a body, preserving the thrown object.</summary>
    private static void Invoke(Action? body = null)
    {
        var hook = Harmony.Wrappers[Target];
        hook.Enter(out var state);
        try { body?.Invoke(); }
        catch (Exception error)
        {
            hook.Exit(ref state, error);
            throw;
        }
        finally { hook.Exit(ref state, null); }
    }

    /// <summary>Exercises fresh captures so each limit and the recovery from it are independently visible.</summary>
    internal static void Run()
    {
        Saturate();
        StackAndThreads();
        ConcurrentWrap();
        LateExits();
        PublicationRace();
        Check(Harmony.Wrappers.Count == 0, "Leaked detail hooks.");
    }

    /// <summary>Fills a single lane, replaces a parent, hits a pinned slot, and resumes with a valid root.</summary>
    private static void Saturate()
    {
        const int capacity = 262144;
        Check(InvocationTrace.Capacity == capacity && Unsafe.SizeOf<InvocationTrace.Entry>() == 64,
            "Detail storage changed.");
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch));
        var run = session.StartProbed([Target], ProbeFixture.Empty);
        var trace = run.Trace;
        var hook = Harmony.Wrappers[Target];
        Invoke(() => Invoke());
        var oldParent = trace.Read().First();
        hook.Enter(out var pinned);
        long before = AllocationCheck.Begin();
        for (int i = 3; i < capacity; i++)
        {
            hook.Enter(out var child);
            now++;
            hook.Exit(ref child, null);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(trace.Used == capacity && !trace.Incomplete && allocated == 0, "Capacity or hot allocation.");
        Invoke();
        var first = trace.Read().Take(2).ToArray();
        var mixed = InvocationTiming.Reduce(first, (0, now + 1));
        Check(trace.Overwritten == 1 && first[0].Id.Sequence == capacity + 1 &&
            first[0].Id != oldParent.Id && first[1].ParentSequence == oldParent.Id.Sequence &&
            mixed.Single(r => r.Call.Id.Sequence == 2).MissingParent, "Stale parent rebound to recycled slot.");

        Invoke();
        // Ticket capacity + 3 would replace the still-running third entry.
        Invoke(() => Invoke());
        Invoke();
        hook.Exit(ref pinned, null);
        Invoke(() => now++);
        Check(session.Stop() && trace.Sealed && trace.Used == capacity && trace.Overwritten == 4 &&
            trace.PoolDrops == 1 && trace.Suppressed == 1 && trace.ThreadDrops == 0 && trace.DepthDrops == 0 &&
            trace.Mismatches == 0 && trace.Truncated == 0 && run.Installed[Target].Calls == capacity + 6,
            "Saturation accounting.");

        long scratch = AllocationCheck.Begin();
        var rows = InvocationTiming.Reduce(trace.Read(), (0, now + 1));
        long bytes = GC.GetAllocatedBytesForCurrentThread() - scratch;
        Check(rows.Length == capacity && rows.All(r => r.WholeCall && r.Inclusive.HasValue && !r.MissingParent) &&
            rows.Count(r => r.Self.HasValue) == capacity - 1 && rows[0].Call.Id.Sequence == 3 &&
            rows[0].Self == null && rows[^1].Parent == null && rows[^1].Self == 1,
            "Lost subtree silently became self, or failed to resume.");
        Console.WriteLine($"PASS {capacity} x 64 bytes, {allocated} bytes filling, 4 overwrites, 1 pinned drop, " +
            $"1 suppressed descendant, stale parent unavailable, {capacity} inclusive and {capacity - 1} self samples");
        Console.WriteLine($"PASS {bytes} managed bytes reading and reducing full pool, " +
            $"{32 * 64 * Unsafe.SizeOf<InvocationTrace.Frame>()} bytes of stack elements outside pool");
    }

    /// <summary>Fills every measured level, unwinds through a loss, and exhausts distinct thread identities.</summary>
    private static void StackAndThreads()
    {
        using var session = new CaptureSession(new SessionClock());
        var run = session.StartProbed([Target], ProbeFixture.Empty);
        var trace = run.Trace;
        var hook = Harmony.Wrappers[Target];
        var stack = new ProbeCall[66];
        for (int i = 0; i < stack.Length; i++) hook.Enter(out stack[i]);
        for (int i = stack.Length - 1; i >= 0; i--) hook.Exit(ref stack[i], null);
        using var ready = new CountdownEvent(32);
        using var release = new ManualResetEventSlim();
        var workers = Enumerable.Range(0, 32).Select(_ => Worker(() => Invoke(() =>
        {
            ready.Signal();
            Wait(release);
        }))).ToArray();
        try { Check(ready.Wait(TimeSpan.FromSeconds(15)), "Worker admission."); }
        finally { release.Set(); }
        Task.WaitAll(workers);
        Invoke();
        Check(session.Stop(), "Stop after overflow.");
        var rows = InvocationTiming.Reduce(trace.Read(), (0, long.MaxValue));
        Check(rows.Length == 96 && rows.Select(r => r.Call.Id.Lane).Distinct().Count() == 32 &&
            rows.Single(r => r.Call.Id.Sequence == 64).Self == null && rows.Count(r => r.Self == null) == 1 &&
            rows[^1].Call.Id.Sequence == 65 && rows[^1].Parent == null && trace.DepthDrops == 1 &&
            trace.ThreadDrops == 1 && trace.Suppressed == 1 && trace.PoolDrops == 0 && trace.Mismatches == 0 &&
            trace.Truncated == 0 && run.Installed[Target].Calls == 99, "Depth or worker accounting.");
        Console.WriteLine("PASS 64 levels, 32 lanes, 1 depth drop, 1 suppressed descendant, 1 thread drop, " +
            "96 retained, 95 valid self, and independent next root");
    }

    /// <summary>Reads during two laps by eight concurrent writers and accounts for every reservation.</summary>
    private static void ConcurrentWrap()
    {
        const int workers = 8, children = 65536;
        using var session = new CaptureSession(new SessionClock());
        var run = session.StartProbed([Target], ProbeFixture.Empty);
        var trace = run.Trace;
        var hook = Harmony.Wrappers[Target];
        using var start = new Barrier(workers + 1);
        using var finish = new Barrier(workers);
        var tasks = Enumerable.Range(0, workers).Select(_ => Worker(() =>
        {
            hook.Enter(out var root);
            Check(start.SignalAndWait(TimeSpan.FromSeconds(15)), "Concurrent start.");
            for (int i = 0; i < children; i++)
            {
                hook.Enter(out var child);
                hook.Exit(ref child, null);
            }
            Check(finish.SignalAndWait(TimeSpan.FromSeconds(15)), "Concurrent finish.");
            hook.Exit(ref root, null);
        })).ToArray();
        Check(start.SignalAndWait(TimeSpan.FromSeconds(15)), "Missing workers.");
        var complete = Task.WhenAll(tasks);
        do
        {
            foreach (var call in trace.Read())
                Check(call.Id.Lane < workers && call.Id.Sequence > 0 && call.ParentSequence ==
                    (call.Id.Sequence == 1 ? 0 : 1) && !(call.End < call.Start), "Torn live record.");
        } while (!complete.IsCompleted);
        complete.GetAwaiter().GetResult();
        Check(session.Stop(), "Concurrent stop.");
        long total = workers * (children + 1L);
        var records = trace.Read().ToArray();
        Check(run.Installed[Target].Calls == total && records.Length == InvocationTrace.Capacity &&
            records.Select(c => c.Id).Distinct().Count() == records.Length && records.All(c => c.End >= c.Start) &&
            records.Count(c => c.ParentSequence == 0 && c.Children == children) == workers &&
            trace.PoolDrops >= workers * 2 && records.Length + trace.Overwritten + trace.PoolDrops == total &&
            trace.Truncated == 0 && trace.Mismatches == 0, "Concurrent loss accounting.");
        Console.WriteLine($"PASS {total} calls on eight lanes, {records.Length} retained, {trace.Overwritten} " +
            $"overwrites, {trace.PoolDrops} pool drops, and no torn live observations");
    }

    /// <summary>Runs one simulated wrapper on a dedicated thread so its lane cannot move.</summary>
    private static Task Worker(Action body) =>
        Task.Factory.StartNew(body, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>Fails a stalled rendezvous without leaving a fixture waiting indefinitely.</summary>
    private static void Wait(ManualResetEventSlim signal) =>
        Check(signal.Wait(TimeSpan.FromSeconds(30)), "Detail worker timed out.");

    /// <summary>Serializes the real final tables again so published-file reuse cannot mask a changed capture.</summary>
    private static byte[] Export(FrozenCapture capture)
    {
        using var output = new MemoryStream();
        FinalFormat.Write(capture, CaptureManifest.Create(capture, Label, null), (_, write) =>
        {
            using var part = new MemoryStream();
            write(part);
            output.Write(BitConverter.GetBytes(part.Length));
            part.WriteTo(output);
        });
        return output.ToArray();
    }

    /// <summary>Returns from the inner call while frozen and throws from the outer one during slot reuse.</summary>
    private static void LateExits()
    {
        using var entered = new ManualResetEventSlim();
        using var inner = new ManualResetEventSlim();
        using var returned = new ManualResetEventSlim();
        using var outer = new ManualResetEventSlim();
        long now = 10;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch));
        var run = session.StartProbed([Target], ProbeFixture.Empty);
        var original = new ApplicationException("Late worker.");
        var worker = Worker(() =>
        {
            var caught = Throws<ApplicationException>(() => Invoke(() =>
            {
                Invoke(() => { entered.Set(); Wait(inner); });
                returned.Set();
                Wait(outer);
                throw original;
            }));
            Check(ReferenceEquals(original, caught), "Changed worker exception.");
        });
        string root = Scratch();
        try
        {
            Wait(entered);
            now = 20;
            Check(session.Stop() && session.State == CaptureState.Frozen, "Drain did not terminate.");
            var frozen = session.Frozen!;
            var trace = frozen.Invocations!;
            var before = trace.Read().ToArray();
            Check(trace == run.Trace && trace.Sealed && trace.Truncated == 2 && before.Length == 2 &&
                before.All(c => c.Truncated && c.End == null) && before[1].ParentSequence == 1 &&
                InvocationTiming.Reduce(before, (10, 20)).All(r => r.Entered && !r.WholeCall && r.Self == null),
                "Truncated calls became complete.");
            var path = Save(session, root, selection: null);
            var bytes = Export(frozen);
            inner.Set();
            Wait(returned);
            Check(trace.Read().SequenceEqual(before) && bytes.SequenceEqual(Export(frozen)) &&
                CaptureReader.Open(path).Manifest.Calibration.Equals(run.Calibration) &&
                run.Installed[Target].Calls == 0 && session.Finish(frozen.LastSegment.CaptureId),
                "Frozen records, export, or counts changed.");

            var next = session.StartProbed([Target], ProbeFixture.Empty);
            now = 30;
            Invoke(() =>
            {
                var live = next.Trace.Read().Single();
                Check(live.Id.Lane == before[0].Id.Lane && live.Id.Sequence == 1 &&
                    live.Id.Generation == before[0].Id.Generation + 1 && live.Id.Capture != before[0].Id.Capture,
                    "Did not reuse lane and sequence.");
                outer.Set();
                worker.GetAwaiter().GetResult();
                Check(next.Trace.Read().Single().Equals(live) && next.Installed[Target].Calls == 0 &&
                    !next.Trace.Incomplete, "Late worker touched the live slot.");
                now = 32;
                Invoke(() => now = 35);
                now = 38;
            });
            var rows = InvocationTiming.Reduce(next.Trace.Read(), (30, 38));
            Check(session.Stop() && rows.Length == 2 && rows[0].Self == 5 && rows[0].Inclusive == 8 &&
                rows[1].Parent == rows[0] && rows[1].Self == 3 && !next.Trace.Incomplete &&
                next.Installed[Target] is { Calls: 2, Ticks: 11, Exceptions: 0 } &&
                run.Installed[Target] is { Calls: 0, Exceptions: 0, Ticks: 0, NearFloor: 0 } &&
                trace.Read().SequenceEqual(before) && bytes.SequenceEqual(Export(frozen)), "Late write after Finish.");
            Console.WriteLine($"PASS two truncated, identical {bytes.Length} serialized bytes, Finish, reused lane, " +
                "original exception, 2 new calls, 11 ticks, 5+3 self, and no new losses");
        }
        finally
        {
            inner.Set();
            outer.Set();
            worker.GetAwaiter().GetResult();
            Directory.Delete(root, true);
        }
    }

    /// <summary>Pauses an old finalizer inside the clock and separately holds a write across the close barrier.</summary>
    private static void PublicationRace()
    {
        using var reading = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        int paused = -1;
        long Read()
        {
            if (Environment.CurrentManagedThreadId == paused)
            {
                reading.Set();
                Wait(resume);
            }
            return 100;
        }
        using var session = new CaptureSession(new SessionClock(Read, 1000, DateTimeOffset.UnixEpoch));
        var old = session.StartProbed([Target], ProbeFixture.Empty);
        var worker = Worker(() => Invoke(() => paused = Environment.CurrentManagedThreadId));
        try
        {
            Wait(reading);
            Check(session.Stop() && old.Trace.Truncated == 1, "Blocked clock held up freeze.");
            var record = old.Trace.Read().Single();
            Check(session.Discard(record.Id.Capture), "Discard.");
            var next = session.StartProbed([Target], ProbeFixture.Empty);
            Invoke(() =>
            {
                resume.Set();
                worker.GetAwaiter().GetResult();
            });
            Check(old.Trace.Read().Single().Equals(record) && old.Installed[Target] is { Calls: 0, NearFloor: 0 } &&
                next.Installed[Target].Calls == 1 && !next.Trace.Incomplete, "Validated before seal, wrote after it.");

            Check(next.Trace.TryBeginWrite(), "Writer acquisition.");
            try
            {
                Check(session.Stop() && session.State == CaptureState.Closing && session.Frozen == null &&
                    !next.Trace.TryBeginWrite(), "Published across an outstanding writer.");
            }
            finally { next.Trace.EndWrite(); }
            session.PollTail();
            Check(session.State == CaptureState.Frozen && next.Trace.Sealed && next.Trace.Truncated == 0 &&
                next.Trace.Read().Single().End == 100, "Deferred seal failed.");
            Console.WriteLine("PASS preempted finalizer rejected after re-arm, outstanding writer deferred " +
                "Frozen, and the next update published once");
        }
        finally { resume.Set(); worker.GetAwaiter().GetResult(); }
    }
}
