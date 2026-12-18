// Sounding · Invocation timing fixture
//
// Purpose
//   Catch double counting, false ancestry, owner substitution, and lost entry evidence.
// Responsibilities
//   Drive the production hooks with a millisecond clock. Compare against hand-counted
//   timelines and a separate one-cell-per-millisecond oracle, including overlapping workers.

using System.Reflection;
using HarmonyLib;
using Sounding;
using static WriterFixture;

internal static class TimingFixture
{
    private static readonly MethodInfo Local = ((Action)OwnershipFixture.Local).Method;
    private static readonly MethodInfo Update = typeof(DualEntry).GetMethod("Update", Type.EmptyTypes)!;
    [ThreadStatic] private static long now;

    /// <summary>Simulates Harmony dispatch, including a second pass through the finalizer after failure.</summary>
    private static void Invoke(MethodInfo method, Action body)
    {
        var hook = Harmony.Wrappers[method];
        hook.Enter(out var state);
        try { body(); }
        catch (Exception error)
        {
            hook.Exit(ref state, error);
            throw;
        }
        finally { hook.Exit(ref state, null); }
    }

    /// <summary>Runs between the measured callers without generating a probe event.</summary>
    private static void Unmeasured(CaptureSampling sampling)
    {
        now = 102;
        Invoke(Local, () =>
        {
            now = 104;
            sampling.Heartbeat(FrameBoundary.PlayerLoopStart, false);
            now = 105;
        });
    }

