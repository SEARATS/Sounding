// Sounding · Capture ownership tests
//
// Purpose
//   Detect writes after cutoff and lost or leaked buffers during teardown.
// Responsibilities
//   Drive both tail paths, simulate failed detachments, and track reachability through export and unload.

using Sounding;
using System.Runtime.CompilerServices;

internal static class CaptureLifecycleFixture
{
    /// <summary>Checks sampling cost, cutoff, retry, and object lifetime across successful and failed cleanup.</summary>
    internal static void Run()
    {
        ManualTailAndWriter();
        HitchStopAndCancel();
        BetweenFrameFreeze();
        CountSamplingWork();
        PartialArmAndCleanup();
        foreach (DetachFailure scenario in Enum.GetValues<DetachFailure>())
            RetentionDuringFailedDetach(scenario);
        var unloaded = UnloadWithExternalCallback(out var stale);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        Check(!unloaded.IsAlive, "An externally retained callback rooted the unloaded controller.");
        GC.KeepAlive(stale);
        using var writer = KeepWriterAfterUnload(out var clockSource);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        var timebase = writer.Data.Timebase;
        Check(!clockSource.IsAlive && timebase.OriginTicks == 28 && timebase.Frequency == 1000 &&
            timebase.UtcAnchor == DateTimeOffset.UnixEpoch && timebase.ToMicroseconds(31) == 3000,
            "The frozen writer lost its timebase or retained the live clock source.");
        UnloadWhileWriting();
        Console.WriteLine("PASS capture lifecycle: 105 frames and 3 memory reads through the manual tail, " +
            "zero additional samples across 10000 frozen ticks, zero managed bytes over 10000 armed ticks, " +
            "export retry on the same generation, and correct ownership across seven failed-detachment paths");
    }

    /// <summary>Includes the final eligible frame, then checks frozen inactivity and exclusive, retryable export.</summary>
    private static void ManualTailAndWriter()
    {
        using var rig = new Rig();
        var session = rig.Session;
        session.StartCapture();
        var live = session.History!;
        var id = session.CurrentSegment!.CaptureId;
        var first = rig.Callback!;
        for (int i = 0; i < 5; i++) rig.Frame(20);
        Check(session.Freeze() && !session.Freeze() && session.State == CaptureState.Tail, "Manual freeze did not start one tail.");
        Check(!session.Finish(id) && !session.Discard(id) && session.BeginExport(id) == null, "Recording accepted a frozen-only command.");
        for (int i = 0; i < 99; i++) rig.Frame(20);
        Check(session.State == CaptureState.Tail && live.Frames.Count == 104 && rig.Active == 1, "Tail stopped early.");
        rig.Frame(20);
        var review = session.Frozen!;
        Check(session.State == CaptureState.Frozen && rig.Active == 0 && review.CutoffTicks == 2100 &&
            review.Trigger == CaptureTrigger.Manual && review.Completion == CaptureCompletion.TailElapsed &&
            review.TriggerTicks == 100 && review.Frames.Count == 105 && review.Frames[104].EndTicks == 2100 &&
            review.Memory.Count == 3 && rig.MemoryReads == 3, "Exact cutoff, last samples, or cleanup failed.");
        int clockReads = rig.ClockReads;
        for (int i = 0; i < 10_000; i++) rig.Frame(20);
        first.SampleFrame(0, 20, rig.ReadMemory);
        live.RecordFrame(0, 20);
        live.RecordMemory(0, 500);
        Check(rig.ClockReads == clockReads && rig.Deliveries == 105 && rig.MemoryReads == 3 &&
            !live.MemorySampleDue(rig.Now) && review.Frames.Count == 105 && review.Memory.Count == 3,
            "Frozen session polled the clock, called a provider, or allowed a delayed write.");

        review = null; // The view closes and drops only its own reference.
        var reopened = session.Frozen!;
        Check(reopened.LastSegment.CaptureId == id && reopened.Frames.Count == 105, "Closing review released the recording.");
        Expect<InvalidOperationException>(session.StartCapture);
        Check(!session.Cancel() && !session.Stop() && session.BeginExport(Guid.NewGuid()) == null, "Frozen state accepted an unrelated command.");
        Check(rig.Startup.Advance(StartupGate.Ready, true) == ArmResult.CaptureRetained, "Shortcut released the frozen capture.");
        CaptureExport failed = session.BeginExport(id)!;
        try
        {
            using (failed)
            {
                Check(session.State == CaptureState.Writing && failed.Data == reopened && session.Frozen == reopened &&
                    !session.Finish(id) && !session.Discard(id) && session.BeginExport(id) == null,
                    "A writer lost its capture or allowed a competing operation.");
                throw new IOException("Synthetic export failure");
            }
        }
        catch (IOException) { }
        Check(session.State == CaptureState.Frozen && session.Frozen == reopened, "Failed export released the capture.");
        var retry = session.BeginExport(id)!;
        failed.Dispose();
        Check(session.State == CaptureState.Writing && retry.Data == reopened, "A late writer return released a retry.");
        Task.Run(retry.Dispose).GetAwaiter().GetResult();
        Check(session.State == CaptureState.Frozen && !session.Finish(Guid.NewGuid()) && !session.Finish(id) && session.Discard(id) &&
            !session.Finish(id) && session.Frozen == null && session.State == CaptureState.Idle, "Finish did not release only the named capture.");

        session.StartCapture();
        first.SampleFrame(0, 20, rig.ReadMemory);
        rig.Frame(20);
        Check(rig.Subscriptions == 2 && rig.Active == 1 && rig.MemoryReads == 4 && session.History!.Frames.Count == 1 &&
            session.CurrentSegment!.Generation == reopened.LastSegment.Generation + 1 && reopened.Frames.Count == 105,
            "A stale callback touched the new generation, or re-arm registered twice.");
        session.Stop();
        Check(!session.Discard(id) && session.Discard(session.Frozen!.LastSegment.CaptureId), "Discard accepted a stale capture ID.");
    }

