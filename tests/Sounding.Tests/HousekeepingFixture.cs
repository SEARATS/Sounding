// Sounding · External Control housekeeping fixture
//
// Purpose
//   Exercise request-slot safety and cleanup against real files in temporary installations.
// Responsibilities
//   Check exact-file release, quarantine recognition and writer exclusion, reply conflicts,
//   retention boundaries and caps, and resumable cleanup. Fail if a protected or pending
//   entry is removed or an eligible backlog cannot make progress.
//   Check graceful protection without native operations on other platforms and exercise
//   handle-based move and delete when the Windows file API is available.
// Design references
//   Sections 13, 52, 56, 62, 71, and 72 of the development specification.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sounding;
using static WriterFixture;

internal static class HousekeepingFixture
{
    private static readonly ControlSettings Settings = new(true, []);

    /// <summary>Creates an owner and exercises platform-specific slot protection, cadence, and retention.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            using var session = new CaptureSession(new SessionClock());
            var snapshot = new ControlSnapshot(session, 1);
            byte[] handshake = snapshot.Encode(Settings, "0.9.0", "game", "unity");
            using var owner = new ControlDirectory(root);
            Check(owner.Publish(handshake) == ControlResult.Published, "No control owner.");
            string folder = Path.Combine(root, "Sounding", "Control");
            string slot = Path.Combine(folder, "request.json");
            var clock = DateTimeOffset.UtcNow;
            var request = new JsonObject
            {
                ["file_type"] = "sounding.external_control.request", ["schema_version"] = "1.0",
                ["command"] = "status", ["session_guid"] = session.Id, ["controller_guid"] = Guid.NewGuid(),
                ["sequence"] = 1, ["capture_guid"] = null, ["expected_state_revision"] = null,
                ["created_at"] = clock, ["expires_at"] = clock.AddSeconds(10), ["parameters"] = new JsonObject()
            };
            string malformed = request.ToJsonString();
            if (!OperatingSystem.IsWindows())
            {
                File.WriteAllText(slot, malformed);
                Check(owner.Poll() == null && owner.SlotNotice != null && File.ReadAllText(slot) == malformed,
                    "Moved a file without the required platform operations.");
                Console.WriteLine("PASS protected slot without Windows file operations. Native checks require the Windows player.");
                return;
            }

