// Sounding · Read-only recording selection
//
// Purpose
//   Pin a published identity once without granting any live recorder authority.
// Responsibilities
//   Normalize short references, match unambiguous GUID prefixes, and resolve recorded sequences and times.
// Design references
//   Sections 33, 36, 39, 87, and 148.

using System.Globalization;
using System.Text.RegularExpressions;

namespace Sounding.Client;

/// <summary>Selectors for saved recordings. These are never accepted as authorization for a recorder mutation.</summary>
public sealed class RecordingSelection
{
    internal string? Session { get; }
    internal string? Capture { get; }
    internal string? Checkpoint { get; }
    internal string? Phase { get; }
    internal bool Live => Session == "current" || Capture == "current";

    /// <summary>Normalizes recording selectors without reading files or contacting a recorder.</summary>
    /// <param name="session">Session number, temporary reference, GUID, prefix, or keyword. Null searches across sessions.</param>
    /// <param name="capture">Combined reference, session-scoped number, GUID, prefix, or keyword. Null selects the latest match.</param>
    /// <param name="checkpoint">Positive sequence, first, previous, or latest. Null prefers a final, even if damaged.</param>
    /// <param name="phase">Optional positive phase number, with or without P. Resolution leaves phase lookup to the reader.</param>
    /// <exception cref="ArgumentException">Invalid selector syntax or a local capture number without a session.</exception>
    /// <remarks>
    /// Session and capture keywords are first, previous, latest, and current. Current requires a live observation.
    /// Use a positive number for a numbered reference or at least eight hexadecimal digits for a GUID prefix.
    /// </remarks>
    public RecordingSelection(string? session = null, string? capture = null, string? checkpoint = null, string? phase = null)
    {
        Session = Parse(session, 'S');
        Capture = Parse(capture, 'C');
        Checkpoint = Parse(checkpoint, 'K');
        Phase = Parse(phase, 'P');
        if (Capture != null && Capture.StartsWith('C') && Session == null)
            throw new ArgumentException("A local capture number requires --session. Use --session S42 --capture C3 or --capture S42-C3.");
    }

    /// <summary>Resolves one saved source in a specified library without opening the measurement tables.</summary>
    /// <param name="root">Nonblank path to the capture library to scan.</param>
    /// <param name="token">Requests cancellation between directory entries. The default token never cancels.</param>
    /// <returns>
    /// The selected file or directory path, any known session and capture GUIDs, and the sequence for a checkpoint
    /// or null for a final. When no final exists, the default selection uses the latest available checkpoint.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> is null.</exception>
    /// <exception cref="ArgumentException">The library path is empty, whitespace, or invalid.</exception>
    /// <exception cref="ClientException">
    /// A selector requires live evidence, the library cannot be opened, the target is missing or ambiguous,
    /// or conflicting copies prevent final selection.
    /// </exception>
    /// <exception cref="OperationCanceledException">Enumeration observed cancellation.</exception>
    /// <remarks>
    /// Each call scans again. Keep the returned tuple to avoid resolving a relative selector against a later
    /// publication. The file at that path can change, and discovery can return a damaged source. Recheck identity,
    /// integrity, and any requested phase when reading. Cancellation leaves the library unchanged.
    /// </remarks>
    public (string Path, Guid? Session, Guid? Capture, long? Sequence) Resolve(string root, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (Live) throw new ClientException("session_unavailable", "Current requires a live observation.");
        try
        {
            var (item, source) = Pin(RecordingIndex.Read(null, root, null, token), null);
            if (item.Conflict && source.Sequence == null)
                throw new ClientException("recording_invalid", "Conflicting copies. Choose a specific source.");
            return (source.Path, item.Identity.SessionId, item.Identity.CaptureId, source.Sequence);
        }
        catch (SelectionFailure failure) { throw new ClientException(failure.Reason, "Could not select a unique saved source."); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw ClientException.FromFile(error); }
    }

