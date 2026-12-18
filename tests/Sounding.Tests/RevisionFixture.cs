// Sounding · Catalog revision fixture
//
// Purpose
//   Detect reinterpretation of earlier calls after a patch arrives in an existing image.
// Responsibilities
//   Compare live, frozen, and decoded evidence against reflection and deliberate registrations.

using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using Sounding;
using static WriterFixture;

internal static class RevisionFixture
{
    /// <summary>Applies identical oracles to the live, sealed, and independently reopened histories.</summary>
    private static void Verify(MethodHistory history)
    {
        var rows = history.Reduce().OrderBy(r => r.Segment.Revision).ToArray();
        Check(rows.Length == 3 && history.Segments.Count == 4 && history.Segments[3].Coverage == 3 &&
            history.Segments[3].Methods.GetArrayLength() == 0, "Revision groups or empty selection lost.");
        var helper = typeof(OwnershipFixture).GetMethod("Local")!;
        var first = typeof(DualEntry).GetMethod("Yield")!;
        var second = typeof(DualEntry).GetMethod("Wait")!;
        for (int i = 0; i < rows.Length; i++)
        {
            var (segment, body, calls, ticks) = rows[i];
            var patches = body.GetProperty("patches").EnumerateArray().ToArray();
            var candidates = body.GetProperty("candidates").EnumerateArray().Select(x => x.GetString()).ToArray();
            Check(segment.Revision == i + 1 && segment.Coverage == (i == 0 ? 1 : 2) &&
                segment.Methods.GetArrayLength() == (i == 0 ? 1 : 2) &&
                calls == (i == 0 ? 2 : 1) && ticks == new[] { 11, 3, 5 }[i] &&
                body.GetProperty("module").GetGuid() == helper.Module.ModuleVersionId &&
                body.GetProperty("token").GetInt32() == helper.MetadataToken, "Changed binding or totals.");
            Check(patches.Length == (i == 0 ? 1 : 2) &&
                patches.All(p => p.GetProperty("module").GetGuid() == first.Module.ModuleVersionId) &&
                patches.Any(p => p.GetProperty("token").GetInt32() == first.MetadataToken &&
                    p.GetProperty("claim").GetString() == "fixture.anchor") &&
                (i == 0 || patches.Any(p => p.GetProperty("token").GetInt32() == second.MetadataToken &&
                    p.GetProperty("claim").GetString() == "fixture.only")), "Wrong target set.");
            Check(i == 0 ? body.GetProperty("basis").GetString() == "PatchGuid" &&
                body.GetProperty("owner").GetString() == typeof(DualEntry).FullName && candidates.Length == 0 :
                body.GetProperty("basis").GetString() == "Shared" && body.GetProperty("owner").ValueKind == JsonValueKind.Null &&
                candidates.Contains(nameof(DualEntry)) && candidates.Contains(nameof(PatchOnly)), "Owner substitution.");
        }
    }

    /// <summary>Changes patch claims, selection, and slot order, then completes an earlier invocation late.</summary>
    internal static void Run()
    {
        RoundTrip(CaptureFormat.Uncompressed);
        RoundTrip(CaptureFormat.Compressed);
    }

    /// <summary>Exercises one publication format with a fresh capture and patch registry.</summary>
    private static void RoundTrip(CaptureFormat format)
    {
        string root = Scratch();
        try
        {
            int reads = Harmony.Reads;
            long now = 100;
            using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch))
                { Format = format };
            session.StartCapture(RecordingMode.Continuous);
            var history = session.History!.BeginMethods();
            var helper = typeof(OwnershipFixture).GetMethod("Local")!;
            MethodCatalog Scan(int revision) => new CatalogScan().Read(typeof(OwnershipFixture),
                [helper.Module.Assembly], revision);
            CatalogBody Local(MethodCatalog scan) => scan.Bodies.Single(b => b.Identity.Method == helper);
            CatalogBody Other(MethodCatalog scan) => scan.Bodies.Single(b =>
                b.Identity.Method == typeof(DualEntry).GetMethod("Update", Type.EmptyTypes));
            Harmony.Targets[typeof(DualEntry).GetMethod("Yield")!] = new Patches { Prefixes = [new("fixture.anchor", helper)] };
            var a = Scan(1);
            var one = history.Publish(a, now, Local(a));
            history.Append(one, 0, 101, 104);
            Check(history.Reduce().Single().Ticks == 3, "Initial reduction.");
            Harmony.Targets[typeof(DualEntry).GetMethod("Wait")!] = new Patches { Prefixes = [new("fixture.only", helper)] };
            var b = Scan(2);
            Throws<InvalidDataException>(() => history.Publish(b, 110, Local(a)));
            var two = history.Publish(b, now = 110, Other(b), Local(b));
            history.Append(two, 1, 110, 113);
            history.Append(one, 0, 105, 113);
            Throws<InvalidDataException>(() => history.Append(one, 0, 110, 111));
            var c = Scan(3);
            var three = history.Publish(c, now = 120, Local(c), Other(c));
            history.Append(three, 0, 122, 127);
            var empty = history.Publish(Scan(4), now = 130);
            Throws<InvalidDataException>(() => history.Append(empty, 0, 131, 132));
            Verify(history);
            now = 140;
            Check(session.Stop(), "Freeze failed.");
            Throws<InvalidDataException>(() => history.Append(three, 0, 130, 131));
            Throws<InvalidDataException>(() => history.Publish(c, 140, Local(c)));
            Harmony.Targets.Clear();
            Verify(session.Frozen!.Methods!);
            var path = Save(session, root, selection: null);
            Verify(CaptureReader.Open(path).Methods!);
            Check(Harmony.Reads == reads + 4, "Reduction, freeze, or reopen scanned the registry.");
            Console.WriteLine($"PASS {format} 4 scans, coverage 1/2/2/3, local 11 ticks and shared 3/5 ticks live, frozen, and reopened");
            if (format == CaptureFormat.Compressed) return;
            string manifest = Path.Combine(path, "manifest.json");
            var doc = JsonNode.Parse(File.ReadAllText(manifest))!;
            var span = doc["method_history"]!["spans"]![0]!;
            foreach (int revision in new[] { 2, 99 })
            {
                span["revision"] = revision;
                File.WriteAllText(manifest, doc.ToJsonString());
                ReopenFixture.Refresh(path);
                Throws<InvalidDataException>(() => CaptureReader.Open(path));
            }
            Console.WriteLine("PASS missing and out-of-window revision references rejected");
        }
        finally
        {
            Harmony.Targets.Clear();
            Directory.Delete(root, true);
        }
    }
}
