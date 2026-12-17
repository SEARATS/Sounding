// Sounding · Phase table tests
//
// Purpose
//   Detect drift in column order, escaping, and phase endpoint semantics.
// Responsibilities
//   Read the emitted CSV independently and compare boundary, measurement, and retention fields.

using System.Globalization;
using Sounding;
using static WriterFixture;

internal static class PhaseTableFixture
{
    private const int Frequency = 3_000;
    private static readonly string[] Metrics = { "gc_used", "gc_reserved", "total_used", "total_reserved",
        "graphics", "audio", "collections", "private_bytes", "working_set" };

    /// <summary>Exercises the empty header, populated rows, and rollover cases.</summary>
    internal static void Run()
    {
        var history = new CaptureHistory(new CaptureSegment(Guid.NewGuid(), Guid.NewGuid(), 1, 1, 100),
            Frequency, RecordingMode.Continuous);
        Header(Write(history.Statistics(100)));
        Boundaries(history);
        Rollover();
        Console.WriteLine("PASS phase CSV columns, marker escaping, endpoints, measurements, and raw retention");
    }

    /// <summary>Serializes one snapshot for direct CSV inspection.</summary>
    private static string Write(PhaseSnapshot snapshot)
    {
        var original = CultureInfo.CurrentCulture;
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = ",";
        try
        {
            CultureInfo.CurrentCulture = culture;
            using var text = new StringWriter { NewLine = "\r\n" };
            text.WriteLine(PhaseTable.Header);
            PhaseTable.Write(new CaptureTables.Row(text), snapshot, Frequency);
            return text.ToString();
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    /// <summary>Checks the header-only table against the expected column contract.</summary>
    private static void Header(string empty)
    {
        const string first = "phase_id,parent_id,depth,label,category,note,start_ticks,end_ticks,state,end_note," +
            "start_segment,end_segment,start_marker_ref,end_marker_ref,through_ticks,through_segment,cutoff_reason," +
            "start_elapsed_seconds,end_elapsed_seconds,start_origin,start_frame,start_created_at,start_received_at," +
            "start_applied_at,start_mission_status,start_mission_seconds,start_requested_compression,end_origin," +
            "end_frame,end_created_at,end_received_at,end_applied_at,end_mission_status,end_mission_seconds,end_requested_compression";
        var names = first.Split(',').ToList();
        foreach (var prefix in new[] { "inclusive_", "exclusive_" })
        {
            const string pacing = "elapsed_ticks observed_ticks gap_ticks segments coverage frames fps mean_ticks " +
                "minimum_ticks maximum_ticks hitches hitches_per_minute above_30 above_60 above_120 percent_30 " +
                "percent_60 percent_120 percentile_scope percentile_count p50_ticks p95_ticks p99_ticks retained_frames";
            names.AddRange(pacing.Split(' ').Select(name => prefix + name));
            const string readings = "valid unavailable coverage first first_ticks last last_ticks minimum minimum_ticks " +
                "maximum maximum_ticks net_change";
            foreach (var metric in Metrics)
                names.AddRange(readings.Split(' ').Select(name => prefix + metric + "_" + name));
        }
        Check(names.Count == 299 && empty == string.Join(',', names) + "\r\n",
            "Empty phase table has data or changed column order.");
    }

    /// <summary>Parses the expected number of data rows under the emitted header.</summary>
    private static CaptureCsv[] Rows(PhaseSnapshot snapshot, int count)
    {
        var lines = Write(snapshot).Split("\r\n");
        Check(lines.Length == count + 2 && lines[^1] == "", "Unexpected phase row count or terminator.");
        return lines.Skip(1).Take(count).Select(line =>
        {
            var row = new CaptureCsv(lines[0], PhaseTable.Header);
            row.Read(line);
            return row;
        }).ToArray();
    }

    /// <summary>Checks escaped labels, explicit and missing endpoints, and measured scopes.</summary>
    private static void Boundaries(CaptureHistory history)
    {
        var phases = history.Phases;
        phases.Begin(history.Bookmark(3_100, Frequency, Label, "'UI", " @open"));
        history.RecordMemory(3_200, 50);
        history.RecordFrame(6_075, 6_100, new MissionReading(MissionStatus.Playing, 123.125, 1.2f));
        var created = DateTimeOffset.UnixEpoch;
        var begin = history.Bookmark(6_100, Frequency, Label, "'UI", " @open", created, created.AddMilliseconds(5));
        phases.Begin(begin);
        // Only the next four frames belong to the child, including the one ending at End.
        history.RecordFrame(6_100, 6_125);
        history.RecordFrame(6_125, 6_175);
        history.RecordFrame(6_175, 6_275);
        history.RecordCounters(6_400, new MemoryCounters(new(1), new(2), new(3), new(4), new(5), new(6),
            new(7), new(8), new(9)));
        history.RecordFrame(6_275, 6_425, new MissionReading(MissionStatus.Paused, 124.5, 0));
        var end = history.Bookmark(6_425, Frequency, Label, "'UI", "'close, \"東京\"");
        phases.End(end);
        history.RecordFrame(6_425, 6_475);
        history.RecordMemory(9_400, 0);
        history.RecordMemory(12_400, null);
        var checkpoint = history.Statistics(12_400);
        phases.Truncate(15_100, 1, CaptureCompletion.Stopped);

        var rows = Rows(checkpoint, 2);
        var parent = rows[0];
        var child = rows[1];
        Check(parent["phase_id"] == "P0001" && parent["parent_id"] == "" && parent.Long("depth") == 1 &&
            child["phase_id"] == "P0002" && child["parent_id"] == "P0001" && child.Long("depth") == 2 &&
            parent["label"] == "'" + Label && child["label"] == parent["label"] && child["category"] == "''UI" &&
            child["note"] == "' @open" && child["end_note"] == "''close, \"東京\"",
            "Repeated names, protected text, or closing notes changed.");
        Check(parent["state"] == "Active" && parent.Long("through_ticks") == 12_400 &&
            parent["end_ticks"] == "" && parent["end_segment"] == "" && parent["end_elapsed_seconds"] == "" &&
            parent["cutoff_reason"] == "" && parent["end_marker_ref"] == "" && parent["end_origin"] == "",
            "The checkpoint acquired a later endpoint.");
        Check(child["state"] == "Completed" && child.Long("start_ticks") == 6_100 && child.Long("end_ticks") == 6_425 &&
            child.Long("through_ticks") == 6_425 && child["start_marker_ref"] == "M0002" && child["end_marker_ref"] == "M0003" &&
            child.Real("start_elapsed_seconds") == 2 && child.Real("end_elapsed_seconds") == 6_325d / Frequency &&
            child["start_origin"] == "external" && child["start_created_at"] == begin.Created &&
            child["start_received_at"] == begin.Received && child["start_applied_at"] == begin.Applied &&
            child["end_origin"] == "manual" && child["end_created_at"] == "" && child["end_applied_at"] == end.Applied &&
            child.Long("start_frame") == 1 && child.Long("end_frame") == 5 && child["start_mission_status"] == "Playing" &&
            child["start_mission_seconds"] == "123.125" && child["start_requested_compression"] == "1.2" &&
            child["end_mission_status"] == "Paused" && child["end_requested_compression"] == "0",
            "A completed phase lost its explicit marker context or capture-relative timing.");
        Check(child.Long("inclusive_frames") == 4 && child.Long("inclusive_observed_ticks") == 325 &&
            child.Real("inclusive_mean_ticks") == 81.25 && child.Real("inclusive_fps") == 12_000d / 325 &&
            child.Long("inclusive_hitches") == 1 && child.Real("inclusive_hitches_per_minute") == 180_000d / 325 &&
            child.Long("inclusive_above_30") == 1 && child.Long("inclusive_above_60") == 2 &&
            child.Long("inclusive_above_120") == 3 && child.Real("inclusive_percent_30") == 25 &&
            child.Real("inclusive_percent_60") == 50 && child.Real("inclusive_percent_120") == 75 &&
            child.Long("inclusive_p50_ticks") == 50 && child.Long("inclusive_p95_ticks") == 150 &&
            child.Long("inclusive_p99_ticks") == 150, "Frame boundaries, budgets, rates, or ranks changed.");
        Check(parent.Long("inclusive_frames") == 6 && parent.Long("inclusive_observed_ticks") == 400 &&
            parent.Long("inclusive_elapsed_ticks") == 9_300 && parent.Long("inclusive_gap_ticks") == 8_900 &&
            parent.Real("inclusive_coverage") == 400d / 9_300 && parent.Long("exclusive_frames") == 2 &&
            parent.Long("exclusive_observed_ticks") == 75 && parent.Long("exclusive_elapsed_ticks") == 8_975 &&
            parent.Long("exclusive_minimum_ticks") == 25 && parent.Long("exclusive_maximum_ticks") == 50,
            "Parent coverage or exclusive frame attribution changed.");
        for (int i = 0; i < Metrics.Length; i++)
            Check(child.Long($"exclusive_{Metrics[i]}_first") == i + 1, "Wrong counter for " + Metrics[i]);
        Check(parent.Long("inclusive_gc_used_valid") == 3 && parent.Long("inclusive_gc_used_unavailable") == 1 &&
            parent.Real("inclusive_gc_used_coverage") == 0.75 && parent.Long("inclusive_gc_used_minimum") == 0 &&
            parent.Long("inclusive_gc_used_minimum_ticks") == 9_400 && parent.Long("inclusive_gc_used_maximum_ticks") == 3_200 &&
            parent.Long("inclusive_gc_used_net_change") == -50 && parent["exclusive_gc_used_net_change"] == "" &&
            parent["exclusive_working_set_first"] == "" && parent.Real("exclusive_working_set_coverage") == 0,
            "Lost memory timestamps, measured zero, missing readings, or comparison limits.");
        var final = Rows(history.Statistics(15_100), 2)[0];
        Check(final["state"] == "Truncated" && final["cutoff_reason"] == "Stopped" && final.Long("end_ticks") == 15_100 &&
            final.Long("end_segment") == 1 && final.Real("end_elapsed_seconds") == 5 && final["end_marker_ref"] == "" &&
            final["end_note"] == "" && final["end_applied_at"] == "", "Truncation lost its cutoff or fabricated an End.");
    }

    /// <summary>Verifies phase evidence after older raw observations leave the ring.</summary>
    private static void Rollover()
    {
        var history = new CaptureHistory(new CaptureSegment(Guid.NewGuid(), Guid.NewGuid(), 1, 1, 0),
            Frequency, RecordingMode.Continuous);
        var phases = history.Phases;
        phases.Begin(history.Bookmark(0, Frequency));
        phases.Begin(history.Bookmark(0, Frequency));
        history.RecordFrame(0, 75);
        phases.End(history.Bookmark(75, Frequency));
        for (int i = 0; i <= CaptureHistory.FrameCapacity; i++) history.RecordFrame(75 + i, 76 + i);
        int cutoff = 76 + CaptureHistory.FrameCapacity;
        phases.Begin(history.Bookmark(cutoff, Frequency));
        var rows = Rows(history.Statistics(cutoff), 3);
        Check(rows[0]["exclusive_percentile_scope"] == "retained" &&
            rows[0].Long("exclusive_percentile_count") == CaptureHistory.FrameCapacity &&
            rows[1]["inclusive_percentile_scope"] == "full" && rows[1].Long("inclusive_retained_frames") == 0 &&
            rows[1].Long("inclusive_percentile_count") == 1 && rows[1].Long("inclusive_p50_ticks") == 75 &&
            rows[2]["inclusive_percentile_scope"] == "unavailable" && rows[2].Long("inclusive_percentile_count") == 0 &&
            rows[2]["inclusive_p50_ticks"] == "" && rows[2]["inclusive_fps"] == "" && rows[2]["inclusive_coverage"] == "",
            "Raw retention, saved exact ranks, and unavailable statistics were conflated.");
    }
}
