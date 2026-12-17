// -----------------------------------------------------------------------------
// Sounding
// Final capability report fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that final reports preserve historical provider observations through frame rollover.
//
// Responsibilities
//   Detect contradictory or oversized reports, leaked private values, and sampling allocations.
//
// -----------------------------------------------------------------------------

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sounding;
using static WriterFixture;

internal static class FinalCapabilitiesFixture
{
    /// <summary>Checks allocation-free provider transitions and unverified providers in empty recordings.</summary>
    internal static void Run()
    {
        var totals = new CheckpointMeasurements();
        void Alternate(int i) => totals.Gpu(i, i % 2 == 0 ? new CounterValue(100) : CounterValue.Absent(Missing.NoSample));
        for (int i = 0; i < 100; i++) Alternate(i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 100; i < 10_100; i++) Alternate(i);
        Check(GC.GetAllocatedBytesForCurrentThread() == before, "Changing provider status allocated during sampling.");

        string root = Scratch();
        try
        {
            string path = Path.Combine(root, "capabilities.json");
            using var idle = new CaptureSession(new SessionClock(() => 0, 1000, DateTimeOffset.UnixEpoch));
            idle.StartCapture();
            idle.Stop();
            var empty = Export(path, idle.Frozen!);
            var provider = Provider(empty.Report, "Gpu");
            Check(provider.GetProperty("state").GetString() == "unverified" &&
                provider.GetProperty("first_observation_ticks").ValueKind == JsonValueKind.Null &&
                provider.GetProperty("failures").GetArrayLength() == 0, "Unobserved counters acquired fabricated evidence.");

            int size = Rollover(path);
            Console.WriteLine($"PASS historical provider changes, privacy, and supplementary report checks ({size} B, zero sampling allocations)");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Writes and validates the report against its manifest while checking that the publisher still owns the stream.</summary>
    private static (CaptureManifest Manifest, JsonElement Root, JsonElement Report) Export(string path, FrozenCapture capture)
    {
        var manifest = CaptureManifest.Create(capture, "", null);
        using var bytes = new MemoryStream();
        FinalFormat.Write(capture, manifest, (name, emit) =>
        {
            if (name == "manifest.json") emit(bytes);
            else if (name == "capabilities.json")
            {
                using var stream = File.Create(path);
                emit(stream);
                Check(stream.CanWrite, "Capability serialization closed the publisher's stream.");
            }
            else emit(Stream.Null);
        });
        using var json = JsonDocument.Parse(bytes.ToArray());
        var report = FinalCapabilities.Read(path, manifest, json.RootElement);
        Check(report.HasValue, "A valid capability report failed validation.");
        return (manifest, json.RootElement.Clone(), report!.Value);
    }

    /// <summary>Returns the unique provider with the requested identifier.</summary>
    private static JsonElement Provider(JsonElement report, string id) => report.GetProperty("providers")
        .EnumerateArray().Single(item => item.GetProperty("id").GetString() == id);

    /// <summary>Checks bounded transition history, privacy filtering, and offline rejection of contradictory observations.</summary>
    private static int Rollover(string path)
    {
        int reads = 0, failed = 0, gpu = 0;
        long now = 1_000;
        var counters = new CounterSet();
        var catalog = counters.Catalog;
        catalog.Compatibility = CounterCatalog.Wine;
        catalog.GraphicsApi = "Direct3D11";
        catalog.CheckGpuClock("D3D12 (private device label)");
        catalog.KeelVersion = "0.9.0";
        catalog.BepInExVersion = "5.4.23";
        catalog.GameVersion = @"C:\private\game";
        catalog.PluginIds = new[] { "test.example", Environment.UserName, Environment.MachineName, "/home/player", "private\\file" };
        counters.Bind(Metric.MainThread, () => { failed++; throw new IOException("private diagnostic"); });
        counters.Bind(Metric.DrawCalls, () => ++reads <= 3 ? CounterValue.Absent(Missing.NoSample) :
            reads < 24 && reads % 2 == 1 ? CounterValue.Absent(Missing.ReadFailed) : new CounterValue(0));
        counters.Bind(Metric.Gpu, () => new CounterValue(gpu++ == 0 ? 0 : 900));
        counters.Bind(Metric.GcUsed, () => new CounterValue(0));
        counters.Disable(Metric.PrivateBytes, Missing.UnverifiedPlatform);
        CaptureSampling source = null!;
        using var session = new CaptureSession(new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            s => { source = s; s.Counters = counters; }, reserve: () => new SessionAllocation(71, null));
        session.StartCapture(RecordingMode.Continuous);
        source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        const int frames = CaptureHistory.FrameCapacity + 32;
        for (int i = 1; i <= frames; i++)
        {
            if (i == 7) now += 200;
            source.SampleFrame(now, now += 5);
        }
        session.Stop();
        var capture = session.Frozen!;
        var (manifest, summary, report) = Export(path, capture);
        byte[] original = File.ReadAllBytes(path);
        var text = Encoding.UTF8.GetString(original);
        Check(original.Length <= 64 * 1024 && !text.Contains("private diagnostic") && !text.Contains("private device label") &&
            report.GetProperty("environment").GetProperty("game_version").ValueKind == JsonValueKind.Null &&
            report.GetProperty("environment").GetProperty("bepinex_plugin_ids").EnumerateArray()
                .Select(id => id.GetString()).SequenceEqual(new[] { "test.example" }),
            "Report exceeded the typical size target or included private data.");
        var cpu = Provider(report, "MainThread");
        var error = cpu.GetProperty("failures")[0];
        Check(reads == frames && gpu == frames && failed == 1 && cpu.GetProperty("status_changes").GetInt64() == 0 &&
            error.GetProperty("count").GetInt64() == frames && error.GetProperty("reason").GetString() == "ReadFailed" &&
            error.GetProperty("first_ticks").GetInt64() == 1005 && error.GetProperty("last_ticks").GetInt64() == now,
            "Identical failures added probes, changed timing, or occupied transition slots.");
        var draws = Provider(report, "DrawCalls");
        var changes = draws.GetProperty("transitions");
        Check(draws.GetProperty("valid").GetInt64() == frames - 13 && draws.GetProperty("unavailable").GetInt64() == 13 &&
            draws.GetProperty("initial_reason").GetString() == "NoSample" && draws.GetProperty("state").GetString() == "available" &&
            draws.GetProperty("status_changes").GetInt64() == 21 && draws.GetProperty("omitted_transitions").GetInt64() == 13 &&
            changes.GetArrayLength() == 8 && changes[0].GetProperty("observation").GetInt64() == 17 &&
            changes[0].GetProperty("reason").GetString() == "ReadFailed" && changes[7].GetProperty("ticks").GetInt64() == 1320 &&
            changes[7].GetProperty("ticks").GetInt64() < capture.Frames[0].StartTicks &&
            report.GetProperty("coverage").GetProperty("unobserved_ticks").GetInt64() == 200,
            "Rollover changed provider history, retained observation counts, or gap reporting.");
        var timing = Provider(report, "Gpu");
        Check(timing.GetProperty("initial_reason").GetString() == "Sentinel" &&
            timing.GetProperty("state").GetString() == "limited" &&
            timing.GetProperty("reason").GetString() == "unverified_wine_d3d12_clock" &&
            Provider(report, "PrivateBytes").GetProperty("reason").GetString() == "UnverifiedPlatform",
            "Platform-specific measurement limitations were lost.");

        // Reopen with different providers and metadata. The saved observations remain authoritative.
        counters.Disable(Metric.DrawCalls, Missing.NotAdvertised);
        catalog.GraphicsApi = "Changed";
        catalog.PluginIds = null;
        Check(FinalCapabilities.Validate(path, manifest, summary) && File.ReadAllBytes(path).SequenceEqual(original),
            "Offline validation consulted a changed provider or modified the report.");
        void Reject(Action<JsonObject> edit)
        {
            var copy = JsonNode.Parse(original)!.AsObject();
            edit(copy);
            File.WriteAllText(path, copy.ToJsonString());
            Check(!FinalCapabilities.Validate(path, manifest, summary), "Accepted contradictory capability evidence.");
        }
        Reject(j => j["capture_guid"] = Guid.NewGuid());
        Reject(j => j["schema_version"] = "3.0");
        Reject(j => j["coverage"]!["unobserved_ticks"] = 0);
        Reject(j => j["providers"]![(int)Metric.DrawCalls]!["omitted_transitions"] = 0);
        Reject(j => j["providers"]![(int)Metric.DrawCalls]!["transitions"]![1]!["ticks"] = 0);
        Reject(j => j["providers"]![(int)Metric.MainThread]!["failures"]![0]!["count"] = 1);
        Reject(j => j["providers"]![(int)Metric.Gpu]!["unit"] = "seconds");
        Reject(j => j["providers"]!.AsArray().RemoveAt(0));
        File.WriteAllText(path, "{\"file_type\":\"invalid\"," + text.Substring(1));
        Check(!FinalCapabilities.Validate(path, manifest, summary), "Accepted duplicate report fields.");
        File.WriteAllText(path, "{\"optional\":true," + text.Substring(1).Replace("\"2.0\"", "\"2.10\""));
        Check(FinalCapabilities.Validate(path, manifest, summary), "Rejected compatible report additions.");
        File.WriteAllBytes(path, new byte[FinalCapabilities.MaximumBytes + 1]);
        Check(!FinalCapabilities.Validate(path, manifest, summary), "Accepted an oversized report.");
        File.WriteAllText(path, "{");
        Check(!FinalCapabilities.Validate(path, manifest, summary), "Accepted a truncated report.");
        File.Delete(path);
        Check(!FinalCapabilities.Validate(path, manifest, summary) &&
            Provider(summary.GetProperty("capabilities"), "DrawCalls").GetProperty("unavailable").GetInt64() == 13,
            "Missing supplementary data destroyed the manifest summary.");
        return original.Length;
    }
}