            var id = Guid.NewGuid();
            request["request_guid"] = id;
            string valid = request.ToJsonString();
            Schedule(root, handshake);
            Slot(owner, root, folder, malformed, valid, id);
            byte[] Reply(Guid key)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(valid.Replace(id.ToString(), key.ToString()));
                var parsed = ControlRequest.Parse(bytes, clock)!;
                return new ControlReply(parsed, snapshot, "Status.").Encode(Settings, "0.9.0", "game", "unity", 2, null, null);
            }
            Retention(owner, folder, handshake, Reply);
            Batches(owner, folder, handshake);
            Console.WriteLine("PASS exact slot release, quarantine safeguards, reply conflicts, retention, and bounded cleanup.");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Checks startup cleanup and the 15-minute boundary without a snapshot rewrite or repeated blocked-slot warnings.</summary>
    private static void Schedule(string root, byte[] handshake)
    {
        string installation = Directory.CreateDirectory(Path.Combine(root, "cadence")).FullName;
        string folder = Directory.CreateDirectory(Path.Combine(installation, "Sounding", "Control")).FullName;
        string orphan = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var session = new CaptureSession(new SessionClock());
        var logs = new List<string>();
        using var control = new ExternalControl(installation, Settings, "0.9.0", "game", "engine",
            _ => { }, logs.Add, clock: () => now);
        // Use a fixed wall clock for ages and drive cadence separately with unscaled ticks.
        void Seed()
        {
            File.WriteAllBytes(orphan, handshake);
            File.SetLastWriteTimeUtc(orphan, now.AddHours(-2).UtcDateTime);
        }
        void Tick(double time)
        {
            control.Tick(session, time);
            control.Complete(time);
        }
        Seed();
        Tick(0);
        Check(!File.Exists(orphan), "No housekeeping on initialization.");
        Seed();
        string slot = Path.Combine(folder, "request.json");
        File.WriteAllText(slot, "{");
        for (int i = 1; i < 900; i++) Tick(i);
        Check(File.Exists(orphan), "The aged temporary disappeared before the 15-minute pass.");
        Check(logs.Count == 1, $"Expected one blocked-slot warning before the maintenance pass, got {logs.Count}: {string.Join(" | ", logs)}");
        Check(control.Notice?.Contains("request.json", StringComparison.Ordinal) == true,
            $"Expected the blocked-slot notice to identify request.json, got {control.Notice ?? "no notice"}.");
        Tick(900);
        Check(!File.Exists(orphan) && File.ReadAllText(slot) == "{" && control.Attempts == 1,
            "The 15-minute pass missed an orphan, moved a protected file, or rewrote the snapshot.");
        File.Delete(slot);
        Tick(901);
        Check(control.Notice == null, "Corrective guidance outlasted the obstruction.");
    }

    /// <summary>Checks that only recognized malformed requests enter quarantine and that release leaves a byte-identical replacement intact.</summary>
    private static void Slot(ControlDirectory owner, string root, string folder, string malformed, string valid, Guid id)
    {
        string slot = Path.Combine(folder, "request.json");
        string evidence = Path.Combine(folder, "Quarantine");
        string badId = valid.Replace(id.ToString(), "invalid");
        foreach (string value in new[] { "{", "{}", malformed[..^1], "[]", malformed.Replace("request", "session"),
            malformed.Replace("\"1.0\"", "\"2.0\""), malformed.Replace("\"1.0\"", "\"1.10\""),
            malformed.Replace("schema_version", "version"), malformed.Replace("file_type", "filetype"),
            malformed.Insert(1, "\"schema_version\":\"2.0\","),
            """{"file_type":"sounding.external_control.request","schema_version":"1.0"}""" })
        {
            File.WriteAllText(slot, value);
            File.SetLastWriteTimeUtc(slot, DateTime.UtcNow.AddYears(-1));
            Check(owner.Poll() == null && owner.SlotNotice?.Contains("request.json") == true &&
                File.ReadAllText(slot) == value, "Moved an unrecognized, incompatible, or incomplete file.");
        }
        File.WriteAllText(slot, malformed);
        using (var other = new ControlDirectory(root))
        {
            Check(other.Poll() == null && File.Exists(slot), "Nonowner moved a request.");
            other.Maintain(DateTimeOffset.Now.AddYears(1), null);
        }
        using (File.Open(slot, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            Check(owner.Poll() == null && owner.SlotNotice != null && File.Exists(slot), "Moved an active write.");
        using (File.Open(slot, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(owner.Poll() == null && owner.SlotNotice != null && File.Exists(slot), "Moved a locked file.");
        Check(!Directory.Exists(evidence), "Quarantine created without eligible evidence.");

        File.SetLastWriteTimeUtc(slot, DateTime.UtcNow.AddYears(-1));
        Check(owner.Poll() == null && owner.SlotNotice == null && !File.Exists(slot), "Missing GUID did not free the slot.");
        string first = Directory.GetFiles(evidence).Single();
        Check(File.ReadAllText(first) == malformed, "Quarantine lost the inspected bytes.");
        File.WriteAllText(slot, badId);
        using (var inspected = new ControlFile(slot))
        {
            Check(Encoding.UTF8.GetString(inspected.Read()) == badId, "Inspected the wrong bytes.");
            Throws<IOException>(() => File.Move(slot, slot + ".moved"));
            Throws<IOException>(() => inspected.Move(first));
        }
        Check(File.ReadAllText(slot) == badId && File.ReadAllText(first) == malformed, "Collision lost evidence.");
        Check(owner.Poll() == null && owner.SlotNotice == null && !File.Exists(slot) &&
            Directory.GetFiles(evidence).Any(p => File.ReadAllText(p) == badId), "Invalid GUID did not enter quarantine.");

        foreach (string ordinary in new[] { valid.Replace("status", "unknown"), valid.Replace("\"parameters\":{}", "\"parameters\":1"),
            valid.Replace("1.0", "1.10").Insert(1, "\"extension\":true,"), valid })
        {
            File.WriteAllText(slot, ordinary);
            var parsed = owner.Poll();
            Check(parsed?.Request == id && owner.SlotNotice == null, "Quarantined an ordinary command or rejection.");
            owner.Release(parsed!);
        }

        File.WriteAllText(slot, valid);
        var original = owner.Poll()!;
        File.Move(slot, slot + ".original");
        File.WriteAllText(slot, valid);
        Throws<InvalidDataException>(() => owner.Release(original));
        Check(File.ReadAllText(slot) == valid, "Release removed a byte-identical replacement.");
        var next = owner.Poll()!;
        using (File.Open(slot, FileMode.Open, FileAccess.Read, FileShare.None))
            Throws<IOException>(() => owner.Release(next));
        owner.Release(next);
        Check(!File.Exists(slot), "Slot did not recover after the reader closed.");

        for (int i = 2; i < 33; i++)
        {
            File.WriteAllText(slot, badId);
            Check(owner.Poll() == null && owner.SlotNotice == null && !File.Exists(slot), "Did not preserve evidence.");
        }
        string unrelated = Path.Combine(evidence, "other.json");
        File.WriteAllText(unrelated, malformed);
        var all = Directory.GetFiles(evidence, "q-*.json").Order(StringComparer.Ordinal).ToArray();
        Check(all.Length == 33 && all.All(p => p.Length <= 240), "Unexpected quarantine names or file count.");
        owner.Maintain(DateTimeOffset.UtcNow, null);
        Check(!File.Exists(all[0]) && all.Skip(1).All(File.Exists), "Did not retain the newest 32 files.");
        long ticks = Convert.ToInt64(Path.GetFileName(all[1]).Substring(2, 16), 16);
        var deadline = new DateTimeOffset(ticks, TimeSpan.Zero).AddDays(7);
        File.WriteAllText(all[^2], valid);
        File.WriteAllText(all[^1], malformed.Replace("1.0", "2.0"));
        owner.Maintain(deadline.AddTicks(-1), null);
        Check(File.Exists(all[1]), "Quarantine expired too soon.");
        owner.Maintain(deadline, null);
        Check(!File.Exists(all[1]), "Quarantine missed its seven-day boundary.");
        owner.Maintain(deadline.AddDays(1), null);
        Check(File.Exists(unrelated) && File.Exists(all[^2]) && File.Exists(all[^1]), "Deleted replaced or unrelated evidence.");
        Console.WriteLine("  Missing and invalid GUIDs, writer exclusion, collision, replacement, 33rd file, and seven-day cutoff.");
    }

    /// <summary>Checks response conflicts, exact file age and count limits, and protection for pending, open, and unrelated files.</summary>
    private static void Retention(ControlDirectory owner, string folder, byte[] handshake, Func<Guid, byte[]> encode)
    {
        string responses = Path.Combine(folder, "Responses");
        string PathOf(Guid id) => Path.Combine(responses, id + ".json");
        var id = Guid.NewGuid();
        byte[] reply = encode(id);
        Check(owner.ReadReply(id) == null, "Found a reply before publication.");
        owner.Reply(id, reply);
        owner.Reply(id, reply);
        Throws<InvalidDataException>(() => owner.Reply(id, [1, 2, 3]));
        Check(owner.ReadReply(id)!.SequenceEqual(reply), "Reply conflict overwrote evidence.");
        File.Delete(PathOf(id));
        var now = DateTimeOffset.UtcNow;
        string Write(string file, byte[] bytes, TimeSpan age)
        {
            File.WriteAllBytes(file, bytes);
            File.SetLastWriteTimeUtc(file, (now - age).UtcDateTime);
            return file;
        }
        string Temp(string directory) => Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        var hour = TimeSpan.FromHours(1);
        var day = TimeSpan.FromDays(1);
        string staleSnapshot = Write(Temp(folder), handshake, hour);
        string staleReply = Write(Temp(responses), reply, hour);
        string held = Write(Temp(folder), handshake, day);
        string[] protectedFiles =
        [
            Write(Temp(folder), [1], day), Write(Temp(responses), [1], day),
            Write(Path.Combine(folder, "notes.tmp"), handshake, day), Write(PathOf(Guid.NewGuid()), reply, day),
            Write(Temp(folder), Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(handshake).Replace("\"1.0\"", "\"1.10\"")), day),
            Write(Path.Combine(folder, "capture.zip"), reply, day)
        ];
        string pending = Write(PathOf(id), reply, day);
        using (File.Open(held, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            owner.Maintain(now.AddTicks(-1), id);
            Check(File.Exists(staleSnapshot) && File.Exists(staleReply) && File.Exists(pending), "Cleanup began too soon.");
            owner.Maintain(now, id);
            Check(!File.Exists(staleSnapshot) && !File.Exists(staleReply) && File.Exists(held) && File.Exists(pending),
                "Wrong one-hour threshold, expired an active writer, or deleted a pending reply.");
        }
        owner.Maintain(now, null);
        Check(!File.Exists(held) && !File.Exists(pending) && protectedFiles.All(File.Exists),
            "Wrong 24-hour threshold or removal of protected data.");
        var fresh = new List<string>();
        for (int i = 0; i < 257; i++)
        {
            var key = Guid.NewGuid();
            fresh.Add(Write(PathOf(key), encode(key), TimeSpan.FromSeconds(257 - i)));
        }
        owner.Maintain(now, null);
        Check(!File.Exists(fresh[0]) && fresh.Skip(1).All(File.Exists) && protectedFiles.All(File.Exists),
            "Did not evict only the oldest eligible response.");
        Console.WriteLine("  Reply conflicts, active and unknown files, pending responses, one and 24 hours, and the 257th reply.");
    }

    /// <summary>Checks that cleanup yields during a 1,025-file backlog and resumes on the next pass.</summary>
    private static void Batches(ControlDirectory owner, string folder, byte[] handshake)
    {
        var files = new List<string>();
        for (int i = 0; i < 1025; i++)
        {
            string file = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllBytes(file, handshake);
            files.Add(file);
        }
        var now = DateTimeOffset.UtcNow.AddHours(2);
        owner.Maintain(now, null);
        int remaining = files.Count(File.Exists);
        Check(remaining is > 0 and < 1025, "An oversized directory received no work or an unbounded pass.");
        owner.Maintain(now.AddMinutes(15), null);
        Check(!files.Any(File.Exists), "Later entries starved.");
        Console.WriteLine($"  1,025 eligible temporaries, {remaining} deferred after the bounded pass, and zero after the next pass.");
    }
}
