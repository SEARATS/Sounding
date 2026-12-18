// Sounding · Broad discovery fixture
//
// Purpose
//   Verify probe order, coverage, and retirement through manual Arm.
// Responsibilities
//   Shuffle discovery evidence and independently check outcomes for selected and omitted bodies.

using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using HarmonyLib;
using Sounding;
using static WriterFixture;

internal static class BroadDiscoveryFixture
{
    private sealed class FirstMod { }
    private sealed class SecondMod { }
    private sealed class ThirdMod { }

    /// <summary>Builds real definition keys without invoking the game or loading a disk image.</summary>
    private static MethodInfo[] Definitions(int count)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("BroadFixture"), AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule("Fixture").DefineType("Callbacks");
        var names = new string[count];
        for (int i = 0; i < count; i++)
        {
            names[i] = "Callback" + i;
            type.DefineMethod(names[i], MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes)
                .GetILGenerator().Emit(OpCodes.Ret);
        }
        var loaded = type.CreateType()!;
        return names.Select(name => loaded.GetMethod(name)!).ToArray();
    }

    /// <summary>Builds one deduplicated catalog body with optional multiple patch targets.</summary>
    private static CatalogBody Body(MethodInfo method, CatalogEntry? owner, OwnershipBasis basis,
        params MethodInfo[] targets) => new(new MethodIdentity(method), Discovery.Prefix,
            targets.Select(target => (Discovery.Prefix, "a.mod", new MethodIdentity(target))),
            new CatalogOwnership(basis, owner), null);

    /// <summary>Checks round order, ordinal GUIDs, aliases, and unresolved groups under independent shuffles.</summary>
    internal static void Run()
    {
        var first = new CatalogEntry(typeof(FirstMod),
            [("a.alias", "Anchor Chain declaration", null), ("a.mod", "BepInEx instance", true)], null);
        var second = new CatalogEntry(typeof(SecondMod), [("B.mod", "Anchor Chain declaration", true)], null);
        var third = new CatalogEntry(typeof(ThirdMod), [("c.mod", "BepInEx instance", true)], null);
        CatalogEntry[] entries = [first, second, third];
        string[] registered = ["empty.mod", "a.mod", "c.mod"];
        var methods = Definitions(8);
        CatalogBody[] bodies =
        [
            Body(methods[0], first, OwnershipBasis.EntryType, methods[1], methods[2]),
            Body(methods[1], first, OwnershipBasis.EntryType),
            Body(methods[2], first, OwnershipBasis.EntryType),
            Body(methods[3], second, OwnershipBasis.EntryType),
            Body(methods[4], second, OwnershipBasis.EntryType),
            Body(methods[5], null, OwnershipBasis.Shared),
            Body(methods[6], null, OwnershipBasis.Candidate),
            Body(methods[7], null, OwnershipBasis.Unknown),
        ];
        int[] expected = [3, 0, 5, 6, 4, 1, 7, 2];
        var random = new Random(346);
        for (int i = 0; i < 100; i++)
        {
            var input = new MethodCatalog(entries.OrderBy(_ => random.Next()), registered.OrderBy(_ => random.Next()),
                bodies.OrderBy(_ => random.Next()), false, 0, 0, 1);
            foreach (int budget in new[] { 0, 2, 6, BroadPlan.Budget })
            {
                var plan = new BroadPlan(input, budget);
                Check(plan.Selected.SequenceEqual(expected.Take(budget).Select(index => methods[index])),
                    "Shuffling changed round order, group priority, or distinct membership.");
            }
        }
        Console.WriteLine("PASS broad round order [3,0,5,6,4,1,7,2] across 100 shuffles and four budgets");
        Capture(entries, registered);
    }

    /// <summary>Checks installation, truncation, empty groups, cancellation, and re-arm at the real cap.</summary>
    private static void Capture(CatalogEntry[] entries, string[] registered)
    {
        var methods = Definitions(257);
        var bodies = methods.Select((method, i) => Body(method, i < 2 ? entries[0] : i == 2 ? entries[1] : entries[2],
            OwnershipBasis.EntryType)).Reverse().ToArray();
        using var session = new CaptureSession(new SessionClock());
        session.PublishMethods(new MethodCatalog(entries, registered, bodies, false, 1, 0, 1));
        int first = Harmony.Installs;
        session.StartCapture();
        Check(session.Cancel() && Harmony.Installs == first, "Ordinary Arm installed probes.");
        session.ManualBroadDiscovery = true;
        Harmony.FailPatch = methods[2];
        try
        {
            session.StartCapture(ProbeFixture.Empty);
            Check(Harmony.Installs - first == 257 && Harmony.Wrappers.Count == 255 &&
                !Harmony.Targets.ContainsKey(methods[2]) && !Harmony.Wrappers.ContainsKey(methods[256]),
                "Expected one calibration, 256 attempts, one failed installation, and no backfill.");
            var ended = Harmony.Wrappers[methods[0]];
            ended.Enter(out var completed);
            ended.Exit(ref completed, null);
            var delayed = Harmony.Wrappers[methods[1]];
            delayed.Enter(out var truncated);
            session.PublishMethods(new MethodCatalog(entries, registered, [], false, 0, 0, 2));
            Check(session.Stop() && Harmony.Wrappers.Count == 0 && Harmony.Targets.Count == 0, "Stop leaked probes.");
            var coverage = session.Frozen?.BroadCoverage ?? throw new InvalidDataException("No frozen broad coverage.");
            Check(coverage.Revision == 1 && coverage.Limited &&
                coverage.Rows.Select(row => row.Guid).SequenceEqual(["B.mod", "a.alias", "a.mod", "c.mod", "empty.mod"]),
                "Catalog revision, lower bound, or empty groups lost.");
            var failure = coverage.Rows[0];
            var observed = coverage.Rows[2];
            var idle = coverage.Rows[3];
            Check(failure.Failed == 1 && failure.Instrumented == 0 && failure.NoCalls == 0 &&
                failure.Selected[0].Failure == nameof(InvalidOperationException), "Install failure became a zero-call probe.");
            Check(observed.Observed == 2 && session.Frozen!.Invocations!.Truncated == 1 &&
                observed.Instrumented == 2, "Wrapper entry lost when its span did not complete.");
            Check(idle.Eligible == 254 && idle.BudgetExcluded == 1 && idle.Instrumented == 253 &&
                idle.Observed == 0 && idle.NoCalls == 253 && coverage.Rows[4].Eligible == 0, "Coverage did not reconcile.");
            delayed.Exit(ref truncated, null);
            Check(observed.Observed == 2 && session.Discard(session.Frozen.LastSegment.CaptureId), "Late exit changed coverage.");
            int attempts = Harmony.Installs;
            session.StartCapture(ProbeFixture.Empty);
            Check(session.Stop() && session.Frozen?.BroadCoverage is { Revision: 2 } empty &&
                empty.Rows.All(row => row.Eligible == 0) && Harmony.Installs == attempts, "Empty pass calibrated or lost inventory.");
            Check(session.Discard(session.Frozen!.LastSegment.CaptureId), "Empty pass could not be released.");
            session.PublishMethods(new MethodCatalog(entries, registered, bodies, false, 0, 0, 3));
            session.StartCapture(ProbeFixture.Empty);
            Check(session.Cancel() && session.Frozen == null && Harmony.Targets.Count == 0, "Cancel published coverage or leaked hooks.");
        }
        finally { Harmony.FailPatch = null; }
        Console.WriteLine("PASS broad Arm: 257 eligible, 256 attempted, 1 excluded, 1 failed, 255 installed, " +
            "2 observed including 1 truncated, 253 with zero calls, and clean re-arm");
    }

    /// <summary>Checks exact and stale keys, failed installation, and the immutable checkpoint and final subset.</summary>
    internal static void RunFocused()
    {
        var original = Definitions(3);
        var changed = Definitions(3);
        var module = original[0].Module.ModuleVersionId;
        var entry = new CatalogEntry(typeof(FirstMod), [("a.mod", "BepInEx instance", true)], null);
        MethodCatalog Catalog(int revision, params MethodInfo[] methods) => new([entry], ["a.mod"],
            methods.Select(method => Body(method, entry, OwnershipBasis.EntryType)), false, 0, 0, revision);
        var initial = Catalog(1, original);
        string tokens = $"{original[1].MetadataToken:x8},{original[0].MetadataToken:x8}";
        Check(original[0].MetadataToken == changed[0].MetadataToken &&
            module != changed[0].Module.ModuleVersionId, "Fixture requires a reused token and changed effective MVID.");
        Throws<InvalidDataException>(() => FocusedPreset.Create(initial, "foreign.mod", module, tokens));
        Throws<InvalidDataException>(() => FocusedPreset.Create(initial, "a.mod", module, tokens + "," + tokens));
        string root = Scratch();
        string file = Path.Combine(root, "preset.json");
        try
        {
            var preset = FocusedPreset.Create(initial, "a.mod", module, tokens);
            preset.Save(file);
            preset.Save(file);
            using var session = new CaptureSession(new SessionClock()) { Format = CaptureFormat.Uncompressed };
            session.PublishMethods(initial);
            var messages = new List<string>();
            session.UseFocusedPreset(FocusedPreset.Load(file), messages.Add);
            Check(messages.Last().Contains("2 matched, 0 stale"), "Next-run preview did not round-trip the selected keys.");
            Harmony.FailPatch = original[1];
            session.StartCapture(ProbeFixture.Empty);
            Check(Harmony.Wrappers.Keys.SequenceEqual([original[0]]), "Focused install used an unrequested method.");
            session.PublishMethods(Catalog(2, changed));
            Check(messages.Last().Contains("0 matched, 2 stale") && messages.Any(line =>
                line.StartsWith($"Focused current candidate {changed[0].Module.ModuleVersionId:D}")),
                "Changed module did not distinguish stale selections from current candidates.");

            var snapshot = new CheckpointSnapshot(session, 1, session.History!.StartTicks, session.Clock.ReadTicks(), 30, 1, 0, 0, 0);
            snapshot.Write((name, write) =>
            {
                if (name != "manifest.json") return;
                using var bytes = new MemoryStream();
                write(bytes);
                using var json = JsonDocument.Parse(bytes.ToArray());
                Verify(json.RootElement, 1, [original[0].MetadataToken], [original[1].MetadataToken]);
            });
            Check(session.Stop() && Harmony.Wrappers.Count == 0, "Focused Stop leaked a hook.");
            VerifyFinal(1, [original[0].MetadataToken], [original[1].MetadataToken]);
            int installs = Harmony.Installs;
            session.StartCapture(ProbeFixture.Empty);
            Check(Harmony.Installs == installs && session.Stop(), "Stale keys triggered a probe install or calibration.");
            VerifyFinal(2, [], []);

            void VerifyFinal(int revision, int[] installed, int[] failed)
            {
                var id = session.Frozen!.LastSegment.CaptureId;
                string capture = Save(session, root, selection: null);
                using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(capture, "manifest.json")));
                Verify(json.RootElement, revision, installed, failed);
                Check(CaptureReader.Open(capture).Manifest.Minor == 1 && session.Discard(id), "Focused final failed to reopen or release.");
            }

            void Verify(JsonElement json, int revision, int[] installed, int[] failed)
            {
                FocusedSelection.Validate(json);
                var selection = json.GetProperty("focused_selection");
                Check(json.GetProperty("preset").GetString() == "focused" &&
                    selection.GetProperty("mod_guid").GetString() == "a.mod" &&
                    selection.GetProperty("module_mvid").GetGuid() == module &&
                    selection.GetProperty("catalog_revision").GetInt32() == revision &&
                    FocusedSelection.Tokens(selection, "requested_tokens").SequenceEqual(original.Take(2).Reverse().Select(m => m.MetadataToken)) &&
                    FocusedSelection.Tokens(selection, "installed_tokens").SequenceEqual(installed) &&
                    FocusedSelection.Tokens(selection, "failed_tokens").SequenceEqual(failed), "Wrong focused subset or arm identity.");
            }
        }
        finally
        {
            Harmony.FailPatch = null;
            Directory.Delete(root, true);
        }
        Console.WriteLine("PASS focused next-run: 2 matched, 1 installed, 1 failed, 2 stale after module change; pinned checkpoint manifest and reopened finals");
    }

    /// <summary>Compares saved and installed batches with an independent key order and isolated frame counts.</summary>
    internal static void RunBatches()
    {
        var methods = Definitions(200).Concat(Definitions(100)).ToArray();
        if (methods[0].Module.ModuleVersionId.CompareTo(methods[200].Module.ModuleVersionId) > 0)
            methods = methods.Skip(200).Concat(methods.Take(200)).ToArray();
        var entry = new CatalogEntry(typeof(FirstMod), [("a.mod", "BepInEx instance", true)], null);
        var other = new CatalogEntry(typeof(SecondMod), [("b.mod", "BepInEx instance", true)], null);
        var unrelated = Definitions(2);
        var bodies = methods.Select(method => Body(method, entry, OwnershipBasis.EntryType))
            .Concat([Body(unrelated[0], other, OwnershipBasis.EntryType), Body(unrelated[1], null, OwnershipBasis.Shared)])
            .ToArray();
        MethodCatalog Catalog(IEnumerable<CatalogBody> order) => new([entry, other], ["a.mod", "b.mod"],
            order, false, 0, 0, 1);

        var initial = Catalog(bodies);
        Throws<InvalidDataException>(() => FocusedPreset.CreateBatch(initial, "foreign.mod", 1));
        Throws<InvalidDataException>(() => FocusedPreset.CreateBatch(initial, "a.mod", 0));
        Throws<InvalidDataException>(() => FocusedPreset.CreateBatch(initial, "a.mod", 3));
        Check(FocusedPreset.CreateBatch(initial, "b.mod", 1).Match(initial, null).SequenceEqual([unrelated[0]]),
            "An in-budget mod should fit in a single batch.");
        var random = new Random(3303);
        string root = Scratch();
        var captured = new List<Guid>();
        long now = 0;
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, Hz, DateTimeOffset.UnixEpoch),
            sampling => source = sampling) { Format = CaptureFormat.Uncompressed, ManualMode = RecordingMode.Continuous };
        session.PublishMethods(initial);
        try
        {
            RunBatch(1, methods.Take(256).ToArray(), 3);
            RunBatch(2, methods.Skip(256).ToArray(), 7);
            Check(captured.Distinct().Count() == 2, "Batches shared a capture identity.");
        }
        finally
        {
            Harmony.FailPatch = null;
            Directory.Delete(root, true);
        }

        Console.WriteLine("PASS whole-mod batches: ordered 256 + 44 of 300 across two modules and 100 shuffles; " +
            "255 + 43 installed, one failure per batch, independent 3 and 7 frame finals");

        void RunBatch(int number, MethodInfo[] expected, int frames)
        {
            string file = Path.Combine(root, $"batch-{number}.json");
            for (int repeat = 0; repeat < 100; repeat++)
            {
                var shuffled = Catalog(bodies.OrderBy(_ => random.Next()));
                var preset = FocusedPreset.CreateBatch(shuffled, "a.mod", number);
                Check(preset.Match(initial, null).SequenceEqual(expected), "Batch membership or order changed after a shuffle.");
                if (repeat == 0) preset.Save(file);
            }
            session.UseFocusedPreset(FocusedPreset.Load(file), _ => { });
            var failed = expected[^1];
            Harmony.FailPatch = failed;
            int before = Harmony.Installs;
            session.StartCapture(ProbeFixture.Empty);
            Check(Harmony.Installs - before == expected.Length + 1 &&
                Harmony.Wrappers.Keys.SequenceEqual(expected.SkipLast(1)),
                "Arm installed a different subset, reordered it, or backfilled a failure.");
            var wrapper = Harmony.Wrappers[expected[0]];
            source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
            for (int i = 0; i < frames; i++)
            {
                wrapper.Enter(out var call);
                now += 1;
                wrapper.Exit(ref call, null);
                source.SampleFrame(now, now += 20_000);
            }

            var snapshot = new CheckpointSnapshot(session, 1, session.History!.StartTicks, now, 30, 1, 0, 0, 0);
            snapshot.Write((name, write) =>
            {
                if (name != "manifest.json") return;
                using var bytes = new MemoryStream();
                write(bytes);
                using var json = JsonDocument.Parse(bytes.ToArray());
                Verify(json.RootElement);
            });
            Check(session.Stop() && Harmony.Wrappers.Count == 0, "Whole-mod Stop leaked probes.");
            var id = session.Frozen!.LastSegment.CaptureId;
            string capture = Save(session, root, selection: null);
            using var final = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(capture, "manifest.json")));
            Verify(final.RootElement);
            Check(CaptureReader.Open(capture).Manifest.Minor == 2 && session.Discard(id), "Batch final failed to reopen or release.");
            captured.Add(id);

            void Verify(JsonElement manifest)
            {
                FocusedSelection.Validate(manifest);
                var selection = manifest.GetProperty("focused_selection");
                var batch = WholeModBatch.Read(selection.GetProperty("whole_mod_batch"));
                Check(batch.Number == number && batch.Eligible == 300 && !batch.Limited &&
                    manifest.GetProperty("total_frames").GetInt32() == frames &&
                    Keys("requested_methods").SequenceEqual(expected.Select(KeyOf)) &&
                    Keys("installed_methods").SequenceEqual(expected.SkipLast(1).Select(KeyOf)) &&
                    Keys("failed_methods").SequenceEqual([KeyOf(failed)]), "Wrong saved batch, probe results, or frame total.");

                IEnumerable<(Guid, int)> Keys(string name) =>
                    selection.GetProperty(name).EnumerateArray().Select(FocusedSelection.Key);
                (Guid, int) KeyOf(MethodInfo method) => (method.Module.ModuleVersionId, method.MetadataToken);
            }
        }
    }
}
