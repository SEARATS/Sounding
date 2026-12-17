// Sounding · Recorded phase reader
//
// Purpose
//   Reconstruct the investigation tree from checkpoint or final CSV evidence.
// Responsibilities
//   Check nesting, marker identity, scope totals, and the difference between an End and a cutoff.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Sounding
{
    // Checkpoints and both final containers use the same bounded, independently
    // verified evidence. Marker rollover never discards a phase boundary.
    internal sealed class PhaseReader
    {
        private const string Legacy = "phase_id,parent_id,depth,label,category,note,start_ticks,end_ticks,state";
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly CheckpointData data;
        private readonly CaptureCsv row;
        private readonly Dictionary<string, string> markers = new Dictionary<string, string>();
        private readonly CaptureCsv marker;
        private readonly long lost, frames, segments;
        private long lastMarker, lastTick, lastSegment;

        /// <summary>Rebuilds phases in Begin order and verifies their hierarchy and aggregate accounting.</summary>
        internal static IReadOnlyList<PhaseSummary> Read(CheckpointData data, string text)
        {
            using var input = new StringReader(text);
            string? header = input.ReadLine();
            if (!data.Manifest.TryGetProperty("phase_count", out var field))
            {
                Require(header == Legacy && input.ReadLine() == null, "Missing phase count.");
                return Array.Empty<PhaseSummary>();
            }
            int count = field.GetInt32();
            Require(count >= 0 && count <= PhaseHistory.Capacity, "Invalid phase count.");
            var csv = new CaptureCsv(header, PhaseTable.Header);
            var reader = new PhaseReader(data, csv);
            var phases = new PhaseSummary[count];
            var stack = new Stack<PhaseSummary>();
            for (int i = 0; i < count; i++)
            {
                string line = input.ReadLine() ?? throw new InvalidDataException("Missing phase.");
                Require(line.Length <= 48 * 1024, "Oversized phase record.");
                csv.Read(line);
                int depth = checked((int)csv.Long("depth"));
                Require(depth >= 1 && depth <= PhaseHistory.DepthLimit && depth <= stack.Count + 1, "Invalid phase depth.");
                while (stack.Count >= depth) reader.Close(stack.Pop(), true);
                string? parent = stack.Count == 0 ? null : stack.Peek().Start.Id;
                phases[i] = reader.Phase(i + 1, parent, depth);
                stack.Push(phases[i]);
            }
            Require(input.ReadLine() == null, "Unexpected phase rows.");
            while (stack.Count != 0) reader.Close(stack.Pop(), false);
            PhaseValidation.Account(data, phases);
            return Array.AsReadOnly(phases);
        }

        /// <summary>Indexes surviving bookmarks and reads the bounds needed to check missing history.</summary>
        private PhaseReader(CheckpointData data, CaptureCsv row)
        {
            this.data = data;
            this.row = row;
            lastTick = data.StartTicks;
            lost = data.Manifest.GetProperty("bookmarks_overwritten").GetInt64();
            frames = data.Manifest.GetProperty("total_frames").GetInt64();
            segments = data.Manifest.GetProperty("segment_count").GetInt64();
            marker = new CaptureCsv(data.MarkerHeader, CheckpointSnapshot.MarkerHeader);
            foreach (string line in data.MarkerRows)
            {
                marker.Read(line);
                if (marker["marker_ref"] != "") markers.Add(marker["marker_ref"], line);
            }
        }

        /// <summary>Reads one phase and distinguishes explicit completion, truncation, and a still-active checkpoint.</summary>
        private PhaseSummary Phase(int number, string? parent, int depth)
        {
            var begin = Boundary("start_", "note");
            Visit(begin);
            var start = new PhaseStart(number, parent, depth, begin);
            Require(start.Id == row["phase_id"] && row["parent_id"] == (parent ?? ""), "Invalid phase identity or parent.");
            var state = row.Token<PhaseState>("state");
            long through = row.Long("through_ticks"), segment = row.Long("through_segment");
            bool active = state == PhaseState.Active;
            Require(through >= begin.Ticks && through <= data.CutoffTicks && segment >= begin.Segment && segment <= segments &&
                row.Optional("end_ticks") == (active ? (long?)null : through) &&
                row.Optional("end_segment") == (active ? (long?)null : segment) &&
                row.Real("end_elapsed_seconds") == (active ? (double?)null : Elapsed(through)), "Invalid phase interval.");
            Bookmark? end = null;
            CaptureCompletion? cutoff = null;
            if (state == PhaseState.Completed) end = Boundary("end_", "end_note");
            else
            {
                Require(through == data.CutoffTicks && segment == segments && active == (data.Sequence != 0),
                    "Phase does not match the recording cutoff.");
                if (!active)
                {
                    cutoff = row.Token<CaptureCompletion>("cutoff_reason");
                    Require(cutoff.ToString() == data.Manifest.GetProperty("completion").GetString(), "Wrong truncation reason.");
                }
                foreach (string field in new[] { "marker_ref", "note", "origin", "frame", "created_at", "received_at",
                    "applied_at", "mission_status", "mission_seconds", "requested_compression" })
                    Require(row["end_" + field] == "", "Unexpected phase End metadata.");
            }
            Require(cutoff.HasValue || row["cutoff_reason"] == "", "Unexpected truncation.");
            return new PhaseSummary(start, end, state, cutoff, through, segment,
                Scope("inclusive_", begin.Ticks, through), Scope("exclusive_", begin.Ticks, through));
        }

        /// <summary>Checks a popped phase's closing order and rejects a sibling after an unclosed interval.</summary>
        private void Close(PhaseSummary phase, bool sibling)
        {
            if (phase.End.HasValue) Visit(phase.End.Value);
            else
            {
                Require(!sibling, "Another phase follows an unclosed phase.");
                // An unclosed child cannot have an explicitly completed ancestor, even at the same tick.
                lastMarker = long.MaxValue;
            }
        }

        /// <summary>Verifies boundary order and checks retained marker content or the bounds of an overwritten marker.</summary>
        private void Visit(Bookmark mark)
        {
            long ordinal = long.Parse(mark.Reference.Substring(1), NumberStyles.None, Invariant);
            Require(mark.Reference == "M" + ordinal.ToString("D4", Invariant) && ordinal > lastMarker &&
                mark.Ticks >= lastTick && mark.Ticks <= data.CutoffTicks && mark.Segment >= lastSegment &&
                mark.Segment >= 1 && mark.Segment <= segments, "Invalid phase marker order.");
            lastMarker = ordinal;
            lastTick = mark.Ticks;
            lastSegment = mark.Segment;
            if (ordinal <= lost)
            {
                // Even an omitted segment is bounded by the neighbours that survived.
                foreach (var item in data.Manifest.GetProperty("segments").EnumerateArray())
                {
                    bool earlier = item.GetProperty("segment").GetInt64() <= mark.Segment;
                    long at = item.GetProperty("start_ticks").GetInt64();
                    Require(earlier ? at <= mark.Ticks : at >= mark.Ticks, "Phase crosses a segment boundary.");
                    if (!earlier) break;
                }
                return;
            }
            if (!markers.TryGetValue(mark.Reference, out var line)) throw new InvalidDataException("Missing phase marker.");
            marker.Read(line);
            Require(mark.Ticks == marker.Long("ticks") && mark.Segment == marker.Long("segment") &&
                mark.Label == CheckpointReader.Label(marker["label"]) && mark.Category == CheckpointReader.Label(marker["category"]) &&
                mark.Note == (CheckpointReader.Label(marker["note"]) ?? "") && mark.Origin == marker["origin"] &&
                mark.Frame == marker.Optional("frame") && mark.Applied == marker["applied_at"] &&
                (mark.Created ?? "") == marker["created_at"] && (mark.Received ?? "") == marker["received_at"] &&
                mark.Context == marker["mission_status"] && mark.Mission == marker.Real("mission_seconds") &&
                mark.Compression == (float?)marker.Real("requested_compression"), "Phase disagrees with its marker.");
        }

        /// <summary>Converts an absolute tick to seconds since this recording started.</summary>
        private double Elapsed(long tick) => unchecked((ulong)(tick - data.StartTicks)) / (double)data.Frequency;

        /// <summary>Decodes boundary text, timestamps, frame references, and optional mission evidence.</summary>
        private Bookmark Boundary(string prefix, string note)
        {
            string Text(string key, int limit)
            {
                string? value = CheckpointReader.Label(row[key]);
                CheckpointReader.Description(value, limit);
                Require(value == null ? key == note : StringInfo.ParseCombiningCharacters(value).Length <= limit,
                    "Invalid phase metadata.");
                return value ?? "";
            }
            string? Stamp(string name, bool expected)
            {
                string value = row[prefix + name];
                Require(expected ? DateTimeOffset.TryParseExact(value, "O", Invariant, DateTimeStyles.None, out _) :
                    value == "", "Invalid phase timestamp.");
                return expected ? value : null;
            }

            string origin = row[prefix + "origin"];
            bool external = origin == "external";
            long tick = row.Long(prefix + "ticks");
            long? frame = row.Optional(prefix + "frame");
            var status = row.Token<MissionStatus>(prefix + "mission_status");
            bool known = status == MissionStatus.Paused || status == MissionStatus.Playing;
            double? time = row.Real(prefix + "mission_seconds"), speed = row.Real(prefix + "requested_compression");
            Require((external || origin == "manual") && row.Real(prefix + "elapsed_seconds") == Elapsed(tick) &&
                (frame.HasValue ? frame > 0 && frame <= frames : status == MissionStatus.Unavailable) &&
                (known ? time >= 0 && speed >= 0 && speed <= float.MaxValue : time == null && speed == null),
                "Invalid phase marker context.");
            return new Bookmark
            {
                Label = Text("label", 96), Category = Text("category", 32), Note = Text(note, 256),
                Reference = row[prefix + "marker_ref"], Ticks = tick, Segment = row.Long(prefix + "segment"),
                Origin = origin, Frame = frame, Created = Stamp("created_at", external), Received = Stamp("received_at", external),
                Applied = Stamp("applied_at", true)!, Elapsed = Elapsed(tick), Context = status.ToString(),
                Mission = time, Compression = (float?)speed
            };
        }

        /// <summary>Reconstructs one scope and checks timing, rank coverage, and memory evidence for consistency.</summary>
        private ScopeStatistics Scope(string prefix, long start, long end)
        {
            long Count(string name)
            {
                long value = row.Long(prefix + name);
                Require(value >= 0, "Negative phase count.");
                return value;
            }
            ulong? Value(string name) => row[prefix + name] == "" ? (ulong?)null : row.Unsigned(prefix + name);
            var totals = new PhaseTotals();
            var min = Value("minimum_ticks");
            var max = Value("maximum_ticks");
            totals.Frames = new FrameTotals
            {
                Valid = Count("frames"), Ticks = row.Unsigned(prefix + "observed_ticks"),
                Minimum = min ?? 0, Maximum = max ?? 0, Hitches = Count("hitches"),
                Above30 = Count("above_30"), Above60 = Count("above_60"), Above120 = Count("above_120")
            };
            int count = checked((int)Count("percentile_count"));
            long retained = Count("retained_frames");
            bool full = count > 0 && count == totals.Frames.Valid;
            var p50 = Value("p50_ticks");
            var p95 = Value("p95_ticks");
            var p99 = Value("p99_ticks");
            Require(row[prefix + "percentile_scope"] == (full ? "full" : count == 0 ? "unavailable" : "retained") &&
                (full || count == retained && (count == 0 || count < totals.Frames.Valid)) &&
                (count == 0 ? p50 == null && p95 == null && p99 == null :
                    p50 >= min && p95 >= p50 && p99 >= p95 && p99 <= max &&
                    (count > 1 || p50 == p99) && (count > 19 || p95 == p99) &&
                    (!full || (count > 2 || p50 == min) && (count > 99 || p99 == max))), "Invalid phase ranks.");
            var ranks = count == 0 ? default : new FramePercentiles(count, full, p50!.Value, p95!.Value, p99!.Value);
            var stats = new ScopeStatistics(totals, (ulong)data.Frequency, row.Unsigned(prefix + "elapsed_ticks"),
                row.Unsigned(prefix + "gap_ticks"), Count("segments"), ranks, retained);
            Require(stats.GapTicks <= stats.ElapsedTicks && min == stats.Minimum && max == stats.Maximum &&
                row.Real(prefix + "coverage") == stats.Coverage && row.Real(prefix + "fps") == stats.Fps &&
                row.Real(prefix + "mean_ticks") == stats.MeanTicks && row.Real(prefix + "hitches_per_minute") == stats.HitchesPerMinute &&
                row.Real(prefix + "percent_30") == stats.Percent30 && row.Real(prefix + "percent_60") == stats.Percent60 &&
                row.Real(prefix + "percent_120") == stats.Percent120, "Inconsistent phase statistics.");
            PhaseValidation.FrameCounts(stats, data.Frequency);
            long? samples = null;
            for (int i = 0; i < totals.Memory.Length; i++)
            {
                string key = PhaseTable.Metrics[i] + "_";
                long valid = Count(key + "valid"), unavailable = Count(key + "unavailable");
                long total = checked(valid + unavailable);
                samples ??= total;
                Require(total == samples, "Inconsistent phase observation counts.");
                string name = prefix + key;
                long? ReadValue(string field) => row.Optional(name + field);
                long? first = ReadValue("first"), last = ReadValue("last"), low = ReadValue("minimum"), high = ReadValue("maximum");
                long? a = ReadValue("first_ticks"), b = ReadValue("last_ticks"), l = ReadValue("minimum_ticks"),
                    h = ReadValue("maximum_ticks"), change = ReadValue("net_change");
                Require(valid == 0 ? first == null && last == null && low == null && high == null &&
                    a == null && b == null && l == null && h == null :
                    low >= 0 && first >= low && last >= low && first <= high && last <= high &&
                    a > start && b <= end && l >= a && l <= b && h >= a && h <= b &&
                    (decimal)b.Value - a.Value >= (valid - 1m) * data.Frequency &&
                    (valid != 1 || low == high && a == b) && (first != low || l == a) && (first != high || h == a),
                    "Invalid phase memory extrema.");
                var memory = MemoryStatistics.FromStored(valid, unavailable, first ?? 0, a ?? 0, last ?? 0, b ?? 0,
                    low ?? 0, l ?? 0, high ?? 0, h ?? 0, change.HasValue);
                Require(memory.NetChange == change && row.Real(name + "coverage") == memory.Coverage,
                    "Invalid phase memory delta or coverage.");
                totals.Memory[i] = memory;
            }
            return stats;
        }

        /// <summary>Reports malformed phase evidence as an invalid recording.</summary>
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }
    }
}
