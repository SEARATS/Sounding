// Sounding · Measurement tables
//
// Purpose
//   Keep tabular exports and their readers on the same schema.
// Responsibilities
//   Define the measurement headers used by the final reader. Write frames,
//   memory, trends, and GPU rows, and record counts for the marker and phase
//   tables written by CheckpointSnapshot.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Sounding
{
    internal static class CaptureTables
    {
        internal const string Frames = "segment,frame_id,start_us,end_us,start_ticks,end_ticks,hitch,mission_status,mission_seconds,requested,achieved," +
            "main_ns,main_reason,render_ns,render_reason,draws,draws_reason,batches,batches_reason,triangles,triangles_reason";
        internal const string Memory = "segment,time_us,ticks,gc_used,gc_used_reason,gc_reserved,gc_reserved_reason," +
            "total_used,total_used_reason,total_reserved,total_reserved_reason,graphics,graphics_reason,audio,audio_reason," +
            "collections,collections_reason,private_bytes,private_reason,working_set,working_set_reason";
        internal const string Trends = "segment,minute,start_us,end_us,frames,total_ticks,worst_ticks,hitches,min_gc_used,max_gc_used,gc_reason";
        internal const string Markers = "segment,time_us,ticks,kind";
        internal const string Gpu = "received_us,received_ticks,duration_ns,reason";
        internal const string Summary = "scenario,frames,total_ticks,median_ticks,p95_ticks,p99_ticks,max_ticks,over_60fps_budget,hitches,rank_reason";

#if !SOUNDING_READER
        /// <summary>Writes the four measurement tables and records final table coverage in the manifest.</summary>
        internal static void Write(FrozenCapture data, CaptureManifest manifest, Action<string, Action<Stream>> save)
        {
            var tables = new List<TableInfo>();
            var clock = data.Timebase;
            long Us(long tick) => clock.ToMicroseconds(tick);

            void Table(string name, string header, int count, long overwritten, Action<Row, int> emit)
            {
                save(name, stream =>
                {
                    // The publisher owns the stream. Flush once on success, never retry a failed write on disposal.
                    var text = new StreamWriter(stream, new UTF8Encoding(false, true), 8192, true) { NewLine = "\r\n" };
                    text.WriteLine(header);
                    var row = new Row(text);
                    for (int i = 0; i < count; i++)
                    {
                        emit(row, i);
                        row.End();
                    }
                    text.Flush();
                });
                tables.Add(new TableInfo(name, count, overwritten));
            }

            Table("frames.csv", Frames, data.Frames.Count, data.Frames.Overwritten, (row, i) =>
            {
                var f = data.Frames[i];
                row.Number(f.Segment.Number);
                row.Number(f.Number);
                row.Number(Us(f.StartTicks));
                row.Number(Us(f.EndTicks));
                row.Number(f.StartTicks);
                row.Number(f.EndTicks);
                row.Number(f.IsHitch ? 1 : 0);
                row.Field(f.Mission.Status.ToString());
                row.Field(f.Mission.Seconds?.ToString("R", CultureInfo.InvariantCulture));
                row.Field(f.Mission.Requested?.ToString("R", CultureInfo.InvariantCulture));
                row.Field(f.Mission.Achieved?.ToString("R", CultureInfo.InvariantCulture));
                row.Counter(f.Counters.MainThread);
                row.Counter(f.Counters.RenderThread);
                row.Counter(f.Counters.DrawCalls);
                row.Counter(f.Counters.Batches);
                row.Counter(f.Counters.Triangles);
            });
            Table("memory.csv", Memory, data.Memory.Count, data.Memory.Overwritten, (row, i) =>
            {
                var m = data.Memory[i];
                row.Number(m.Segment.Number);
                row.Number(Us(m.Ticks));
                row.Number(m.Ticks);
                row.Counter(m.Counters.GcUsed);
                row.Counter(m.Counters.GcReserved);
                row.Counter(m.Counters.TotalUsed);
                row.Counter(m.Counters.TotalReserved);
                row.Counter(m.Counters.Graphics);
                row.Counter(m.Counters.Audio);
                row.Counter(m.Counters.Collections);
                row.Counter(m.Counters.PrivateBytes);
                row.Counter(m.Counters.WorkingSet);
            });
            int current = 0;
            Table("trends.csv", Trends, data.Trends.Count, data.Trends.Overwritten, (row, i) =>
            {
                var b = data.Trends[i];
                var segments = manifest.Segments;
                while (segments[current].Number < b.Segment.Number) current++;
                // Clip the last minute bucket to the next segment or recording cutoff.
                long stop = current + 1 < segments.Length ? segments[current + 1].Start : data.CutoffTicks;
                long start = (long)(b.Segment.StartTicks + (decimal)b.Minute * 60 * clock.Frequency);
                long end = (long)Math.Min(stop, start + 60m * clock.Frequency);
                row.Number(b.Segment.Number);
                row.Number(b.Minute);
                row.Number(Us(start));
                row.Number(Us(end));
                row.Number(b.FrameCount);
                row.Number(b.TotalFrameTicks);
                row.Number(b.WorstFrameTicks);
                row.Number(b.Hitches);
                row.Optional(b.MinManagedUsedBytes);
                row.Optional(b.MaxManagedUsedBytes);
                row.Field(b.MinManagedUsedBytes.HasValue ? "" : "NoSample");
            });
            Table("gpu.csv", Gpu, data.Gpu.Count, data.Gpu.Overwritten, (row, i) =>
            {
                var gpu = data.Gpu[i];
                row.Number(Us(gpu.ReceivedTicks));
                row.Number(gpu.ReceivedTicks);
                row.Counter(gpu.Duration);
            });
            tables.Add(new TableInfo("markers.csv", data.Markers.Count, data.Markers.Overwritten));
            tables.Add(new TableInfo("phases.csv", data.History.Phases.Count, 0));
            manifest.Tables = tables.ToArray();
        }

        // Numeric values and enum tokens are invariant. Marker text is escaped separately.
        internal sealed class Row
        {
            private readonly TextWriter text;
            private bool started;
            /// <summary>Starts a field writer with no columns emitted in the current row.</summary>
            internal Row(TextWriter text) => this.text = text;
            /// <summary>Ends the current record and resets delimiter placement for the next row.</summary>
            internal void End()
            {
                text.WriteLine();
                started = false;
            }

            /// <summary>Appends an already encoded field, with an empty cell for null.</summary>
            internal void Field(string? value)
            {
                if (started) text.Write(',');
                started = true;
                text.Write(value);
            }

            /// <summary>Quotes label text and prefixes text that a spreadsheet could interpret as a formula.</summary>
            internal void Label(string value)
            {
                string trimmed = value.TrimStart();
                if (trimmed.Length != 0 && "=+-@".IndexOf(trimmed[0]) >= 0) value = "'" + value;
                Field("\"" + value.Replace("\"", "\"\"") + "\"");
            }

            /// <summary>Writes a required number using invariant formatting.</summary>
            internal void Number<T>(T value) where T : struct, IFormattable =>
                Field(value.ToString(null, CultureInfo.InvariantCulture));
            /// <summary>Writes an invariant number or an empty cell.</summary>
            internal void Optional<T>(T? value) where T : struct, IFormattable =>
                Field(value?.ToString(null, CultureInfo.InvariantCulture));

            /// <summary>Writes adjacent cells for the value and its absence reason.</summary>
            internal void Counter(CounterValue value)
            {
                Optional(value.Value);
                Field(value.Value.HasValue ? "" : value.Reason.ToString());
            }
        }
#endif
    }
}