    /// <summary>Distinguishes full and abbreviated identities from keywords and positive human-readable numbers.</summary>
    private static string? Parse(string? value, char kind)
    {
        if (value == null) return null;
        string key = value.ToLowerInvariant();
        bool identity = kind is 'S' or 'C';
        if (kind != 'P' && key is "first" or "latest" or "previous" || identity && key == "current") return key;
        if (identity)
        {
            if (Guid.TryParseExact(key, "D", out var guid) || Guid.TryParseExact(key, "N", out guid))
                return guid != Guid.Empty ? guid.ToString("N") : throw Invalid();
            if (Regex.IsMatch(key, @"\Atmp-[0-9a-f]{12}\z") && kind == 'S') return key.ToUpperInvariant();
            if (kind == 'C')
            {
                var match = Regex.Match(key, @"\A(s[0-9]+|tmp-[0-9a-f]{12})-c([0-9]+)\z");
                if (match.Success) return Parse(match.Groups[1].Value, 'S') + "-C" + Number(match.Groups[2].Value);
            }
            // An eight-digit prefix may be entirely numeric or start with C.
            // Consider both interpretations within the requested scope and surface collisions.
            if (key.Length is >= 8 and < 32 && key.All(Uri.IsHexDigit)) return key;
        }
        if (kind != 'K' && key.StartsWith(char.ToLowerInvariant(kind))) key = key[1..];
        return (kind == 'K' ? "" : kind.ToString()) + Number(key);

        static string Number(string text) =>
            long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long value) && value > 0
                ? value.ToString("D4", CultureInfo.InvariantCulture) : throw Invalid();
        static ArgumentException Invalid() => new("Use a positive number, a supported relative keyword, or a GUID of at least eight hexadecimal characters.");
    }

    /// <summary>Returns one recorded position from an already ordered set, preserving sequence gaps.</summary>
    private static T[] Match<T>(T[] items, string key, Func<T, bool> match) => key switch
    {
        "latest" => items.Take(1).ToArray(),
        "first" => items.TakeLast(1).ToArray(),
        "previous" => items.Skip(1).Take(1).ToArray(),
        _ => items.Where(match).ToArray()
    };

    /// <summary>Matches normalized references and case-insensitive GUIDs without searching editable names.</summary>
    private static bool Identity(string reference, Guid? id, string key, Guid? live)
    {
        if (key == "current") return live.HasValue && id == live;
        if (reference == key || id?.ToString("N").StartsWith(key, StringComparison.Ordinal) == true) return true;
        return reference.StartsWith('S') && !reference.Contains('-') && Numeric(reference, key);
    }

    /// <summary>Allows a long numeric selector to match a number as well as a compact GUID prefix.</summary>
    private static bool Numeric(string reference, string key) =>
        long.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out long value) && value > 0 &&
        RecordingIndex.Number(reference) == value;

    /// <summary>Resolves a session first and restricts capture selection to its authoritative identity.</summary>
    internal StoredCapture[] Scope(RecordingIndex library, SessionSnapshot? live, bool listing)
    {
        var entries = library.Captures;
        if (Session == null) return entries;
        var sessions = entries.GroupBy(c => (c.Identity.SessionId, Unknown: c.Identity.SessionId == null ? c.Session : null))
            .Select(g => g.First()).OrderByDescending(c => c.SessionStart).ThenByDescending(c => RecordingIndex.Number(c.Session)).ToArray();
        var matches = Match(sessions, Session, c => Identity(c.Session, c.Identity.SessionId, Session, live?.SessionId));
        if (matches.Length > 1) throw new SelectionFailure("ambiguous_target", matches);
        if (matches.Length == 0)
        {
            if (listing && !Live) return [];
            throw new SelectionFailure(Session == "current" || library.Unpublished(Session) ? "no_published_data" : "target_not_found");
        }
        var chosen = matches[0];
        return entries.Where(c => c.Identity.SessionId == chosen.Identity.SessionId && (chosen.Identity.SessionId != null ||
            c.Session == chosen.Session)).ToArray();
    }

    /// <summary>Selects one capture and one physical source from the immutable discovery result.</summary>
    internal (StoredCapture Capture, RecordingPart Source) Pin(RecordingIndex index, SessionSnapshot? live)
    {
        string key = Capture ?? "latest";
        var candidates = Scope(index, live, false);
        var matches = Match(candidates, key, c =>
            Identity(c.Reference, c.Identity.CaptureId, key, live?.CaptureId) &&
                (key != "current" || c.Identity.SessionId == live?.SessionId) ||
            Session != null && c.Identity.CaptureRef != null && (key.StartsWith('C')
                ? c.Reference.EndsWith("-" + key, StringComparison.Ordinal)
                : Numeric(c.Reference, key.StartsWith('c') ? key[1..] : key)));
        if (matches.Length > 1) throw new SelectionFailure("ambiguous_target", matches);
        if (matches.Length == 0) throw new SelectionFailure(Live && (key == "current" || candidates.Length == 0) ||
            index.Unpublished(key) ? "no_published_data" : "target_not_found");
        var selected = matches[0];
        if (Checkpoint == null) return (selected, selected.Preferred);
        var sequences = selected.Parts.Where(p => p.Sequence.HasValue).DistinctBy(p => p.Sequence).ToArray();
        var result = Match(sequences, Checkpoint, p => p.Sequence!.Value.ToString("D4", CultureInfo.InvariantCulture) == Checkpoint);
        if (result.Length == 0) throw new SelectionFailure("target_not_found");
        return (selected, result[0]);
    }
}

internal sealed class SelectionFailure(string reason, StoredCapture[]? matches = null) : Exception(reason)
{
    internal string Reason => Message;
    internal StoredCapture[] Candidates => matches ?? [];
}
