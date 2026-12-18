// Sounding · Calibrated probe lifecycle fixture
//
// Purpose
//   Detect extra completions, stale hooks, behavior changes, and lost teardown obligations.
// Responsibilities
//   Drive normal, skipped, and exceptional dispatch, then check the resulting timing evidence.

using System.Reflection;
using HarmonyLib;
using Sounding;
using static WriterFixture;

internal static class ProbeFixture
{
    private static readonly MethodInfo EmptyMethod = ((Action)Empty).Method;
    private static readonly MethodInfo Target = ((Func<int, int>)Invoke).Method;
    private static readonly MethodInfo Other = ((Action)Second).Method;
    private static readonly Exception Original = new ApplicationException("Fixture exception.");
    private static int originals;

    /// <summary>Exercises the calibration hook on the exact same empty workload before and during dispatch.</summary>
    internal static void Empty()
    {
        if (!Harmony.Wrappers.TryGetValue(EmptyMethod, out var hook)) return;
        hook.Enter(out var state);
        hook.Exit(ref state, null);
    }

    /// <summary>Simulates peers skipping the original or changing its result and revisiting the finalizer.</summary>
    private static int Invoke(int argument)
    {
        bool active = Harmony.Wrappers.TryGetValue(Target, out var hook);
        ProbeCall state = default;
        if (active) hook.Enter(out state);
        Exception? error = null;
        try
        {
            if (argument == 0) return 42;
            originals++;
            if (argument < 0) throw Original;
            return argument * 2 + 1;
        }
        catch (Exception thrown)
        {
            error = thrown;
            throw;
        }
        finally
        {
            if (active)
            {
                hook.Exit(ref state, error);
                hook.Exit(ref state, error);
            }
        }
    }

    /// <summary>Provides a distinct body with independent call state.</summary>
    private static void Second()
    {
        if (!Harmony.Wrappers.TryGetValue(Other, out var hook)) return;
        hook.Enter(out var state);
        hook.Exit(ref state, null);
    }

    /// <summary>Checks caller-visible behavior against fixed results including the original thrown object.</summary>
    private static void Exercise()
    {
        int before = originals;
        Check(Invoke(6) == 13 && Invoke(0) == 42 &&
            ReferenceEquals(Throws<ApplicationException>(() => Invoke(-1)), Original) &&
            originals - before == 2, "Changed result, skipped original, or exception.");
    }

    /// <summary>Requires the peer registrations to survive with no remaining probe on any target.</summary>
    private static void Detached()
    {
        Check(Harmony.Wrappers.Count == 0 && Harmony.Targets.Count == 1 &&
            Harmony.Targets[Target].Owners.SequenceEqual(["peer.a", "peer.b"]), "Leaked or lost patch.");
        Exercise();
    }

    /// <summary>Compares idle, armed, tail, frozen, and re-armed dispatch and verifies persisted calibration.</summary>
    internal static void Run()
    {
        Harmony.Targets.Clear();
        Harmony.Targets[Target] = new Patches { Prefixes = [new("peer.a", Other), new("peer.b", Other)] };
        Detached();
        int first = Harmony.Installs;
        using var session = new CaptureSession(new SessionClock());
        session.StartCapture();
        Check(session.Cancel() && Harmony.Installs == first, "Baseline installed probes.");
        var run = session.StartProbed([Target, Target, Other], Empty);
        var counts = run.Installed[Target];
        Check(Harmony.Installs == first + 3 && run.Failed.Count == 0 && run.Installed.Count == 2 &&
            !Harmony.Wrappers.ContainsKey(EmptyMethod) && counts.Calls == 0, "Duplicate or leaked calibration.");
        Exercise();
        Second();
        Check(session.Freeze() && session.State == CaptureState.Tail, "Missing manual tail.");
        Exercise();
        Check(counts.Calls == 6 && counts.Exceptions == 2 && run.Installed[Other].Calls == 1 &&
            run.Calibration is { Batch: 2048, Rounds: 5, Floor: >= 0 }, "Wrong timing or completion count.");
        using (var competing = new CaptureSession(new SessionClock()))
        {
            Throws<InvalidOperationException>(() => competing.StartProbed([Target], Empty));
            Check(competing.State == CaptureState.Idle && Harmony.Wrappers.Count == 2, "Displaced another capture.");
        }
        var prior = Harmony.Wrappers[Target];
        prior.Enter(out var delayed);
        Check(session.Stop() && session.State == CaptureState.Frozen, "Stop during tail.");
        Detached();
        string root = Scratch();
        try
        {
            var path = Save(session, root, selection: null);
            Check(CaptureReader.Open(path).Manifest.Calibration.Equals(run.Calibration), "Calibration round trip.");
        }
        finally { Directory.Delete(root, true); }
        Check(session.Discard(session.Frozen!.LastSegment.CaptureId), "Discard after export.");
        var next = session.StartProbed([Target], Empty).Installed[Target];
        prior.Exit(ref delayed, Original);
        Invoke(1);
        Check(next.Calls == 1 && next.Exceptions == 0 && counts.Calls == 6 && session.Cancel(), "Re-arm leakage.");
        Detached();
        FailurePaths();
        TimedTail();
        Detached();
        Harmony.Targets.Clear();
        Console.WriteLine("PASS probe results, skipped original, exception identity, duplicate finalizer, " +
            "calibration round trip, tail, rollback, retry, unload, and clean re-arm");
        TimingFixture.Run();
        DetailFixture.Run();
    }

