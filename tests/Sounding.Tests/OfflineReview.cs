// Sounding · Offline review harness
//
// Purpose
//   Replay the panel's phase and frame navigation against verified files without starting Sea Power.
// Responsibilities
//   Decode one cutoff, apply scripted selections, and report unavailable actions explicitly.

using Sounding;
using System.Text.Json;

// Developer access to the same scope, navigation, and display code as the panel.
// Selection of a numbered checkpoint never borrows frames from a later final.
internal static class OfflineReview
{
    /// <summary>Opens one verified review source, keeping checkpoint navigation independent of any later final.</summary>
    /// <param name="recovery">The selected recovery result with checkpoint or final evidence.</param>
    /// <returns>A fresh review with retained frames only for a final recording.</returns>
    /// <exception cref="InvalidDataException">Neither source is available.</exception>
    internal static PhaseReview Open(RecordingRecovery recovery)
    {
        var review = new PhaseReview();
        if (recovery.Checkpoint is { } cp)
        {
            var bookmarks = new List<Bookmark>();
            var csv = new CaptureCsv(cp.MarkerHeader, CheckpointSnapshot.MarkerHeader);
            foreach (string line in cp.MarkerRows)
            {
                csv.Read(line);
                if (csv["marker_ref"] == "") continue;
                bookmarks.Add(new Bookmark
                {
                    Reference = csv["marker_ref"], Label = CheckpointReader.Label(csv["label"])!,
                    Category = CheckpointReader.Label(csv["category"])!, Note = CheckpointReader.Label(csv["note"]) ?? "",
                    Frame = csv.Optional("frame"), Elapsed = csv.Real("elapsed_seconds")!.Value
                });
            }
            review.Open(cp.Phases, recovery.PhaseStatus, cp.Frequency, Totals(cp.Manifest), null, bookmarks, null);
        }
        else if (recovery.Final is { } final)
        {
            var m = final.Manifest;
            review.Open(final.Phases, recovery.PhaseStatus, m.Frequency,
                final.FinalManifest is { } manifest ? Totals(manifest) : null,
                final.Frames, m.Bookmarks ?? [], final.Selected?.Number);
        }
        else throw new InvalidDataException("Incomplete recording. No verified phase boundaries or frames.");
        return review;
    }

    /// <summary>Reconstructs whole-capture timing and provider summaries from the selected manifest.</summary>
    private static ScopeStatistics Totals(JsonElement root)
    {
        long Count(string key) => root.GetProperty(key).GetInt64();
        ulong Duration(string key) => root.GetProperty(key).GetUInt64();
        long valid = Count("valid_frames");
        var totals = new PhaseTotals
        {
            Frames = new FrameTotals
            {
                Valid = valid, Ticks = Duration("observed_ticks"), Hitches = Count("hitches"),
                Minimum = valid == 0 ? 0 : Duration("minimum_ticks"), Maximum = valid == 0 ? 0 : Duration("worst_ticks"),
                Above30 = Count("over_30fps_budget"), Above60 = Count("over_60fps_budget"), Above120 = Count("over_120fps_budget")
            }
        };
        foreach (var provider in root.GetProperty("capabilities").GetProperty("providers").EnumerateArray())
        {
            var metric = Enum.Parse<Metric>(provider.GetProperty("id").GetString()!);
            if (metric < Metric.GcUsed) continue;
            long Sample(string key) => provider.GetProperty(key).GetInt64();
            long samples = Sample("valid");
            totals.Memory[metric - Metric.GcUsed] = samples == 0
                ? new MemoryStatistics { Unavailable = Sample("unavailable") }
                : MemoryStatistics.FromStored(samples, Sample("unavailable"), Sample("first"), Sample("first_ticks"),
                    Sample("last"), Sample("last_ticks"), Sample("minimum"), Sample("minimum_ticks"),
                    Sample("maximum"), Sample("maximum_ticks"), Count("segment_count") == 1);
        }
        var p = root.GetProperty("percentiles");
        int n = p.GetProperty("samples").GetInt32();
        var ranks = n == 0 ? default : new FramePercentiles(n, n == valid, p.GetProperty("p50_ticks").GetUInt64(),
            p.GetProperty("p95_ticks").GetUInt64(), p.GetProperty("p99_ticks").GetUInt64());
        ulong gap = Duration("unobserved_ticks");
        return new ScopeStatistics(totals, Duration("frequency_hz"), totals.Frames.Ticks + gap, gap, Count("segment_count"), ranks, n);
    }

