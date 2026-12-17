// Sounding · Annotation storage tests
//
// Purpose
//   Detect divergent drafts, overwritten edits, and accidental changes to recorded evidence.
// Responsibilities
//   Exercise shared siblings, interrupted writes, competing editors, schema limits, and path limits.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sounding;
using static WriterFixture;

// Use real files so competing writers and interrupted saves exercise the same
// filesystem operations as the game. The renamed ZIP and extracted folder must
// share one set of edits while retaining every original byte.
internal sealed class AnnotationStorageFixture
{
    private const string Reference = "S0071-C0001", Phase = "P0001";
    private const string AnnotationName = Reference + ".annotations.json";
    private const string Label = "Révision, 東京";
    private readonly string root, zip, directory, path;
    private readonly Guid session, capture;

    /// <summary>Tracks both recording representations and the identity expected in their shared annotations.</summary>
    private AnnotationStorageFixture(string root, string published, Guid session, Guid capture)
    {
        this.root = root;
        this.session = session;
        this.capture = capture;
        string parent = Path.GetDirectoryName(published)!;
        ZipFile.ExtractToDirectory(published, parent);
        directory = Path.Combine(parent, Reference + "_Extracted");
        Directory.Move(Path.Combine(parent, Reference), directory);
        zip = Path.Combine(parent, Reference + "_Renamed.zip");
        File.Move(published, zip);
        path = Path.Combine(parent, AnnotationName);
    }