    /// <summary>Exercises automatic triggering, explicit Stop, and cancellation against the active generation.</summary>
    private static void HitchStopAndCancel()
    {
        using var rig = new Rig();
        var session = rig.Session;
        session.StartCapture();
        rig.Frame(50);
        Check(session.State == CaptureState.Tail && !session.Freeze(), "A hitch did not enter Tail.");
        rig.Frame(1000);
        rig.Frame(1001); // The next heartbeat straddles the deadline.
        var frozen = session.Frozen!;
        Check(frozen.Trigger == CaptureTrigger.Hitch && frozen.Completion == CaptureCompletion.TailElapsed &&
            frozen.CutoffTicks == 2050 && frozen.Frames.Count == 2 && frozen.Memory.Count == 2 && rig.MemoryReads == 2 &&
            rig.Active == 0, "A late heartbeat sampled past the hitch deadline or moved it.");
        session.Discard(frozen.LastSegment.CaptureId);
        foreach (bool inTail in new[] { false, true })
        {
            session.StartCapture();
            rig.Frame(20);
            if (inTail) session.Freeze();
            rig.Now += 7;
            Check(session.Stop() && !session.Stop() && session.Frozen!.CutoffTicks == rig.Now &&
                session.Frozen.Completion == CaptureCompletion.Stopped && session.Frozen.Frames.Count == 1 &&
                rig.Active == 0, "Stop did not set an immediate cutoff.");
            int reads = rig.MemoryReads;
            rig.Frame(3000);
            Check(rig.MemoryReads == reads && session.Discard(session.Frozen!.LastSegment.CaptureId), "Stop kept sampling.");
            session.StartCapture();
            if (inTail) session.Freeze();
            var stale = rig.Callback!;
            Check(session.Cancel() && !session.Cancel() && session.State == CaptureState.Idle && session.Frozen == null &&
                session.History == null && rig.Active == 0, "Cancel kept a recording or subscription.");
            stale.SampleFrame(0, 5000, rig.ReadMemory);
            rig.Frame(3000);
            Check(rig.MemoryReads == reads, "A canceled generation called a provider.");
        }
        session.StartCapture();
        session.Freeze();
        long trigger = rig.Now;
        rig.Now += 3000;
        Check(!session.Cancel(), "Cancel discarded a capture whose cutoff elapsed before the next heartbeat.");
        Check(session.Frozen!.CutoffTicks == trigger + 2000 && session.Frozen.ShortPrehistory && rig.Active == 0,
            "A silent source prevented cutoff or fabricated history.");
        session.Discard(session.Frozen.LastSegment.CaptureId);
        session.StartCapture();
        session.Freeze();
        rig.Now += 3000;
        session.PollTail();
        Check(session.State == CaptureState.Frozen && session.Frozen!.Frames.Count == 0 && rig.Active == 0,
            "Session polling did not complete a tail after the source stopped delivering events.");
    }

