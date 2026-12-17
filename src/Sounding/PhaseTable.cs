// Sounding · Investigation phase table
//
// Purpose
//   Preserve the recorded hierarchy through a saved cutoff.
// Responsibilities
//   Define the shared column order and write boundaries, scope statistics, and completion in the recorder.

using System;
using System.Globalization;
using System.Text;

namespace Sounding
{
    internal static class PhaseTable
    {
        internal static readonly string[] Metrics = { "gc_used", "gc_reserved", "total_used", "total_reserved",
            "graphics", "audio", "collections", "private_bytes", "working_set" };
        internal static readonly string Header = BuildHeader();

        /// <summary>Constructs the shared column order for boundaries, both scopes, and every memory metric.</summary>
        private static string BuildHeader()
        {
            var header = new StringBuilder("phase_id,parent_id,depth,label,category,note,start_ticks,end_ticks,state," +
                "end_note,start_segment,end_segment,start_marker_ref,end_marker_ref,through_ticks,through_segment," +
                "cutoff_reason,start_elapsed_seconds,end_elapsed_seconds");
            void Group(string prefix, string columns)
            {
                foreach (var column in columns.Split(',')) header.Append(',').Append(prefix).Append(column);
            }

            foreach (var boundary in new[] { "start_", "end_" })
                Group(boundary, "origin,frame,created_at,received_at,applied_at,mission_status,mission_seconds,requested_compression");
            foreach (var scope in new[] { "inclusive_", "exclusive_" })
            {
                Group(scope, "elapsed_ticks,observed_ticks,gap_ticks,segments,coverage,frames,fps,mean_ticks,minimum_ticks," +
                    "maximum_ticks,hitches,hitches_per_minute,above_30,above_60,above_120,percent_30,percent_60,percent_120," +
                    "percentile_scope,percentile_count,p50_ticks,p95_ticks,p99_ticks,retained_frames");
                foreach (var metric in Metrics)
                    Group(scope + metric + "_", "valid,unavailable,coverage,first,first_ticks,last,last_ticks," +
                        "minimum,minimum_ticks,maximum,maximum_ticks,net_change");
            }
            return header.ToString();
        }

#if !SOUNDING_READER
        /// <summary>Writes phases in Begin order, leaving the end of an active checkpoint phase open.</summary>
        internal static void Write(CaptureTables.Row row, PhaseSnapshot snapshot, long frequency)
        {
            long captureStart = unchecked(snapshot.CutoffTicks - (long)snapshot.Capture.ElapsedTicks);
            double Elapsed(long ticks) => unchecked((ulong)(ticks - captureStart)) / (double)frequency;
            foreach (var phase in snapshot.Phases)
            {
                var start = phase.Start.Marker;
                bool active = phase.State == PhaseState.Active;
                row.Field(phase.Start.Id);
                row.Field(phase.Start.ParentId);
                row.Number(phase.Start.Depth);
                Label(row, start.Label);
                Label(row, start.Category);
                Label(row, start.Note);
                row.Number(start.Ticks);
                row.Optional(active ? (long?)null : phase.ThroughTicks);
                row.Field(phase.State.ToString());
                Label(row, phase.End?.Note);
                row.Number(start.Segment);
                row.Optional(active ? (long?)null : phase.ThroughSegment);
                row.Field(start.Reference);
                row.Field(phase.End?.Reference);
                row.Number(phase.ThroughTicks);
                row.Number(phase.ThroughSegment);
                row.Field(phase.Cutoff?.ToString());
                Real(row, Elapsed(start.Ticks));
                Real(row, active ? (double?)null : Elapsed(phase.ThroughTicks));
                Boundary(row, start);
                Boundary(row, phase.End);
                Scope(row, phase.Inclusive);
                Scope(row, phase.Exclusive);
                row.End();
            }
        }

        /// <summary>Escapes user labels while preserving a leading apostrophe across a round trip.</summary>
        internal static void Label(CaptureTables.Row row, string? value)
        {
            // Preserve literal apostrophes when the reader strips one formula protection prefix.
            if (value == null) row.Field(null);
            else row.Label(value.StartsWith("'", StringComparison.Ordinal) ? "'" + value : value);
        }

        /// <summary>Writes an invariant round-trip number or an empty field for a missing value.</summary>
        private static void Real(CaptureTables.Row row, double? value) =>
            row.Field(value?.ToString("R", CultureInfo.InvariantCulture));

        /// <summary>Emits bookmark context or the same number of empty fields for an absent endpoint.</summary>
        private static void Boundary(CaptureTables.Row row, Bookmark? mark)
        {
            row.Field(mark?.Origin);
            row.Optional(mark?.Frame);
            row.Field(mark?.Created);
            row.Field(mark?.Received);
            row.Field(mark?.Applied);
            row.Field(mark?.Context);
            Real(row, mark?.Mission);
            row.Field(mark?.Compression?.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>Writes timing, coverage, rank provenance, and memory fields in the shared header order.</summary>
        private static void Scope(CaptureTables.Row row, in ScopeStatistics scope)
        {
            row.Number(scope.ElapsedTicks);
            row.Number(scope.ObservedTicks);
            row.Number(scope.GapTicks);
            row.Number(scope.Segments);
            Real(row, scope.Coverage);
            row.Number(scope.Frames);
            Real(row, scope.Fps);
            Real(row, scope.MeanTicks);
            row.Optional(scope.Minimum);
            row.Optional(scope.Maximum);
            row.Number(scope.Hitches);
            Real(row, scope.HitchesPerMinute);
            row.Number(scope.Above30);
            row.Number(scope.Above60);
            row.Number(scope.Above120);
            Real(row, scope.Percent30);
            Real(row, scope.Percent60);
            Real(row, scope.Percent120);
            var ranks = scope.Percentiles;
            row.Field(ranks.Count == 0 ? "unavailable" : ranks.Complete ? "full" : "retained");
            row.Number(ranks.Count);
            row.Optional(ranks.Median);
            row.Optional(ranks.P95);
            row.Optional(ranks.P99);
            row.Number(scope.RetainedFrames);
            for (var metric = Metric.GcUsed; metric <= Metric.WorkingSet; metric++)
            {
                var memory = scope.Memory(metric);
                row.Number(memory.Valid);
                row.Number(memory.Unavailable);
                Real(row, memory.Coverage);
                row.Optional(memory.First);
                row.Optional(memory.FirstAt);
                row.Optional(memory.Last);
                row.Optional(memory.LastAt);
                row.Optional(memory.Minimum);
                row.Optional(memory.MinimumAt);
                row.Optional(memory.Maximum);
                row.Optional(memory.MaximumAt);
                row.Optional(memory.NetChange);
            }
        }
#endif

    }
}
