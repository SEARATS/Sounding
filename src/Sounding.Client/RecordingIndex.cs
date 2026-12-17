// Sounding · On-demand recording discovery
//
// Purpose
//   List published data without changing the recorder or certifying a complete recording.
// Responsibilities
//   Bound traversal to the known layouts, merge copies by both GUIDs, and retain damage alongside recovery choices.
// Design references
//   Sections 32–35, 87, 114, and 148.

using System.Globalization;

namespace Sounding.Client;

internal sealed class StoredCapture
{
    internal RecordingPart[] Parts { get; }
    internal RecordingPart Preferred => Parts[0];
    internal RecordingPart Identity { get; }
    internal bool Conflict { get; }
    internal bool Annotated { get; private set; }
    internal bool Ambiguous { get; set; }
    internal string Outcome { get; private set; }
    internal RecordingOutcome? Terminal { get; private set; }
    internal string Availability => Conflict ? "damaged" : Preferred.Problem ??
        (Preferred.Sequence.HasValue ? "checkpoint-only" : "final");
    internal bool Final => Preferred.Sequence == null;
    internal int Checkpoints => Parts.Where(p => p.Sequence != null && p.Problem == null).Select(p => p.Sequence).Distinct().Count();
    internal double? Duration => Terminal?.CutoffTicks is long end
        ? (double)((decimal)end - Terminal.StartTicks) / Terminal.Frequency : Identity.Seconds;
    internal bool Partial => !Final && Terminal?.CutoffTicks == null;
    internal string Session => Identity.SessionRef ?? Legacy(Identity.SessionId);
    internal string Reference => Identity.CaptureRef ?? Legacy(Identity.CaptureId);
    internal DateTimeOffset? Start => Terminal?.CaptureStartLocal ?? Identity.Started;
    internal DateTimeOffset? SessionStart => Terminal?.SessionStartLocal ?? Identity.SessionTime;

    /// <summary>Uses a visibly non-sequential label for data without a numbered identity.</summary>
    private static string Legacy(Guid? id) => id is Guid guid ? "Legacy " + guid.ToString("N")[..8] : "Unavailable";

    /// <summary>Orders finals ahead of checkpoints even after damage, and reads only authoritative outcome metadata.</summary>
    internal StoredCapture(IEnumerable<RecordingPart> group, List<string> warnings)
    {
        Parts = group.OrderBy(p => p.Sequence.HasValue).ThenByDescending(p => p.Sequence)
            .ThenByDescending(p => p.Zip).ThenBy(p => p.Path, StringComparer.Ordinal).ToArray();
        // Readable metadata can identify a damaged preferred final. Keep the selected path
        // separate so the caller must explicitly request recovery from a checkpoint.
        Identity = Parts.FirstOrDefault(p => p.Problem == null) ?? Preferred;
        var data = Identity;
        Conflict = Parts.Where(p => p.Problem == null).GroupBy(p => p.Sequence).Any(copies =>
            copies.Select(p => p.Inventory ?? p.Metadata.GetRawText()).Distinct().Skip(1).Any()) ||
            Parts.Where(p => p.Problem == null).Any(p => p.CaptureRef != data.CaptureRef ||
                p.Count("start_ticks") != data.Count("start_ticks") || p.SessionTime != data.SessionTime);
        if (Conflict) warnings.Add("Conflicting copies of " + Reference + ". Use --path to select one source.");
        Outcome = data.Text("outcome") switch
        {
            "completed" or "cancelled" or "discarded" or "interrupted" => data.Text("outcome")!,
            _ => data.Legacy && data.Problem == null ? "completed" : "unknown"
        };
        if (data.CaptureRef == null || data.Problem != null) return;
        foreach (var folder in Parts.Select(p => p.SessionFolder).Distinct())
        {
            try
            {
                Annotated |= AnnotationBook.Present(Path.Combine(folder, Reference), Reference);
                string path = Path.Combine(folder, Reference + ".outcome.json");
                if (!File.Exists(path)) continue;
                var evidence = RecordingOutcome.Read(path);
                if (evidence.SessionId != data.SessionId || evidence.CaptureId != data.CaptureId ||
                    evidence.CaptureRef != data.CaptureRef || evidence.Frequency != data.Frequency ||
                    evidence.StartTicks != data.Count("start_ticks") || evidence.OriginTicks != data.Count("origin_ticks") ||
                    evidence.UtcAnchor != data.SessionTime || (data.Sequence == null ? evidence.CutoffTicks != data.Cutoff :
                    evidence.CutoffTicks < data.Cutoff || evidence.LastCheckpoint == null || evidence.LastCheckpoint < data.Sequence) ||
                    Terminal != null && (evidence.Outcome != Terminal.Outcome || evidence.CutoffTicks != Terminal.CutoffTicks))
                    throw new InvalidDataException();
                Terminal = evidence;
                if (data.Sequence.HasValue || evidence.Outcome == "discarded") Outcome = evidence.Outcome;
            }
            catch (Exception error) when (RecordingPart.Expected(error))
            {
                warnings.Add("Cannot confirm supplementary evidence for " + Reference + ". Check identities and access.");
            }
        }
    }
}