    /// <summary>Prints the selected review after applying the supplied actions in order.</summary>
    /// <param name="path">Recording or checkpoint path accepted by the recovery reader.</param>
    /// <param name="actions">Ordered phase IDs, bookmark IDs, navigation commands, view choices, or FPS budgets.</param>
    /// <returns>Zero on success or two for an unavailable action or target.</returns>
    /// <remarks>Writes warnings to standard error. Open and parse failures propagate to the fixture runner.</remarks>
    internal static int Show(string path, string[] actions)
    {
        var recovery = RecordingRecovery.Open(path);
        var review = Open(recovery);
        if (recovery.Final is { } final && recovery.FinalPath is { } selected)
        {
            var book = final.ReadAnnotations(selected, out var warning);
            if (warning != null) Console.Error.WriteLine(warning);
            if (book != null) review.Present(book, final.Manifest.Start);
        }
        int budget = 60;
        foreach (string action in actions)
        {
            if (action is "original" or "annotated")
            {
                review.Annotated = action == "annotated" && review.Notes != null;
                if (review.Notes is { } annotations) review.Present(annotations, recovery.Final!.Manifest.Start);
                else if (action == "annotated") Console.Error.WriteLine("No usable annotations. Showing Original.");
                continue;
            }
            if (action is "30" or "60" or "120") { budget = int.Parse(action); continue; }
            bool ok = action switch
            {
                "whole" => review.Inspect(ViewCommand.WholeCapture),
                "exclusive" when review.Phase != 0 => review.Exclusive || review.Inspect(ViewCommand.Scope),
                "inclusive" => !review.Exclusive || review.Inspect(ViewCommand.Scope),
                "previous" => review.Inspect(ViewCommand.Previous),
                "next" => review.Inspect(ViewCommand.Next),
                "slowest" => review.Inspect(ViewCommand.Worst),
                "latest" => review.Inspect(ViewCommand.Latest),
                "jump" => review.Inspect(ViewCommand.JumpBookmark),
                _ when action.StartsWith('P') => review.Inspect(ViewCommand.SelectPhase, action),
                _ when action.StartsWith('M') || action.StartsWith('A') => review.Inspect(ViewCommand.SelectBookmark, action),
                _ when action.StartsWith('~') => review.Inspect(ViewCommand.Expand, action[1..]),
                _ => false
            };
            if (!ok)
            {
                Console.Error.WriteLine(action == "jump" ? review.JumpIssue : "Unavailable action or target " + action);
                return 2;
            }
        }
        Console.WriteLine(review.Annotated ? "Annotated" : "Original");
        if (review.DisplayNotes?.Get("", "note") is { } note) Console.WriteLine("Investigation   " + note);
        for (int i = 0; review.At(i) is { } row; i++)
        {
            var phase = row.Start;
            var marker = review.Display(phase);
            Console.WriteLine(new string(' ', 2 * (phase.Depth - 1)) +
                $"{phase.Id} {marker.Label} · {marker.Category} · {row.State} · " +
                $"{(row.Through - phase.Marker.Ticks) / (double)review.Frequency:0.000} s");
        }
        Console.WriteLine(review.Phase == 0 ? "Whole capture" : review.Exclusive ? "Exclusive" : "Inclusive");
        Console.WriteLine(ReviewText.Details(review));
        Console.WriteLine(ReviewText.Measurements(review, budget));
        Console.WriteLine(ReviewText.Memory(review));
        Console.WriteLine(ReviewText.Bookmark(review));
        Console.WriteLine(review.SelectedFrame is long frame ? $"Selected frame {frame}" : "Frame navigation unavailable");
        return 0;
    }
}
