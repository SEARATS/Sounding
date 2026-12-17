// Sounding · Review text
//
// Purpose
//   Present recorded measurements and draft text consistently in panel and offline review.
// Responsibilities
//   Describe scope, timing coverage, rank availability, and the limits of frame navigation.

using System.Text;

namespace Sounding
{
    internal static class ReviewText
    {
        /// <summary>Identifies the selected phase or whole recording for display.</summary>
        internal static string Name(PhaseReview review) => review.Current is PhaseReview.Row row
            ? row.Start.Id + "   " + review.Display(row.Start).Label : "Whole capture";

        /// <summary>Formats phase identity, completion, and opening and closing notes in the chosen view.</summary>
        internal static string Details(PhaseReview review)
        {
            if (!(review.Current is PhaseReview.Row row)) return "All phases and unphased intervals";
            var start = review.Display(row.Start);
            string notes = string.IsNullOrEmpty(start.Note) ? "" : "\nOpening   " + start.Note;
            var closing = review.DisplayNotes?.Get(row.Start.Id, "closing") ?? row.End?.Note;
            if (!string.IsNullOrEmpty(closing)) notes += "\nClosing   " + closing;
            if (review.DisplayNotes?.Edited(row.Start.Id) == true) notes += "   ·   Edited";
            return $"{row.Start.Id}   {start.Label}   ·   {start.Category}\n{row.State}   ·   " +
                $"{(row.Through - start.Ticks) / (double)review.Frequency:0.000} s   ·   Depth {row.Start.Depth}" +
                (row.State == "Interrupted" ? "   ·   Through checkpoint only" : "") + notes;
        }

        /// <summary>Describes the selected bookmark and whether its original frame can be reached.</summary>
        internal static string Bookmark(PhaseReview review)
        {
            if (!(review.Mark is Bookmark mark)) return "No retained bookmarks";
            return $"{mark.Reference}   {mark.Label}   ·   {mark.Category}   ·   {mark.Elapsed:0.000} s" +
                (mark.Origin == "annotation" ? "   ·   Retrospective" : "") +
                (review.DisplayNotes?.Edited(mark.Reference) == true ? "   ·   Edited" : "") +
                (mark.Frame.HasValue ? $"   ·   Frame {mark.Frame}" : "") +
                (string.IsNullOrEmpty(mark.Note) ? "" : "\n" + mark.Note) +
                (review.JumpIssue is string issue ? "\n" + issue : "");
        }

        /// <summary>Reports timing, budget overruns, raw retention, and the population behind the displayed ranks.</summary>
        internal static string Measurements(PhaseReview review, int budget)
        {
            if (!(review.Statistics is ScopeStatistics s)) return "No cumulative statistics available.";
            var text = new StringBuilder(512);
            double hz = review.Frequency;
            text.Append($"Scope {s.ElapsedTicks / hz:0.000} s   ·   {s.Segments} segments   ·   Gaps {s.GapTicks / hz:0.000} s\n");
            text.Append(s.Coverage.HasValue ? $"Coverage {s.Coverage:P1}" : "No elapsed interval");
            text.Append($"   ·   {s.Frames:N0} valid frames   ·   ");
            text.Append(review.CheckpointOnly ? "No raw frames in checkpoint" : $"{s.RetainedFrames:N0} retained");
            if (s.Frames == 0) return text.Append("\nNo valid intervals for timing, hitches, or percentiles.").ToString();
            text.Append($"\n{s.Fps:0.0} FPS   ·   Mean {s.MeanTicks * 1000 / hz:0.00} ms   ·   " +
                $"Min {s.Minimum * 1000d / hz:0.00} ms   ·   Max {s.Maximum * 1000d / hz:0.00} ms");
            if (!review.CheckpointOnly && s.RetainedFrames < s.Frames)
            {
                text.Append(review.SlowestTicks is ulong ticks
                    ? $"\nSlowest retained {ticks * 1000d / hz:0.00} ms   ·   Frame {review.Slowest}"
                    : "\nNo raw frames left in scope. Totals are cumulative.");
            }
            long above = budget == 30 ? s.Above30 : budget == 120 ? s.Above120 : s.Above60;
            text.Append($"\n{s.Hitches:N0} hitches ({s.HitchesPerMinute:0.0}/min)   ·   " +
                $"{above:N0} over {budget} FPS budget ({above * 100d / s.Frames:0.0}%)");
            var ranks = s.Percentiles;
            if (ranks.Count == 0) return text.Append("\nPercentiles unavailable. No sample or saved ranks.").ToString();
            text.Append(ranks.Complete ? "\nFull scope" : "\nRetained only (full percentiles unavailable)");
            text.Append($"   ·   {ranks.Count:N0} samples\nP50 {ranks.Median * 1000d / hz:0.00} ms   ·   " +
                $"P95 {ranks.P95 * 1000d / hz:0.00} ms   ·   P99 {ranks.P99 * 1000d / hz:0.00} ms");
            return text.ToString();
        }

        private static readonly string[] MemoryNames =
        {
            "Managed", "Managed reserved", "Total used", "Total reserved", "Graphics",
            "Audio", "Collections", "Private bytes", "Working set"
        };

        /// <summary>Formats memory in MiB and collections as counts, preserving missing readings and unavailable changes.</summary>
        internal static string Memory(PhaseReview review)
        {
            if (!(review.Statistics is ScopeStatistics s)) return "";
            var text = new StringBuilder();
            for (Metric metric = Metric.GcUsed; metric <= Metric.WorkingSet; metric++)
            {
                var m = s.Memory(metric);
                if (text.Length != 0) text.AppendLine();
                text.Append(MemoryNames[metric - Metric.GcUsed]).Append("   ");
                if (m.Valid == 0)
                {
                    text.Append(m.Unavailable > 0 ? "Counter unavailable" : "No samples");
                    continue;
                }
                double divisor = metric == Metric.Collections ? 1 : 1048576;
                string unit = divisor == 1 ? "" : " MiB";
                text.Append($"{m.Minimum / divisor:0.##}–{m.Maximum / divisor:0.##}{unit}   ·   " +
                    $"{m.Valid}/{m.Valid + m.Unavailable} samples   ·   ");
                text.Append(m.NetChange.HasValue ? $"Net {m.NetChange / divisor:+0.##;-0.##;0}{unit}" :
                    review.Phase == 0 && review.StoredCapture && s.Segments > 1 ? "Continuity unknown" : "No continuous pair");
            }
            return text.ToString();
        }
    }
}