internal sealed class RecordingIndex
{
    internal List<string> Warnings { get; } = [];
    internal StoredCapture[] Captures { get; private set; } = [];
    internal bool Complete { get; private set; } = true;
    private readonly List<RecordingPart> parts = [];
    private readonly HashSet<string> visited = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly HashSet<string> unpublished = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Records known unpublished targets separately from ordinary empty listings.</summary>
    internal bool Unpublished(string? reference) => reference != null && unpublished.Contains(reference);

    /// <summary>Distinguishes missing publications from permission and storage failures.</summary>
    private static bool ContainsManifest(string folder)
    {
        try { return !File.GetAttributes(Path.Combine(folder, "manifest.json")).HasFlag(FileAttributes.Directory); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    /// <summary>Skips dot-prefixed names and names ending in .partial, .tmp, or .partial.zip.</summary>
    private static bool Stage(string name) => name.StartsWith('.') || name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".partial.zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>Indexes an explicit path or scans the requested or known libraries, skipping linked entries during enumeration.</summary>
    internal static RecordingIndex Read(Installation? game, string? root, string? path, CancellationToken token)
    {
        var index = new RecordingIndex();
        if (path != null)
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var attributes = File.GetAttributes(full);
            if (Stage(Path.GetFileName(full))) throw new ClientException("no_published_data", "Select a completed recording.");
            string name = Path.GetFileName(full);
            if (attributes.HasFlag(FileAttributes.Directory) && !ContainsManifest(full) &&
                !ContainsManifest(Path.Combine(full, name)) &&
                (!CheckpointDestination.TryParseFinal(name, out _) && !CaptureDirectory.TryParse(name, out _, out _) &&
                 !long.TryParse(name, out _) || !Directory.EnumerateFileSystemEntries(full).Any(p => !Stage(Path.GetFileName(p)))))
                throw new ClientException("no_published_data", "The directory has no published recording.");
            index.Add(full, "path");
        }
        else if (root != null) index.Scan(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), "root", 0, token, true);
        else
        {
            var loader = Path.Combine(game!.GameDirectory, "BepInEx");
            index.Scan(Path.Combine(loader, "Sounding", "Captures"), "default", 0, token);
            index.Scan(Path.Combine(loader, "PerformanceAnalyzer", "Captures"), "legacy", 0, token);
            index.Scan(Path.Combine(game.GameDirectory, "PerformanceAnalyzer", "Captures"), "legacy", 0, token);
        }
        index.Combine();
        return index;
    }

