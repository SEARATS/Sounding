// -----------------------------------------------------------------------------
// Sounding
// Directory recording writer fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Verify that directory publication seals consistent capture data and retains it on failure.
//
// Responsibilities
//   Detect stream leaks, loss of frozen data, premature queue release, and serialization drift under a different culture.
//
// -----------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json;
using Sounding;

internal static class WriterFixture
{
    internal const string Label = "  =1+2, \"Café\"";
    internal const long Hz = 10_000_000;

    /// <summary>Reports a failed fixture assertion as invalid evidence with the assertion's message.</summary>
    internal static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    /// <summary>Returns the expected exception for inspection and fails if the operation succeeds.</summary>
    internal static T Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T error) { return error; }
        throw new InvalidDataException("Expected " + typeof(T).Name);
    }

    /// <summary>Creates a unique directory under the ignored capture-test artifacts path.</summary>
    internal static string Scratch()
    {
        string path = Path.GetFullPath(Path.Combine("artifacts", "capture-tests", Guid.NewGuid().ToString("N")[..16]));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Freezes a capture with mixed counter availability and optional extra frames for export tests.</summary>
    internal static CaptureSession Recording(int extra = 0)
    {
        long now = 10_000_003;
        int reads = 0;
        var counters = new CounterSet();
        counters.Bind(Metric.MainThread, () => new CounterValue(1_234_567));
        counters.Bind(Metric.RenderThread, () => new CounterValue(987_654));
        counters.Bind(Metric.DrawCalls, () => ++reads == 1 ? CounterValue.Absent(Missing.NoSample) : new CounterValue(12));
        counters.Bind(Metric.Batches, () => new CounterValue(0));
        counters.Bind(Metric.Triangles, () => new CounterValue(1024));
        counters.Bind(Metric.Gpu, () => new CounterValue(reads == 0 ? 0 : 1_000_001));
        counters.Bind(Metric.GcUsed, () => new CounterValue(reads == 1 ? 0 : 2048));
        counters.Disable(Metric.PrivateBytes, Missing.UnverifiedPlatform);
        counters.Disable(Metric.Graphics, Missing.NotAdvertised);
        counters.Catalog.UnityVersion = "6000.0.85f2";
        counters.Catalog.GraphicsApi = "Direct3D11";
        counters.Catalog.PluginIds = new[] { "test.example", "/home/player", Environment.UserName, "private\\file" };
        CaptureSampling source = null!;
        var session = new CaptureSession(new SessionClock(() => now, Hz, DateTimeOffset.UnixEpoch), s =>
        {
            source = s;
            s.Counters = counters;
        });
        session.Format = CaptureFormat.Uncompressed;
        now += 101;
        session.StartCapture();
        session.History!.ScriptsHash = MissionBinding.QualifiedHash;
        session.Mark();
        source.Heartbeat(FrameBoundary.PlayerLoopStart, false);
        session.SampleFrame(source, now, now += 103_333, null, new MissionReading(MissionStatus.Playing, 1.25, 2, 1.99999999999));
        for (int i = 0; i < extra; i++) source.SampleFrame(now, now += 20_000);
        now += Hz;
        source.Heartbeat(FrameBoundary.UpdateFallback, false);
        session.Mark();
        session.SampleFrame(source, now, now += 500_001, null, new MissionReading(MissionStatus.Paused, 2.5, 0));
        session.Stop();
        return session;
    }

    /// <summary>Waits for publication of the current frozen capture, selecting frame two by default.</summary>
    internal static string Save(CaptureSession session, string root, string label = Label,
        CaptureWriter? writer = null, long? selection = 2) =>
        (writer ?? new CaptureWriter()).ExportAsync(session, session.Frozen!.LastSegment.CaptureId,
            root, label, selection).GetAwaiter().GetResult();

    /// <summary>Exercises worker ownership, injected publication faults, format output, and capture completion.</summary>
    internal static void Run()
    {
        string root = Scratch();
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            using var session = Recording();
            var capture = session.Frozen!;
            var id = capture.LastSegment.CaptureId;
            Check(capture.Markers.Count == 4 && capture.Markers[3].Kind == MarkerKind.Hitch &&
                capture.Markers[3].Ticks == capture.TriggerTicks, "Hitch marker or trigger lost.");
            void Retryable()
            {
                Check(session.State == CaptureState.Frozen && ReferenceEquals(session.Frozen, capture), "Lost frozen data.");
                Check(!CaptureReader.Published(Path.Combine(root, "PerformanceAnalyzer", "Captures",
                    session.Id.ToString("N"))).Any(), "Premature publication.");
            }
            Throws<InvalidOperationException>(() => Save(session, root, writer: new CaptureWriter(enqueue: _ => false)));
            Throws<IOException>(() => Save(session, root, writer: new CaptureWriter(enqueue: _ => throw new IOException())));
            Throws<ArgumentOutOfRangeException>(() => Save(session, root, selection: 99));
            Retryable();

            WaitCallback? run = null;
            var held = new CaptureWriter(enqueue: work => { run = work; return true; });
            using var cancel = new CancellationTokenSource();
            var pending = held.ExportAsync(session, id, root, Label, cancellation: cancel.Token);
            Check(session.State == CaptureState.Writing && !session.Finish(id), "Premature queue release.");
            cancel.Cancel();
            run!(null);
            Throws<OperationCanceledException>(() => pending.GetAwaiter().GetResult());
            Retryable();

            foreach (string at in new[] { "write", "flush", "close", "cleanup" })
            {
                using var files = new FaultFiles(at);
                var error = Throws<Exception>(() => Save(session, root, writer: new CaptureWriter(files)));
                if (at == "cleanup")
                {
                    Check(error is AggregateException both && both.InnerExceptions.Count == 2 &&
                        both.InnerExceptions[0].Message == "full: write" && both.InnerExceptions[1] is IOException,
                        "Cleanup hid the write error.");
                }
                else Check(error is IOException && error.Message == "full: " + at, "Wrong failure point.");
                Check(files.Opened == 1 && files.Closed == 1 && files.Published == 0, "Stream ownership on fault.");
                Retryable();
            }

            foreach (string unsafeText in new[] { Environment.UserName, @"C:\Users\Private", "/home/player",
                "raw log\r\nmessage", "\t=1", "bad\0text" })
                Check(CaptureManifest.Create(capture, unsafeText, null).Scenario == "Unspecified", "Unsafe label.");
            foreach (char prefix in "=+-@")
            {
                string sample = Save(session, Path.Combine(root, ((int)prefix).ToString()), "  " + prefix + "42");
                Check(!File.Exists(Path.Combine(sample, "summary.csv")) &&
                    CaptureReader.Open(sample).Manifest.Scenario == "  " + prefix + "42",
                    "Scenario should remain literal in JSON.");
            }

            using var gate = new GateFiles();
            var task = new CaptureWriter(gate).ExportAsync(session, id, root, Label, 2);
            try
            {
                Check(gate.Entered.Wait(TimeSpan.FromSeconds(10)), "Worker never entered.");
                using var stopWaiting = new CancellationTokenSource();
                stopWaiting.Cancel();
                Throws<OperationCanceledException>(() => task.WaitAsync(stopWaiting.Token).GetAwaiter().GetResult());
                Throws<InvalidOperationException>(() => Save(session, root));
                Check(!session.Discard(id) && !session.Finish(id) && session.State == CaptureState.Writing,
                    "The caller released a live writer.");
            }
            finally { gate.Allow.Set(); }
            string saved = task.GetAwaiter().GetResult();
            Check(gate.Opened == 9 && gate.Closed == 9 && gate.Published == 1 && session.State == CaptureState.Frozen &&
                ReferenceEquals(capture, session.Frozen), "Writer did not close everything before rename.");
            using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(saved, "manifest.json")));
            var manifest = json.RootElement;
            Check(manifest.GetProperty("schema_version").GetString() == "2.0" &&
                manifest.GetProperty("capture_guid").GetGuid() == id &&
                manifest.GetProperty("sounding_version").GetString() == typeof(WriterFixture).Assembly.GetName().Version!.ToString() &&
                manifest.GetProperty("writer_assembly").GetString() == "Sounding.Tests" &&
                manifest.GetProperty("scenario").GetString() == Label &&
                manifest.GetProperty("segments")[1].GetProperty("frame_boundary").GetString() == "update_fallback" &&
                manifest.GetProperty("bepinex_plugin_ids").GetArrayLength() == 1 &&
                manifest.GetProperty("capabilities").GetProperty("providers").GetArrayLength() == 15, "Manifest lost identity, sources, or text.");
            var summary = manifest.GetProperty("summary");
            var ranks = manifest.GetProperty("percentiles");
            Check(summary.GetProperty("frames").GetInt32() == 2 && summary.GetProperty("total_ticks").GetInt64() == 603334 &&
                ranks.GetProperty("p50_ticks").GetInt64() == 103333 && ranks.GetProperty("p95_ticks").GetInt64() == 500001 &&
                ranks.GetProperty("p99_ticks").GetInt64() == 500001 && summary.GetProperty("max_ticks").GetInt64() == 500001 &&
                summary.GetProperty("over_60fps_budget").GetInt32() == 1 && summary.GetProperty("hitches").GetInt32() == 1,
                "Invalid retained summary or timing.");
            string frames = File.ReadAllText(Path.Combine(saved, "frames.csv"));
            Check(frames.Contains(",Playing,1.25,2,1.99999999999,") && frames.Contains(",NoSample,0,,") &&
                frames.Contains(",Paused,2.5,0,,"), "Decimal culture, missing reason, or valid zero was lost.");
            Check(session.Finish(id) && Directory.Exists(saved), "Finish removed the recording.");
            Console.WriteLine("PASS writer: 9 streams closed before one rename, invariant UTF-8, 4 formula prefixes, queue and wait cancellation, write/flush/close failures, cleanup failure, and retry");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            Directory.Delete(root, true);
        }
    }

    /// <summary>Selects a publication failure and tracks the lifecycle of the writer's output streams.</summary>
    private class FaultFiles(string failure) : PublicationFiles, IDisposable
    {
        internal int Opened, Closed, Published;
        private Stream? locked;
        /// <summary>Opens a new file and counts its closure even when the stream later reports a fault.</summary>
        internal override Stream Create(string path)
        {
            Opened++;
            return new FaultStream(path, failure, () => Closed++);
        }

        /// <summary>Checks that sibling staging is closed before moving it to an unoccupied final path.</summary>
        internal override void Publish(string partial, string final)
        {
            Check(Opened == Closed && !Directory.Exists(final) && Path.GetDirectoryName(partial) == Path.GetDirectoryName(final),
                "Wrong rename boundary.");
            Published++;
            base.Publish(partial, final);
        }

        /// <summary>Simulates a second failure during staging cleanup when requested.</summary>
        internal override void Cleanup(string partial)
        {
            if (failure == "cleanup")
            {
                locked = File.Open(Directory.GetFiles(partial).Single(), FileMode.Open, FileAccess.Read, FileShare.None);
                // Unix permits unlinking a locked file. Inject the same second failure there.
                if (!OperatingSystem.IsWindows()) throw new IOException("locked");
            }
            base.Cleanup(partial);
        }

        /// <summary>Releases the file handle retained to test cleanup failure.</summary>
        public virtual void Dispose() => locked?.Dispose();
    }

    /// <summary>Configures a file stream to fail at a selected write lifecycle stage.</summary>
    private sealed class FaultStream(string path, string failure, Action close)
        : FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)
    {
        /// <summary>Writes a short prefix before simulating a write failure.</summary>
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (failure is "write" or "cleanup")
            {
                base.Write(buffer[..Math.Min(buffer.Length, 17)]);
                throw new IOException("full: write");
            }
            base.Write(buffer);
        }

        /// <summary>Injects the flush failure before forwarding to the file stream.</summary>
        public override void Flush()
        {
            if (failure == "flush") throw new IOException("full: flush");
            base.Flush();
        }

        /// <summary>Closes the file and reports closure before optionally failing.</summary>
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            close();
            if (failure == "close") throw new IOException("full: close");
        }
    }

    /// <summary>Creates a fault-free publisher whose first file open can be held by the fixture.</summary>
    private sealed class GateFiles() : FaultFiles("")
    {
        internal readonly ManualResetEventSlim Entered = new(), Allow = new();
        /// <summary>Signals worker entry and waits for the fixture to allow file creation.</summary>
        internal override Stream Create(string path)
        {
            Entered.Set();
            Check(Allow.Wait(TimeSpan.FromSeconds(15)), "Writer was never released.");
            return base.Create(path);
        }

        /// <summary>Releases the worker coordination events and the underlying probe resources.</summary>
        public override void Dispose()
        {
            Entered.Dispose();
            Allow.Dispose();
            base.Dispose();
        }
    }
}