    /// <summary>Checks a manual trigger between sample edges against the clock cutoff.</summary>
    private static void BetweenFrameFreeze()
    {
        using var rig = new Rig();
        rig.Session.StartCapture();
        for (int i = 0; i < 500; i++) rig.Frame(20);
        long last = rig.Now;
        rig.Now += 5;
        rig.Session.Freeze();
        Check(rig.Session.History!.ShortPrehistory, "Manual freeze counted an unobserved part of a frame.");
        rig.Now += 15;
        rig.Callback!.SampleFrame(last, rig.Now, rig.ReadMemory);
        Check(!rig.Session.History.ShortPrehistory, "The completed frame crossing the manual trigger did not complete prehistory.");
    }

    /// <summary>Counts allocations and provider work on the warmed sampling path.</summary>
    private static void CountSamplingWork()
    {
        using var rig = new Rig();
        rig.Session.StartCapture();
        for (int i = 0; i < 100; i++) rig.Frame(20);
        long before = AllocationCheck.Begin();
        for (int i = 0; i < 10_000; i++) rig.Frame(20);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allocated == 0 && rig.Deliveries == 10_100 && rig.MemoryReads == 202,
            $"Armed sampling allocated {allocated} bytes or changed the provider cadence.");
        rig.Session.Cancel();
        int clockReads = rig.ClockReads;
        for (int i = 0; i < 10_000; i++) rig.Frame(20);
        Check(rig.ClockReads == clockReads && rig.Deliveries == 10_100 && rig.MemoryReads == 202,
            "Idle polling sampled the clock or invoked a detached provider.");
    }

    /// <summary>Exercises rollback and cleanup retries when setup or detachment fails.</summary>
    private static void PartialArmAndCleanup()
    {
        var released = new List<int>();
        bool failSetup = true;
        bool failCleanup = true;
        using var rig = new Rig(scope =>
        {
            scope.Own(new OnRelease(() => released.Add(1)));
            scope.Own(new OnRelease(() =>
            {
                if (failCleanup)
                {
                    failCleanup = false;
                    throw new IOException("Synthetic detach failure");
                }
                released.Add(2);
            }));
            if (failSetup) throw new InvalidOperationException("Synthetic attach failure");
        });
        var session = rig.Session;
        Expect<AggregateException>(session.StartCapture);
        Check(session.State == CaptureState.Closing && rig.Active == 0 && released.SequenceEqual(new[] { 1 }),
            "Partial failure skipped independent cleanup or published Idle too early.");
        rig.Callback!.SampleFrame(0, 20, rig.ReadMemory);
        Check(rig.Startup.Advance(StartupGate.Ready, true) == ArmResult.CaptureRetained && session.State == CaptureState.Closing,
            "Arm unexpectedly retried pending cleanup.");
        var panel = new CapturePanel();
        panel.Apply(ViewCommand.Panel, Guid.Empty, rig.Startup, StartupGate.Ready, "");
        panel.Apply(ViewCommand.Retry, CapturePanel.Identity(session), rig.Startup, StartupGate.Ready, "");
        Check(session.State == CaptureState.Idle && session.History == null && released.SequenceEqual(new[] { 1, 2 }),
            "Cleanup retry repeated a released resource or kept the aborted generation.");
        Expect<InvalidOperationException>(session.StartCapture); // Partial arm with successful cleanup.
        rig.Frame(20);
        Check(session.State == CaptureState.Idle && rig.MemoryReads == 0 && rig.Active == 0 &&
            released.SequenceEqual(new[] { 1, 2, 2, 1 }), "Rollback did not release owned acquisitions in reverse order.");
        failSetup = false;
        session.StartCapture();
        Check(session.CurrentSegment!.Generation == 3 && rig.Active == 1, "Retry reused the aborted generation.");
        rig.Frame(20);
        session.Dispose();
        session.Dispose();
        Check(session.State == CaptureState.Disposed && rig.Active == 0 && rig.MemoryReads == 1 &&
            rig.Subscriptions == rig.Detachments, "Recording teardown duplicated or leaked a registration.");
    }

    /// <summary>Checks that a writer can still read its capture after the plugin releases the session.</summary>
    private static void UnloadWhileWriting()
    {
        using var rig = new Rig();
        rig.Session.StartCapture();
        rig.Frame(20);
        rig.Session.Stop();
        var lease = rig.Session.BeginExport(rig.Session.Frozen!.LastSegment.CaptureId)!;
        rig.Startup.Dispose();
        Check(rig.Session.State == CaptureState.Disposed && rig.Session.Frozen == null && lease.Data.Frames.Count == 1,
            "Unload invalidated the writer's borrowed history.");
        lease.Dispose();
        Expect<ObjectDisposedException>(() => _ = lease.Data);
        Expect<ObjectDisposedException>(() => rig.Callback!.Own(new OnRelease(() => rig.LateReleases++)));
        Check(rig.LateReleases == 1, "Late acquisition survived retirement.");
    }

    private enum DetachFailure { Stop, Tail, Cancel, PartialArm, Unload, UnloadAfterFailedStop, UnloadDuringStop }

    /// <summary>Returns only the writer and a weak clock reference so the test can detect accidental retention.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CaptureExport KeepWriterAfterUnload(out WeakReference clockSource)
    {
        long now = 28;
        Func<long> read = () => now;
        clockSource = new WeakReference(read.Target);
        using var session = new CaptureSession(new SessionClock(read, 1000, DateTimeOffset.UnixEpoch));
        session.StartCapture();
        now = 31;
        session.Stop();
        return session.BeginExport(session.Frozen!.LastSegment.CaptureId)!;
    }

    /// <summary>Leaves a callback reachable outside the unloaded recorder and returns a weak owner reference.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference UnloadWithExternalCallback(out CaptureSampling stale)
    {
        CaptureSampling? callback = null;
        var session = new CaptureSession(new SessionClock(), scope =>
        {
            callback = scope;
            scope.Own(new OnRelease(() => throw new IOException("Provider still has the callback.")));
        });
        session.StartCapture();
        Expect<AggregateException>(session.Dispose);
        stale = callback!;
        return new WeakReference(session);
    }

    /// <summary>Checks which buffers must survive a failed detach for each pending transition.</summary>
    private static void RetentionDuringFailedDetach(DetachFailure scenario)
    {
        bool fail = true;
        Action? registered = null;
        CaptureSession? session = null;
        WeakReference[] buffers = Array.Empty<WeakReference>();
        int lateReads = 0;
        var rig = new Rig(scope =>
        {
            buffers = ObserveBuffers(session!.History!);
            registered = () => scope.SampleFrame(2001, 2002, () => ++lateReads);
            scope.Own(new OnRelease(() =>
            {
                if (fail)
                {
                    if (scenario == DetachFailure.UnloadDuringStop) session.Dispose();
                    throw new IOException("Provider still has the callback.");
                }
                registered = null;
            }));
            if (scenario == DetachFailure.PartialArm) throw new InvalidOperationException("Arm failed.");
        });
        session = rig.Session;
        if (scenario == DetachFailure.PartialArm)
            Expect<AggregateException>(session.StartCapture);
        else
        {
            session.StartCapture();
            rig.Frame(1);
            switch (scenario)
            {
                case DetachFailure.Cancel: Expect<AggregateException>(() => session.Cancel()); break;
                case DetachFailure.Unload: Expect<AggregateException>(session.Dispose); break;
                case DetachFailure.Tail:
                    session.Freeze();
                    rig.Now += 2000;
                    Expect<AggregateException>(session.PollTail);
                    break;
                default:
                    Expect<AggregateException>(() => session.Stop());
                    if (scenario == DetachFailure.UnloadAfterFailedStop) Expect<AggregateException>(session.Dispose);
                    break;
            }
        }
        Expect<AggregateException>(session.RetryCleanup);
        registered!();
        bool publishable = scenario is DetachFailure.Stop or DetachFailure.Tail;
        Check(lateReads == 0 && session.State == CaptureState.Closing && session.Frozen == null,
            $"Failed {scenario} detached too early, read a provider, or published a snapshot.");
        AssertBuffers(buffers, publishable, scenario);
        fail = false;
        session.RetryCleanup();
        Check(registered == null, $"Retry failed to detach after {scenario}.");
        if (publishable)
        {
            FinishRetriedCapture(session, buffers);
            AssertBuffers(buffers, false, scenario);
        }
        else
        {
            bool unloaded = scenario is DetachFailure.Unload or DetachFailure.UnloadAfterFailedStop or DetachFailure.UnloadDuringStop;
            Check(session.State == (unloaded ? CaptureState.Disposed : CaptureState.Idle), $"Wrong state after {scenario}.");
        }
        rig.Dispose();
    }

    // Keep strong fixture references off the stack during collection.
    /// <summary>Tracks history buffers without keeping them alive through the collection check.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] ObserveBuffers(CaptureHistory history) =>
        new[] { new WeakReference(history.Frames), new WeakReference(history.Memory), new WeakReference(history.Trends) };

    /// <summary>Checks buffer reachability against the pending cleanup outcome.</summary>
    private static void AssertBuffers(WeakReference[] buffers, bool expectedAlive, DetachFailure scenario)
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        Check(buffers.Length == 3 && buffers.All(buffer => buffer.IsAlive == expectedAlive),
            $"History retention after {scenario} was incorrect (expected alive: {expectedAlive}).");
    }

    /// <summary>Releases the retried capture outside the caller's collection frame.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FinishRetriedCapture(CaptureSession session, WeakReference[] buffers)
    {
        var snapshot = session.Frozen!;
        Check(session.State == CaptureState.Frozen && snapshot.Frames.Count == 1 &&
            snapshot.Frames == buffers[0].Target && snapshot.Memory == buffers[1].Target &&
            snapshot.Trends == buffers[2].Target && session.Discard(snapshot.LastSegment.CaptureId),
            "Successful detachment failed to publish and release the original sealed buffers.");
    }

    private sealed class Rig : IDisposable
    {
        private event Action<long, long>? heartbeat;
        internal StartupSession Startup { get; }
        internal CaptureSession Session => Startup.Captures;
        internal CaptureSampling? Callback;
        internal long Now;
        internal int ClockReads, MemoryReads, Subscriptions, Detachments, Deliveries, LateReleases;
        internal int Active => Subscriptions - Detachments;

        /// <summary>Couples a controlled clock to counted subscriptions and optional setup faults.</summary>
        internal Rig(Action<CaptureSampling>? extra = null)
        {
            var clock = new SessionClock(() => { ClockReads++; return Now; }, 1000, DateTimeOffset.UnixEpoch);
            Startup = new StartupSession(() => { }, clock, scope =>
            {
                Callback = scope;
                Func<long?> read = ReadMemory;
                void Tick(long start, long end) { Deliveries++; scope.SampleFrame(start, end, read); }
                heartbeat += Tick;
                Subscriptions++;
                scope.Own(new OnRelease(() => { heartbeat -= Tick; Detachments++; }));
                scope.SampleFrame(Now, Now, read); // Synchronous delivery during setup must be ignored.
                extra?.Invoke(scope);
            });
        }

        /// <summary>Counts each memory probe and returns the count as a distinct reading.</summary>
        internal long? ReadMemory() => ++MemoryReads;
        /// <summary>Advances the test clock by the requested ticks and delivers the interval to subscribers.</summary>
        internal void Frame(long delta)
        {
            long start = Now;
            Now += delta;
            heartbeat?.Invoke(start, Now);
            Session.PollTail();
        }
        /// <summary>Releases the startup session and its active registrations.</summary>
        public void Dispose() => Startup.Dispose();
    }

    private sealed class OnRelease(Action release) : IDisposable
    {
        /// <summary>Runs the injected detachment, including any simulated failure.</summary>
        public void Dispose() => release();
    }

    /// <summary>Identifies the lifecycle invariant that failed.</summary>
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    /// <summary>Requires the selected setup or cleanup exception to reach the caller.</summary>
    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidDataException($"Expected {typeof(T).Name}.");
    }
}