    /// <summary>Builds isolated recording copies and exercises publication, conflicts, and malformed evidence.</summary>
    internal static void Run()
    {
        string root = Scratch();
        try
        {
            long now = 0;
            using var recording = new CaptureSession(new SessionClock(() => now, 1_000, DateTimeOffset.UnixEpoch),
                reserve: () => new SessionAllocation(71, null)) { InstallationRoot = root };
            recording.StartCapture(RecordingMode.Continuous);
            Guid capture = recording.CaptureId!.Value;
            Check(recording.MarkPhase(null, capture, PhaseAction.Begin, null, "Original", "Baseline", "Opening",
                out var phase, out _) == null && phase.Id == Phase, "Could not record an annotatable phase.");
            recording.History!.RecordFrame(now, now += 20);
            Check(recording.MarkPhase(null, capture, PhaseAction.End, Phase, null, null, "Closing", out _, out _) == null &&
                recording.Stop(), "Could not freeze the annotation source.");
            var draft = new AnnotationBook(recording.Id, capture, Reference);
            draft.Set(Phase, "label", Label);
            draft.Set(Phase, "category", "Investigation");
            draft.Set(Phase, "note", "Entrée");
            draft.Set(Phase, "closing", "Sortie");
            draft.Set("", "note", "Review the first pass.");
            Check(draft.Dirty && !Directory.EnumerateFiles(root, "*.annotations.json", SearchOption.AllDirectories).Any(),
                "A frozen draft did not remain in memory.");

            var fixture = new AnnotationStorageFixture(root, Save(recording, root, selection: null), recording.Id, capture);
            byte[] originalZip = File.ReadAllBytes(fixture.zip);
            var originals = Directory.GetFiles(fixture.directory).ToDictionary(file => file, File.ReadAllBytes);
            fixture.RoundTrip(draft);
            fixture.CompetingRevisions();
            fixture.FirstSaveRace();
            fixture.UnreadableAndFutureFiles();
            fixture.AmbiguousSources();
            fixture.PathBudget();
            fixture.BookmarkLimit();
            Check(Directory.GetFiles(fixture.directory).Length == originals.Count &&
                originalZip.SequenceEqual(File.ReadAllBytes(fixture.zip)) &&
                originals.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))) &&
                FinalIntegrity.Verify(fixture.zip) && FinalIntegrity.Verify(fixture.directory),
                "Annotation work changed original files or their checksums.");
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS annotation storage, shared identity, recovery, concurrent revisions, compatibility, and path budget");
    }

    /// <summary>Opens the draft with the fixture's expected GUIDs and recording reference.</summary>
    private AnnotationBook Load(string final) => AnnotationBook.Load(final, session, capture, Reference);

    /// <summary>Checks shared edits, individual restoration, and timestamps through ZIP and directory reads.</summary>
    private void RoundTrip(AnnotationBook draft)
    {
        var empty = Load(zip);
        Check(!empty.Dirty && empty.Get(Phase, "label") == null && !File.Exists(path),
            "Loading a recording without annotations created a sidecar or an edit.");
        SaveAfterInterruption(zip, draft, null, null);
        byte[] first = File.ReadAllBytes(path);
        var initial = JsonSerializer.Deserialize<JsonElement>(first);
        var created = initial.GetProperty("created_utc").GetDateTimeOffset();
        Check(initial.GetProperty("schema_version").GetString() == "1.0" &&
            initial.GetProperty("session_guid").GetGuid() == session &&
            initial.GetProperty("capture_guid").GetGuid() == capture &&
            initial.GetProperty("capture_ref").GetString() == Reference &&
            initial.GetProperty("modified_utc").GetDateTimeOffset() >= created,
            "The sidecar did not identify its schema, recording, and timestamps.");

        var reopened = Load(directory);
        Check(!reopened.Dirty && reopened.Get(Phase, "label") == Label &&
            reopened.Get(Phase, "category") == "Investigation" && reopened.Get(Phase, "note") == "Entrée" &&
            reopened.Get(Phase, "closing") == "Sortie" && reopened.Get("", "note") == "Review the first pass.",
            "The renamed extraction did not share the ZIP's Unicode edits.");
        reopened.Set(Phase, "category", null);
        SaveAfterInterruption(directory, reopened, first, Label);
        var restored = Load(zip);
        Check(!restored.Dirty && restored.Get(Phase, "category") == null && restored.Get(Phase, "label") == Label &&
            restored.Get(Phase, "note") == "Entrée" &&
            Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.annotations.json").Single() == path,
            "Restoring one field changed unrelated edits or produced separate sidecars for matching copies.");
        var updated = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(path));
        Check(updated.GetProperty("created_utc").GetDateTimeOffset() == created &&
            updated.GetProperty("modified_utc").GetDateTimeOffset() >= initial.GetProperty("modified_utc").GetDateTimeOffset(),
            "Replacing the annotations changed creation time or moved modification time backward.");
    }

    /// <summary>Preserves an interrupted stage and verifies that the unchanged draft can later be retried.</summary>
    private void SaveAfterInterruption(string final, AnnotationBook draft, byte[]? committed, string? committedLabel)
    {
        string stage = Path.Combine(Path.GetDirectoryName(path)!, Reference + ".notes.tmp");
        const string incomplete = "{\"schema_version\":\"1.0\",";
        File.WriteAllText(stage, incomplete);
        Check(Load(final).Get(Phase, "label") == committedLabel, "An incomplete stage became visible to a reader.");
        Rejected(() => draft.Save(final), "A writer reused an interrupted stage.");
        Check(draft.Dirty && File.ReadAllText(stage) == incomplete &&
            (committed == null ? !File.Exists(path) : committed.SequenceEqual(File.ReadAllBytes(path))),
            "A failed save lost the draft, the partial stage, or the last committed revision.");
        File.Move(stage, stage + ".recovered");
        draft.Save(final);
        Check(!draft.Dirty, "The same draft could not be retried after preserving the incomplete stage.");
        File.Delete(stage + ".recovered");
    }

    /// <summary>Requires a stale editor to preserve both the newer revision and its own changes.</summary>
    private void CompetingRevisions()
    {
        var first = Load(zip);
        var stale = Load(directory);
        first.Set(Phase, "label", "First editor");
        stale.Set("", "note", "An unrelated draft");
        first.Save(zip);
        byte[] winning = File.ReadAllBytes(path);
        Rejected(() => stale.Save(directory), "A stale editor overwrote an unrelated change.");
        Check(stale.Dirty && stale.Get("", "note") == "An unrelated draft" && winning.SequenceEqual(File.ReadAllBytes(path)),
            "Rejecting a conflicting revision changed saved evidence or discarded unsaved edits.");

        var refreshed = Load(directory);
        refreshed.Set("", "note", stale.Get("", "note"));
        refreshed.Save(directory);
        var result = Load(zip);
        Check(result.Get(Phase, "label") == "First editor" && result.Get("", "note") == "An unrelated draft",
            "Reloading and reapplying the draft lost the winning edit.");
    }

    /// <summary>Checks that competing first publications cannot silently replace each other.</summary>
    private void FirstSaveRace()
    {
        string final = CopyZip(Path.Combine(root, "race"));
        var books = new[] { Load(final), Load(final) };
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = books.Select((book, index) =>
        {
            book.Set(Phase, "label", "Writer " + index);
            return Task.Run(async () =>
            {
                await start.Task;
                try { book.Save(final); return true; }
                catch (Exception error) when (StorageFailure(error)) { return false; }
            });
        }).ToArray();
        start.SetResult();
        bool[] saved = Task.WhenAll(attempts).GetAwaiter().GetResult();
        Check(saved.Count(result => result) == 1, "Concurrent first saves did not elect exactly one publisher.");
        int winner = Array.IndexOf(saved, true);
        int loser = 1 - winner;
        Rejected(() => books[loser].Save(final), "A stale first writer replaced the published sidecar on retry.");
        Check(!books[winner].Dirty && books[loser].Dirty && books[loser].Get(Phase, "label") == "Writer " + loser &&
            Load(final).Get(Phase, "label") == "Writer " + winner, "The first-save race lost a draft or changed the winner.");
    }

    /// <summary>Checks rejection of damaged data and preservation of newer annotation fields.</summary>
    private void UnreadableAndFutureFiles()
    {
        byte[] original = File.ReadAllBytes(path);
        var draft = Load(zip);
        draft.Set(Phase, "label", "Pending");
        byte[] Edit(string field, string value)
        {
            var json = JsonNode.Parse(original)!.AsObject();
            json[field] = value;
            return JsonSerializer.SerializeToUtf8Bytes(json);
        }
        foreach (var (bytes, description) in new[]
        {
            ("{"u8.ToArray(), "malformed JSON"), (Edit("overrides", "damaged"), "damaged overrides"),
            (Edit("schema_version", "2.0"), "an incompatible schema"),
            (Edit("session_guid", Guid.NewGuid().ToString("D")), "a different session GUID"),
            (Edit("capture_guid", Guid.NewGuid().ToString("D")), "a different capture GUID"),
            (Edit("capture_ref", "S0071-C0002"), "a different capture reference")
        })
        {
            File.WriteAllBytes(path, bytes);
            Rejected(() => Load(directory), "Loaded " + description + ".");
            Rejected(() => draft.Save(zip), "Overwrote " + description + ".");
            Check(draft.Dirty && bytes.SequenceEqual(File.ReadAllBytes(path)) && CaptureReader.Open(zip).Phases.Count == 1,
                "An unusable sidecar changed evidence, lost the draft, or blocked reading the original.");
        }

        var future = JsonNode.Parse(Edit("schema_version", "1.10"))!.AsObject();
        future["future_field"] = new JsonObject { ["keep"] = true };
        byte[] futureRevision = JsonSerializer.SerializeToUtf8Bytes(future);
        File.WriteAllBytes(path, futureRevision);
        var loaded = Load(directory);
        Check(loaded.Get(Phase, "label") == "First editor" && !loaded.Dirty, "A compatible minor lost a known edit.");
        loaded.Set(Phase, "label", "New draft");
        Rejected(() => loaded.Save(directory), "Rewrote an annotation with unknown future fields.");
        Check(loaded.Dirty && futureRevision.SequenceEqual(File.ReadAllBytes(path)), "A future revision or pending edit was lost.");
        File.WriteAllBytes(path, original);
    }

    /// <summary>Requires a single unambiguous recording identity and annotation source.</summary>
    private void AmbiguousSources()
    {
        string parent = Path.GetDirectoryName(path)!;
        byte[] committed = File.ReadAllBytes(path);
        var draft = Load(zip);
        draft.Set(Phase, "label", "Pending");
        string duplicate = Path.Combine(parent, Reference + "_Duplicate.annotations.json");
        File.Copy(path, duplicate);
        Rejected(() => Load(directory), "Selected one of two annotation sources silently.");
        Rejected(() => draft.Save(zip), "Saved over a capture with two annotation sources.");
        Check(committed.SequenceEqual(File.ReadAllBytes(duplicate)), "Duplicate evidence was changed or deleted.");
        File.Delete(duplicate);

        // Import real recording files with the same short reference and exactly one different GUID.
        foreach (string field in new[] { "session_guid", "capture_guid" })
        {
            string imported = Directory.CreateDirectory(Path.Combine(parent, Reference + "_Imported")).FullName;
            foreach (string file in Directory.GetFiles(directory)) File.Copy(file, Path.Combine(imported, Path.GetFileName(file)));
            string inventory = Path.Combine(imported, "checksums.sha256");
            var checksums = File.ReadAllLines(inventory);
            Guid other = Guid.NewGuid();
            foreach (string name in new[] { "manifest.json", "capabilities.json" })
            {
                string file = Path.Combine(imported, name);
                var json = JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
                json[field] = other.ToString("D");
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(json);
                File.WriteAllBytes(file, bytes);
                string suffix = "  " + name;
                checksums = checksums.Select(line => line.EndsWith(suffix, StringComparison.Ordinal)
                    ? Convert.ToHexStringLower(SHA256.HashData(bytes)) + suffix : line).ToArray();
            }
            File.WriteAllLines(inventory, checksums);
            Check(FinalIntegrity.Verify(imported) && RecordingLibrary.List(parent, Reference) is [var a, var b] &&
                a.Ambiguous && b.Ambiguous && a.Problem == null && b.Problem == null,
                "The imported recording did not establish an independent, valid identity.");
            Rejected(() => Load(zip), "Applied annotations with an ambiguous short reference and divergent " + field + ".");
            Rejected(() => draft.Save(zip), "Saved annotations with an ambiguous short reference and divergent " + field + ".");
            Directory.Delete(imported, true);
        }
        Check(draft.Dirty && committed.SequenceEqual(File.ReadAllBytes(path)), "Conflict handling changed pending edits or saved evidence.");
    }

    /// <summary>Exercises the publication path limit for the final and temporary names.</summary>
    private void PathBudget()
    {
        int padding = 240 - Path.Combine(root, "x", AnnotationName).Length;
        string atLimit = CopyZip(Path.Combine(root, new string('x', padding + 1)));
        string pastLimit = CopyZip(Path.Combine(root, new string('x', padding + 2)));
        string allowed = Path.Combine(Path.GetDirectoryName(atLimit)!, AnnotationName);
        string refused = Path.Combine(Path.GetDirectoryName(pastLimit)!, AnnotationName);
        Check(allowed.Length == 240 && refused.Length == 241, "The fixture missed the annotation path boundary.");
        var fitting = Load(atLimit);
        fitting.Set(Phase, "label", "At the limit");
        fitting.Save(atLimit);
        var tooLong = Load(pastLimit);
        tooLong.Set(Phase, "label", "Past the limit");
        Rejected(() => tooLong.Save(pastLimit), "Generated an annotation path exceeding the portability budget.");
        Check(tooLong.Dirty && Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(pastLimit)!).Single() == pastLimit,
            "An over-budget save lost the draft or left generated paths on disk.");
        File.Copy(allowed, refused);
        Check(Load(pastLimit).Get(Phase, "label") == "At the limit", "The generation budget blocked reading existing annotations.");
    }

    // Fill the independent bookmark budget, then charge only the bytes written
    // by the first save. Editing, a no-op save, and reopening must add none.
    /// <summary>Checks the independent limit on retrospective additions.</summary>
    private void BookmarkLimit()
    {
        var final = CopyZip(Path.Combine(root, "capacity"));
        long before = WriteBudget.FinalBytes;
        var book = Load(final);
        for (int i = 1; i <= 512; i++)
        {
            var id = book.Add(null, 0, "Review", "General", "");
            book.Set(id, "note", new string('x', 256));
            Check(id == $"A{i:D4}", "Retrospective IDs must be independent and continuous.");
        }
        Rejected(() => book.Add(null, 0, "Overflow", "", ""), "Allowed a 513th retrospective bookmark.");
        Check(WriteBudget.FinalBytes == before, "Draft changes wrote to storage.");
        book.Save(final);
        var size = new FileInfo(Path.Combine(Path.GetDirectoryName(final)!, AnnotationName)).Length;
        book.Save(final);
        var reopened = Load(final);
        Check(reopened.Additions.Count == 512 && reopened.Get("A0512", "note")?.Length == 256 &&
            WriteBudget.FinalBytes - before == size && size > 0, "Bookmark capacity or write accounting changed.");
        Console.WriteLine($"  512 retrospective bookmarks, {size} paced bytes, one save, and zero repeat bytes.");
    }

    /// <summary>Copies the ZIP to an isolated parent for a storage test.</summary>
    private string CopyZip(string parent)
    {
        Directory.CreateDirectory(parent);
        string final = Path.Combine(parent, Path.GetFileName(zip));
        File.Copy(zip, final);
        return final;
    }

    /// <summary>Recognizes the expected classes of storage refusal.</summary>
    private static bool StorageFailure(Exception error) => error is IOException or InvalidDataException or
        NotSupportedException or UnauthorizedAccessException or JsonException;

    /// <summary>Fails when a storage operation succeeds despite a required refusal.</summary>
    private static void Rejected(Action operation, string message)
    {
        try { operation(); }
        catch (Exception error) when (StorageFailure(error)) { return; }
        throw new InvalidDataException(message);
    }
}