    /// <summary>Injects an installation fault, an aborted arm, and failed cleanup during setup and Stop.</summary>
    private static void FailurePaths()
    {
        bool abort = false;
        using var session = new CaptureSession(new SessionClock(), _ =>
        {
            Exercise();
            if (abort) throw new IOException("Provider failed after installation.");
        });
        Throws<InvalidOperationException>(() => session.StartProbed([Target], () => { }));
        Detached();
        Harmony.FailPatch = Other;
        var run = session.StartProbed([Target, Other], Empty);
        Exercise();
        Check(run.Failed.Count == 1 && run.Failed[Other] == nameof(InvalidOperationException) && run.Installed[Target].Calls == 3 &&
            !Harmony.Targets.ContainsKey(Other) && session.Cancel(), "Failed hook affected its neighbor.");
        Detached();
        Harmony.FailDetach = Other;
        Throws<IOException>(() => session.StartProbed([Target, Other], Empty));
        Check(session.State == CaptureState.Idle, "Failed rollback left an active capture.");
        Harmony.FailPatch = null;
        Detached();
        abort = true;
        Harmony.FailDetach = Target;
        Throws<AggregateException>(() => session.StartProbed([Target, Other], Empty));
        Check(session.State == CaptureState.Closing && session.History == null &&
            Harmony.Wrappers.Count == 1, "Abort did not isolate outstanding cleanup.");
        session.RetryCleanup();
        Detached();
        abort = false;
        run = session.StartProbed([Target, Other], Empty);
        Harmony.FailDetach = Target;
        Throws<AggregateException>(() => session.Stop());
        Exercise();
        Check(session.State == CaptureState.Closing && session.Frozen == null &&
            run.Installed[Target].Calls == 0 && Harmony.Wrappers.Count == 1, "Premature freeze or late count.");
        int before = Harmony.Detaches;
        session.RetryCleanup();
        Check(session.State == CaptureState.Frozen && Harmony.Detaches == before + 1, "Retried successful cleanup.");
        Detached();
        session.Dispose();
        Detached();
        using var active = new CaptureSession(new SessionClock());
        var clean = active.StartProbed([Target], Empty);
        Invoke(2);
        Check(clean.Installed[Target].Calls == 1, "Re-arm after failure.");
        active.Dispose();
        Detached();
    }

    /// <summary>Drives an elapsed tail and counts steady callback allocation after warmup.</summary>
    private static void TimedTail()
    {
        long now = 0;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch));
        long armStart = AllocationCheck.Begin();
        var run = session.StartProbed([Target], Empty);
        long armBytes = GC.GetAllocatedBytesForCurrentThread() - armStart;
        var counts = run.Installed[Target];
        var hook = Harmony.Wrappers[Target];
        Check(session.Freeze(), "Begin tail.");
        for (int i = 0; i < 1000; i++) Invoke(1);
        long before = AllocationCheck.Begin();
        for (int i = 0; i < 10000; i++)
        {
            hook.Enter(out var state);
            hook.Exit(ref state, null);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        now = 2000;
        session.PollTail();
        Check(session.State == CaptureState.Frozen && counts.Calls == 11000 && bytes == 0, "Tail counts or allocation.");
        var records = run.Trace.Read().ToArray();
        Check(!run.Trace.Incomplete && records.Length == 11000 && records.All(c =>
            c.ParentSequence == 0 && c.NearFloor && c.Start == 0 && c.End == 0 && c.Method.Revision == null),
            "Extra calibration entries, missing exits, or fabricated catalog.");
        Console.WriteLine($"PASS {counts.Calls} wrappers and {records.Length} intervals through elapsed tail, " +
            $"{bytes} managed bytes in 10000 callback pairs");
        var window = new (long, long)[] { (0, 2000) };
        _ = InvocationTiming.ByMethod(InvocationTiming.Reduce(records.Take(1), window)).Single();
        long reduceStart = AllocationCheck.Begin();
        var totals = InvocationTiming.ByMethod(InvocationTiming.Reduce(records, window)).Single();
        long reduceBytes = GC.GetAllocatedBytesForCurrentThread() - reduceStart;
        Check(totals.Entries == 11000 && totals.Inclusive == 0 && totals.Self == 0, "Lost instant calls.");
        Console.WriteLine($"PASS {armBytes} managed bytes at explicit arm including calibration, " +
            $"{reduceBytes} reducing 11000 retained entries outside callbacks");
    }
}