    /// <summary>Publishes conflicting claims while the outer call is active and preserves both bindings.</summary>
    private static void Nested(CaptureSession session, ProbeRun run, CaptureSampling sampling)
    {
        sampling.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        Invoke(Local, () =>
        {
            now = 101;
            var open = InvocationTiming.Reduce(run.Trace.Read(), (100, 104)).Single();
            Check(open.Entered && !open.WholeCall && open.Inclusive == null && open.Self == null, "Open call.");
            Harmony.Targets[typeof(DualEntry).GetMethod("Wait")!] = new Patches { Prefixes = [new("fixture.only", Local)] };
            session.PublishMethods(Scan(2));
            Unmeasured(sampling);
            now = 108;
        });
        sampling.Heartbeat(FrameBoundary.PlayerLoopStart, false);

        var calls = run.Trace.Read().ToArray();
        var rows = InvocationTiming.Reduce(calls, (100, 108));
        var outer = rows[0];
        var inner = rows[1];
        Check(rows.Length == 2 && outer.Call.Id.Capture == session.CaptureId &&
            outer.Call.Id.Generation == session.CurrentSegment!.Generation &&
            outer.Call.Id.Thread == Environment.CurrentManagedThreadId &&
            outer.Call.Id.Sequence == 1 && inner.Call.Id.Sequence == 2 &&
            outer.Call.Start == 100 && outer.Call.End == 108 && inner.Call.Start == 102 && inner.Call.End == 105 &&
            !outer.MissingParent && outer.Parent == null && inner.Parent == outer, "Entry, identity, or parent.");
        Check(outer.Call.Method.Key == (Local.Module.ModuleVersionId, Local.MetadataToken) &&
            inner.Call.Method.Key == outer.Call.Method.Key && outer.Call.Method.Revision == 1 &&
            outer.Call.Method.Basis == OwnershipBasis.PatchGuid && outer.Call.Method.Owner == nameof(DualEntry) &&
            inner.Call.Method.Revision == 2 && inner.Call.Method.Basis == OwnershipBasis.Shared &&
            inner.Call.Method.Owner == null && inner.Call.Method.Candidates.Contains(nameof(DualEntry)) &&
            inner.Call.Method.Candidates.Contains(nameof(PatchOnly)), "Catalog substituted across an edge.");
        Check(outer.Inclusive == 8 && outer.Self == 5 && inner.Inclusive == 3 && inner.Self == 3 &&
            outer.WholeCall && inner.WholeCall, "Eight around three.");
        Console.WriteLine("PASS [100,108) parent 8 ms inclusive, 5 ms observed self, child [102,105) 3/3 ms, " +
            "unmeasured intermediary, revision 1 direct to revision 2 shared");

        var orphan = InvocationTiming.Reduce([calls[1]], (100, 108)).Single();
        var gap = InvocationTiming.Reduce([calls[0]], (100, 108)).Single();
        Check(orphan.MissingParent && orphan.Parent == null && orphan.Call.ParentSequence == 1 && orphan.Self == 3 &&
            gap.Inclusive == 8 && gap.Self == null, "Missing parent became a root or lost child became self.");
        var frames = session.History!.Frames;
        Check(frames.Count == 2, "Heartbeat count.");
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            var totals = InvocationTiming.ByMethod(InvocationTiming.Reduce(calls, (frame.StartTicks, frame.EndTicks)))
                .OrderBy(t => t.Method.Revision).ToArray();
            Check(totals.Length == 2 && totals[0].Inclusive == 4 && totals[0].Self == 2 + i &&
                totals[1].Inclusive == 2 - i && totals[1].Self == 2 - i &&
                totals.All(t => t.Entries == 1 - i), "Cross-frame counts or ownership.");
        }
        Windows(calls);
    }

    /// <summary>Verifies every subwindow by counting occupied cells, independently of interval subtraction.</summary>
    private static void Windows(Invocation[] calls)
    {
        const string timeline = "ppcccppp";
        for (int left = 0; left <= 8; left++)
        for (int right = left; right <= 8; right++)
        {
            var rows = InvocationTiming.Reduce(calls, (100 + left, 100 + right));
            string cells = timeline[left..right];
            Check(rows[0].Inclusive == cells.Length && rows[0].Self == cells.Count(c => c == 'p') &&
                rows[1].Inclusive == cells.Count(c => c == 'c') && rows[1].Self == rows[1].Inclusive &&
                rows[0].Entered == (left == 0 && right > 0) && rows[1].Entered == (left <= 2 && right > 2) &&
                rows[0].WholeCall == (cells.Length == 8) && rows[1].WholeCall == cells.Contains("ccc"),
                $"Wrong window [{left},{right}).");
        }
        var split = InvocationTiming.Reduce(calls, (104, 107), (100, 102), (101, 103), (101, 103));
        Check(split[0].Inclusive == 6 && split[0].Self == 4 && split[1].Inclusive == 2 &&
            split.Count(row => row.Entered) == 2 && !split.Any(row => row.WholeCall), "Disjoint selection.");
        var adjacent = InvocationTiming.Reduce(calls, (104, 108), (100, 104));
        Check(adjacent.All(row => row.WholeCall) && adjacent.Sum(row => row.Self) == 8, "Adjacent slices.");
        var partial = InvocationTiming.ByMethod(InvocationTiming.Reduce(calls, (103, 104), (106, 107))).ToArray();
        Check(partial.Length == 2 && partial.All(t => t.Entries == 0 && t.Self == 1) &&
            partial.Sum(t => t.Inclusive) == 3, "Work without entries in disjoint slices.");
        Throws<ArgumentException>(() => InvocationTiming.Reduce(calls, (105, 104)));
        Console.WriteLine("PASS 45 windows, frames [100,104) and [104,108) parent 4/2 and 4/3 ms, " +
            "child 2/2 and 1/1 ms, entries 2 and 0, disjoint work 6 ms and zero whole calls");
    }

    /// <summary>Enters three measured levels on one method, followed by a sibling under the outermost call.</summary>
    private static void Recurse(int level)
    {
        Invoke(Local, () =>
        {
            if (level != 2)
            {
                now++;
                Recurse(level + 1);
            }
            if (level == 0) Invoke(Update, () => now = 120);
            else now = level == 1 ? 118 : 115;
        });
    }

    /// <summary>Checks sibling and recursive subtraction, then unwinds two frames with the same exception.</summary>
    private static void RecursionAndFault(ProbeRun run)
    {
        now = 110;
        Recurse(0);
        var calls = run.Trace.Read().Where(c => c.Start >= 110).ToArray();
        var rows = InvocationTiming.Reduce(calls.Reverse(), (110, 120));
        Check(rows.Select(r => r.Inclusive).SequenceEqual([10, 7, 3, 2]) &&
            rows.Select(r => r.Self).SequenceEqual([1, 4, 3, 2]) && rows.All(r => r.Entered && r.WholeCall) &&
            rows[1].Parent == rows[0] && rows[2].Parent == rows[1] && rows[3].Parent == rows[0] &&
            rows[3].Call.Method.Key == (Update.Module.ModuleVersionId, Update.MetadataToken) &&
            rows[3].Call.Method.Owner == nameof(DualEntry), "Recursion or sibling subtraction.");
        var recursive = InvocationTiming.ByMethod(rows).Single(t => t.Method.Key.Token == Local.MetadataToken);
        Check(recursive.Entries == 3 && recursive.Inclusive == 20 && recursive.Self == 8,
            "Collapsed recursive entries or double-counted self.");
        var lost = InvocationTiming.Reduce([calls[0], calls[2], calls[3]], (110, 120));
        Check(lost[0].Self == null && lost[1].MissingParent && lost[1].Parent == null &&
            lost[2].Parent == lost[0], "Inferred edge across an absent intermediary.");

        now = 121;
        var fault = new ApplicationException();
        var caught = Throws<ApplicationException>(() => Invoke(Update, () =>
        {
            now = 122;
            Invoke(Local, () => { now = 124; throw fault; });
        }));
        now = 128;
        Invoke(Update, () => { });
        var after = InvocationTiming.Reduce(run.Trace.Read(), (121, 128)).Where(r => r.Entered).ToArray();
        var instant = InvocationTiming.Reduce(run.Trace.Read(), (128, 129)).Single(r => r.Entered);
        Check(ReferenceEquals(caught, fault) && after.Length == 2 && after.All(r => r.Call.Threw) &&
            after[0].Self == 1 && after[0].Inclusive == 3 && after[1].Self == 2 && after[1].Parent == after[0] &&
            instant.Parent == null && !instant.MissingParent && instant.WholeCall && instant.Self == 0 &&
            !instant.Call.Threw && instant.Call.NearFloor, "Unwind, next root, or zero-tick entry.");
        Console.WriteLine("PASS recursion and sibling inclusive 10/7/3/2 ms, self 1/4/3/2 ms, " +
            "missing parent and child gaps, exception identity, two unwinds, and zero-tick root");
    }

    /// <summary>Holds two measured workers inside children while a third main-thread call remains open.</summary>
    private static void Workers(ProbeRun run)
    {
        using var overlap = new Barrier(3);
        void Meet() => Check(overlap.SignalAndWait(TimeSpan.FromSeconds(10)), "Worker rendezvous.");
        Task Worker(int offset) => Task.Factory.StartNew(() =>
        {
            now = 130;
            Invoke(Update, () =>
            {
                now += offset;
                Invoke(Local, () =>
                {
                    Meet();
                    now = 137;
                });
                now = 138;
            });
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        now = 130;
        var a = Worker(2);
        var b = Worker(3);
        Invoke(Update, () => { Meet(); now = 138; });
        Task.WaitAll(a, b);

        var calls = run.Trace.Read().Where(c => c.Start >= 130).ToArray();
        var rows = InvocationTiming.Reduce(calls, (130, 138));
        var main = rows.Single(r => r.Call.Id.Thread == Environment.CurrentManagedThreadId);
        var workers = rows.Where(r => r != main).GroupBy(r => r.Call.Id.Thread).ToArray();
        // Each worker has one more millisecond of self time after its child returns at 137.
        Check(rows.Length == 5 && rows.All(row => row.Entered) && main.Self == 8 && workers.Length == 2 &&
            workers.All(group => group.Count() == 2 && group.First().Call.Id.Sequence == 1 &&
                group.First().Parent == null && group.Last().Parent == group.First() && group.Sum(r => r.Self) == 8) &&
            workers.Select(g => g.First().Self).Order().SequenceEqual([3, 4]), "Overlapping lane totals.");
        var lanes = InvocationTiming.ByMethod(rows).GroupBy(t => t.Lane).ToArray();
        Check(lanes.Length == 3 && lanes.All(g => g.Sum(t => t.Self) == 8) &&
            lanes.Select(g => g.Sum(t => t.Entries)).Order().SequenceEqual([1, 2, 2]), "Merged worker lanes.");
        var onlyChild = calls.Single(c => c.Start == 132);
        var missing = InvocationTiming.Reduce(calls.Where(c => c.Id.Thread != onlyChild.Id.Thread ||
            c.Id == onlyChild.Id), (130, 138));
        Check(missing.Single(r => r.Call.Id == onlyChild.Id).MissingParent, "Bound another thread's sequence.");
        Console.WriteLine("PASS three overlapping threads, entries 1/2/2, main self 8 ms, " +
            "worker self 3+5 and 4+4 ms, no cross-thread parent");
    }

    /// <summary>Scans the fixture image and the actual simulated registrations for each publication.</summary>
    private static MethodCatalog Scan(int revision) =>
        new CatalogScan().Read(typeof(OwnershipFixture), [Local.Module.Assembly], revision);

    /// <summary>Exercises one trace, then repeats the sequence number in a separate capture generation.</summary>
    internal static void Run()
    {
        now = 100;
        Harmony.Targets[typeof(DualEntry).GetMethod("Yield")!] = new Patches { Prefixes = [new("fixture.anchor", Local)] };
        try
        {
            CaptureSampling? sampling = null;
            using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
                source => sampling = source);
            session.PublishMethods(Scan(1));
            var run = session.StartProbed([Local, Update], ProbeFixture.Empty);
            Nested(session, run, sampling!);
            RecursionAndFault(run);
            Workers(run);
            var calls = run.Trace.Read().ToArray();
            Check(!run.Trace.Incomplete && calls.Length == 14 && calls.Select(c => c.Id).Distinct().Count() == 14 &&
                run.Installed.Values.Sum(c => c.Calls) == 14 && run.Installed.Values.Sum(c => c.Exceptions) == 2,
                "Entry and completion counts disagree.");
            Check(session.Stop() && session.Discard(calls[0].Id.Capture), "Release.");
            var next = session.StartProbed([Local], ProbeFixture.Empty);
            Invoke(Local, () => now++);
            var root = next.Trace.Read().Single();
            var mixed = InvocationTiming.Reduce([root, calls[1]], (100, 140));
            Check(root.Id.Capture != calls[0].Id.Capture && root.Id.Generation == calls[0].Id.Generation + 1 &&
                root.Id.Sequence == 1 && mixed.Single(r => r.Call.Id == calls[1].Id).MissingParent &&
                root.Method.Revision == 2 && session.Cancel(), "Bound a previous capture's sequence.");
            Console.WriteLine("PASS 14 distinct entries and exits, two exceptions, and separate capture generations");
        }
        finally { Harmony.Targets.Clear(); }
    }
}
