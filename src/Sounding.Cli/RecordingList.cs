// Sounding · Recording listings
//
// Purpose
//   Browse distinct sessions and captures from compact publication metadata.
// Responsibilities
//   Apply recorded-local dates, original metadata search, and intersecting filters before limiting results.
// Design references
//   Sections 32–35, 114, and 148.

using System.Globalization;
using System.Text;
using System.Text.Json;
using Sounding.Client;

namespace Sounding.Cli;

internal sealed class RecordingList(Invocation call)
{
    private readonly Dictionary<string, string> args = call.Arguments.Values;

    /// <summary>Uses inclusive recorded days without converting an imported recording to the client's time zone.</summary>
    private bool InRange(DateTimeOffset? time)
    {
        string? day = time?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return (!args.TryGetValue("--since", out var since) || day != null && string.CompareOrdinal(day, since) >= 0) &&
            (!args.TryGetValue("--until", out var until) || day != null && string.CompareOrdinal(day, until) <= 0);
    }

    /// <summary>Searches original text and both common GUID spellings. Editable notes cannot redirect a search.</summary>
    private bool Search(StoredCapture c)
    {
        if (!args.TryGetValue("--search", out var filter)) return true;
        var p = c.Identity;
        string?[] fields = [c.Session, c.Reference, p.Text("session_name"), p.Text("capture_name"), p.Text("scenario"),
            p.SessionId?.ToString(), p.CaptureId?.ToString(), p.SessionId?.ToString("N"), p.CaptureId?.ToString("N")];
        return fields.Any(f => f?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>Filters independently by outcome, surviving data, and original recording properties.</summary>
    private bool Matches(StoredCapture c, string state)
    {
        bool Is(string key, string? value) => !args.TryGetValue(key, out var wanted) ||
            wanted.Equals(value, StringComparison.OrdinalIgnoreCase);
        return InRange(c.Start) && Search(c) && Is("--state", state) && Is("--availability", c.Availability) &&
            Is("--mode", c.Identity.Text("mode")) && Is("--preset", c.Identity.Text("preset")) &&
            Is("--annotated", c.Annotated.ToString()) && Is("--has-phases", (c.Identity.Count("phase_count") > 0).ToString());
    }

    /// <summary>Builds one summary from stored counts, with no measurement or annotation file reads.</summary>
    internal static object Summary(StoredCapture capture, string outcome)
    {
        var item = capture.Identity;
        long? bookmarks = item.Field("bookmarks") is { ValueKind: JsonValueKind.Array } list ?
            list.GetArrayLength() : item.Count("bookmarks");
        return new
        {
            SessionRef = capture.Session, SessionGuid = item.SessionId, SessionName = item.Text("session_name"),
            CaptureRef = capture.Reference, CaptureGuid = item.CaptureId, Name = item.Text("capture_name"),
            capture.Start, RecordedOffsetKnown = capture.Terminal != null || item.LocalKnown, DurationSeconds = capture.Duration,
            capture.Partial, Outcome = outcome, capture.Availability, capture.Ambiguous, capture.Conflict,
            Scenario = item.Text("scenario"), Completion = item.Text("completion") ?? capture.Terminal?.Reason,
            Mode = item.Text("mode"), Preset = item.Text("preset"), ObservedFrames = item.Count("total_frames"),
            RetainedFrames = item.Count("frames"), Hitches = item.Count("hitches"), Bookmarks = bookmarks,
            Phases = item.Count("phase_count"), capture.Checkpoints, capture.Annotated, ObservedTicks = item.Count("observed_ticks"),
            GapTicks = item.Count("unobserved_ticks"), LostFrames = item.Count("frames_overwritten"),
            Version = item.Text("sounding_version"), Platform = item.Text("host_os") ?? item.Text("player_os"),
            item.Schema, item.Location, Copies = capture.Parts.Count(p => p.Sequence == item.Sequence)
        };
    }

    /// <summary>Formats optional metadata using an explicit unavailable label.</summary>
    internal static string Display(object? value) => value switch
    {
        null => "unavailable",
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        DateTimeOffset t => t.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
        _ => value.ToString()!
    };

    /// <summary>Combines saved checkpoints once per capture and reports matching totals before the display limit.</summary>
    internal static Report Describe(Invocation call, RecordingIndex index, StoredCapture[] source, SessionSnapshot? live)
    {
        var filter = new RecordingList(call);
        var text = new StringBuilder();
        var rows = new List<object>();
        int limit = filter.args.TryGetValue("--limit", out var count) ? int.Parse(count, CultureInfo.InvariantCulture) : int.MaxValue;
        bool sessions = call.Arguments.Command.Name == "sessions";
        int total = 0, finals = 0, partial = 0;
        string State(StoredCapture c) => live != null && live.CaptureId == c.Identity.CaptureId &&
            live.SessionId == c.Identity.SessionId && live.State is "armed" or "tail" ? "recording" : c.Outcome;
        if (sessions)
        {
            var groups = source.Where(c => c.Identity.SessionId.HasValue && c.Parts.Any(p => p.Problem == null))
                .GroupBy(c => c.Identity.SessionId).Where(g => filter.InRange(g.First().SessionStart) && g.Any(filter.Search))
                .OrderByDescending(g => g.First().SessionStart).ThenByDescending(g => RecordingIndex.Number(g.First().Session));
            foreach (var group in groups)
            {
                var c = group.First();
                int complete = group.Count(x => x.Final);
                int checkpointOnly = group.Count() - complete;
                finals += complete;
                partial += checkpointOnly;
                if (total++ >= limit) continue;
                var row = new
                {
                    SessionRef = c.Session, SessionGuid = group.Key, Name = c.Identity.Text("session_name"), Start = c.SessionStart,
                    RecordedOffsetKnown = c.Identity.LocalKnown || c.Terminal != null, Finals = complete, CheckpointOnly = checkpointOnly,
                    FirstCapture = group.Min(x => x.Start), LatestCapture = group.Max(x => x.Start),
                    Checkpoints = group.Sum(x => x.Checkpoints), Annotated = group.Count(x => x.Annotated),
                    KnownSeconds = group.Sum(x => x.Duration ?? 0), Ambiguous = group.Any(x => x.Ambiguous),
                    Versions = group.Select(x => x.Identity.Text("sounding_version")).OfType<string>().Distinct().ToArray(),
                    Platforms = group.Select(x => x.Identity.Text("host_os") ?? x.Identity.Text("player_os")).OfType<string>().Distinct().ToArray(),
                    Locations = group.SelectMany(x => x.Parts).Select(p => p.Location).Distinct().ToArray()
                };
                rows.Add(row);
                text.AppendLine($"{c.Session} • {Display(row.Start)} • {row.Name ?? "(unnamed)"} • {complete} final • {checkpointOnly} checkpoint-only");
                if (call.Verbose || row.Ambiguous) text.AppendLine($"  {group.Key} • {Display(row.FirstCapture)} to {Display(row.LatestCapture)}" +
                    $" • {row.Checkpoints} checkpoints • {row.Annotated} annotated • {Display(row.KnownSeconds)} known seconds" +
                    $" • {string.Join(", ", row.Versions)} • {string.Join(", ", row.Platforms)} • {string.Join(", ", row.Locations)}");
            }
            text.AppendLine("Use sounding-cli captures --session <reference-or-GUID> to list recordings.");
        }
        else
        {
            foreach (var c in source.Where(c => filter.Matches(c, State(c))))
            {
                if (c.Final) finals++; else partial++;
                if (total++ >= limit) continue;
                var row = Summary(c, State(c));
                rows.Add(row);
                text.AppendLine($"{c.Reference} • {Display(c.Start)} • {c.Identity.Text("capture_name") ?? "(unnamed)"} • " +
                    $"{Display(c.Duration)} s{(c.Partial ? " partial" : "")} • {State(c)} • {c.Availability}");
                if (call.Verbose) text.AppendLine(Fields(row));
                else if (c.Ambiguous) text.AppendLine($"  {c.Identity.SessionId} • {c.Identity.CaptureId}");
            }
        }
        string summary = $"{rows.Count} of {total} matching {call.Arguments.Command.Name} • {finals} final • {partial} checkpoint-only";
        text.Append(summary);
        return new Report(Outcome.Succeeded, null, summary)
        {
            Text = text.ToString(),
            Result = new { index.Complete, Total = total, Returned = rows.Count, Finals = finals, CheckpointOnly = partial,
                Sessions = sessions ? rows : null, Captures = sessions ? null : rows }
        };
    }

    /// <summary>Renders report fields from the same projection used by JSON without reflecting the underlying files.</summary>
    internal static string Fields(object values)
    {
        var result = new StringBuilder();
        void Write(JsonElement value, int depth, string label)
        {
            result.Append(' ', depth * 2).Append(label.Replace('_', ' '));
            if (value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
            {
                result.AppendLine();
                if (value.ValueKind == JsonValueKind.Object)
                    foreach (var field in value.EnumerateObject()) Write(field.Value, depth + 1, field.Name);
                else
                    foreach (var row in value.EnumerateArray()) Write(row, depth + 1, "•");
                return;
            }
            string text = value.ValueKind switch
            {
                JsonValueKind.Null => "unavailable",
                JsonValueKind.Number when !value.TryGetInt64(out _) => Display(value.GetDouble()),
                _ => value.ToString()
            };
            result.Append("  ").AppendLine(text);
        }
        foreach (var item in JsonSerializer.SerializeToElement(values, Report.Json).EnumerateObject())
            Write(item.Value, 1, item.Name);
        return result.ToString().TrimEnd();
    }
}