    /// <summary>Enumerates only library, session, and checkpoint-container levels, preserving partial results after a failure.</summary>
    private void Scan(string folder, string location, int level, CancellationToken token, bool required = false)
    {
        if (!visited.Add(folder)) return;
        try
        {
            if ((File.GetAttributes(folder) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new IOException("Expected an accessible library directory.");
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                string name = entry.Name;
                if (Stage(name)) continue;
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    Incomplete("Skipped a linked entry in the " + location + " library.");
                    continue;
                }
                if (entry is FileInfo)
                {
                    if (level != 2 && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) Add(entry.FullName, location);
                    continue;
                }
                if (level == 2)
                {
                    if (long.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out long sequence) && sequence > 0 &&
                        sequence.ToString("D4", CultureInfo.InvariantCulture) == name) Add(entry.FullName, location, sequence);
                    continue;
                }
                if (name.EndsWith(".checkpoints", StringComparison.Ordinal))
                {
                    unpublished.Add(name[..^12]);
                    Scan(entry.FullName, location, 2, token);
                }
                else if (CheckpointDestination.TryParseFinal(name, out _) ||
                    level == 1 && CaptureDirectory.TryParse(name, out _, out _) || File.Exists(Path.Combine(entry.FullName, "manifest.json")))
                    Add(entry.FullName, location);
                else if (level == 0)
                {
                    unpublished.Add(name.Split('_')[0]);
                    Scan(entry.FullName, location, 1, token);
                }
            }
        }
        catch (Exception e) when (!required && e is FileNotFoundException or DirectoryNotFoundException && level == 0) { }
        catch (Exception e) when (!required && RecordingPart.Expected(e))
        {
            Incomplete("Could not read part of the " + location + " library. Check permissions and path casing.");
        }
    }

    /// <summary>Marks a partial listing without disclosing native paths.</summary>
    private void Incomplete(string message)
    {
        Complete = false;
        Warnings.Add(message);
    }

    /// <summary>Retains a failed source to prevent a damaged final being mistaken for an absent final.</summary>
    private void Add(string path, string location, long? sequence = null)
    {
        if (location != "path" && Directory.Exists(path))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(path).Any(p => !Stage(Path.GetFileName(p))))
                {
                    if (CheckpointDestination.TryParseFinal(Path.GetFileName(path), out var reference)) unpublished.Add(reference);
                    return;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Let the reader preserve the native failure for a subsequent Validate request.
            }
        }
        var part = new RecordingPart(path, location) { Sequence = sequence };
        part.Read();
        if (part.Notice != null) Warnings.Add(part.Notice);
        if (part.Problem != null) Incomplete("A recording is " + part.Problem + ". Use --path and validate to check it.");
        parts.Add(part);
    }

    /// <summary>Associates an unreadable copy only with a unique same-folder match. Never merges distinct known GUIDs.</summary>
    private void Combine()
    {
        var known = parts.Where(p => p.CaptureId.HasValue && p.SessionId.HasValue).ToLookup(p => p.SessionFolder);
        foreach (var failed in parts.Where(p => !p.CaptureId.HasValue || !p.SessionId.HasValue))
        {
            var ids = known[failed.SessionFolder].Where(p => p.Stem == failed.Stem ||
                failed.CaptureRef != null && p.CaptureRef == failed.CaptureRef)
                .Select(p => (p.SessionId, p.CaptureId)).Distinct().Take(2).ToArray();
            if (ids.Length == 1) (failed.SessionId, failed.CaptureId) = ids[0];
        }
        Captures = parts.GroupBy(p => (p.SessionId, p.CaptureId, Unknown: p.CaptureId == null ? p.Path : null))
            .Select(group => new StoredCapture(group, Warnings))
            .OrderByDescending(c => c.Start).ThenByDescending(c => Number(c.Session)).ThenByDescending(c => Number(c.Reference))
            .ThenBy(c => c.Identity.CaptureId).ToArray();
        if (Captures.Any(c => c.Start.HasValue && !c.Identity.LocalKnown && c.Terminal == null))
            Warnings.Add("Original local offset unavailable for some entries. Their times and calendar filters use UTC.");
        foreach (var group in Captures.GroupBy(c => c.Session))
            if (group.Select(c => c.Identity.SessionId).Distinct().Skip(1).Any()) Mark(group);
        foreach (var group in Captures.GroupBy(c => c.Reference))
            if (group.Count() > 1) Mark(group);

        void Mark(IEnumerable<StoredCapture> matches)
        {
            foreach (var item in matches) item.Ambiguous = true;
            Warnings.Add("A reference has multiple identities. Select a full GUID or use --path.");
        }
    }

    /// <summary>Compares sequential references numerically beyond four digits.</summary>
    internal static long Number(string reference) =>
        long.TryParse(reference[(Math.Max(reference.LastIndexOf('S'), reference.LastIndexOf('C')) + 1)..],
            NumberStyles.None, CultureInfo.InvariantCulture, out long number) ? number : 0;
}
