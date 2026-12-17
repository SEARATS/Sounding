// Sounding · Saved library integration fixture
//
// Purpose
//   Prove that browsing works without measurements, a controller, or a live player.
// Responsibilities
//   Exercise recorded dates, ordering, filtering, conflicts, and live identity selection.
// Design references
//   Sections 32–36, 39, 87–88, and 148.

using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Cli.Tests;

internal sealed partial class LiveFixture
{
    /// <summary>Writes only metadata. A successful listing must never imply successful validation.</summary>
    private async Task RecordingsAsync()
    {
        string root = Directory.CreateDirectory(Path.Combine(game.GameDirectory, "BepInEx", "Sounding", "Captures")).FullName;
        Directory.CreateDirectory(Path.Combine(root, "S0002_empty", "S0002-C0001.checkpoints", ".partial"));
        Directory.CreateDirectory(Path.Combine(root, "S0002_empty", "S0002-C0001"));
        Check((await Run("captures"))["total"]!.GetValue<int>() == 0, "Included an empty final.");
        Check((await Run("sessions"))["total"]!.GetValue<int>() == 0, "Included an empty session.");
        await Run("inspect", 1, "target_not_found");
        await Run("inspect --session 2", 1, "no_published_data");
        await Run("inspect --capture current", 1, "session_unavailable");
        await Run("inspect --capture 1", 2, "invalid_parameters");
        await Run("inspect --exclusive", 2, "invalid_parameters");
        await Run("validate --path copy --capture first", 2, "invalid_parameters");
        await Run("captures --since 2024-06-02 --until 2024-06-01", 2, "invalid_parameters");

        var time = new DateTimeOffset(2024, 6, 1, 23, 59, 59, TimeSpan.FromHours(-6));
        void Save(int number, Guid sid, Guid cid, string suffix, string schema = "2.0")
        {
            string name = $"S0001-C{number:D4}";
            var dir = Directory.CreateDirectory(Path.Combine(root, "S0001_fixture", name + "_" + suffix));
            var metadata = new JsonObject
            {
                ["schema_version"] = schema, ["kind"] = "final", ["session_guid"] = sid, ["capture_guid"] = cid,
                ["session_ref"] = "S0001", ["capture_ref"] = name, ["utc_anchor"] = time.UtcDateTime,
                ["session_start_local"] = time, ["capture_start_local"] = time, ["frequency_hz"] = 1000,
                ["origin_ticks"] = 0, ["start_ticks"] = 0, ["cutoff_ticks"] = 1000,
                ["outcome"] = "completed", ["phase_count"] = 2, ["mode"] = "continuous", ["preset"] = "baseline",
                ["scenario"] = "West", ["capture_name"] = suffix
            };
            File.WriteAllText(Path.Combine(dir.FullName, "manifest.json"), metadata.ToJsonString());
        }

        for (int i = 9980; i < 10000; i++) Save(i, session, Guid.NewGuid(), i == 9980 ? "Original" : "Repeated");
        Save(10000, session, capture, "Recent");
        var page = await Run("captures");
        Check(page["returned"]!.GetValue<int>() == 20 && page["total"]!.GetValue<int>() == 21 &&
            page["captures"]![0]!["capture_guid"]!.ToString() == capture.ToString(), "Numeric order or default limit.");
        var result = await Run("captures --session s1 --since 2024-06-01 --until 2024-06-01 --search rigi " +
            "--state completed --preset baseline --mode continuous --availability final --has-phases true --annotated false --limit 1");
        Check(result["total"]!.GetValue<int>() == 1 && result["captures"]![0]!["name"]!.ToString() == "Original",
            "Filters must precede limits and use recorded calendar days.");
        Check((await Run($"captures --session {session:N} --all"))["returned"]!.GetValue<int>() == 21, "Session GUID.");
        Check((await Run("sessions --since 2024-06-02"))["total"]!.GetValue<int>() == 0, "Used UTC day.");
        foreach (string key in new[] { "previous", "first", "S1-C9999", "C9999 --session 1" })
            await Run("validate --capture " + key, 1, "recording_invalid");
        Check(queries == 0, "Saved selectors queried the recorder.");
        Set(Snapshot(session, 1, capture: capture, state: "armed"));
        Check((await Run("captures --session current --state recording"))["total"]!.GetValue<int>() == 1,
            "Live recording identity.");
        await Run("inspect --capture current", 1, "recording_invalid");
        Set(Snapshot(session, 1, capture: Guid.NewGuid(), state: "armed"));
        await Run("validate --capture current", 1, "no_published_data");
        Check(queries == 3, "Each current selection requires exactly one observation.");
        File.Delete(path);

        var latest = new RecordingSelection(capture: "latest");
        var pinned = latest.Resolve(root);
        var first = Guid.Parse("12345678-0000-4000-a000-000000000001");
        Save(10002, session, first, "航海");
        Check(pinned.Capture == capture && latest.Resolve(root).Capture == first && pinned.Path != latest.Resolve(root).Path,
            "A new publication must not retarget the previously pinned selection.");
        Check((await Run("captures --search 航海"))["total"]!.GetValue<int>() == 1, "Unicode metadata search.");
        Check(new RecordingSelection(capture: "12345678").Resolve(root).Capture == first, "Numeric GUID prefix.");
        Save(10003, session, Guid.Parse("12345678-0000-4000-a000-000000000002"), "Also");
        await Run("inspect --capture 12345678", 1, "ambiguous_target");
        Save(10000, Guid.NewGuid(), Guid.NewGuid(), "Other");
        Check((await Run("inspect --capture s1-c10000", 1, "ambiguous_target"))["candidates"]!.AsArray().Count == 2,
            "Distinct GUIDs must survive a reference conflict.");
        await Run("captures --session S1", 1, "ambiguous_target");
        await Run($"validate --capture {capture}", 1, "recording_invalid");
        Save(10001, session, Guid.NewGuid(), "Future", "99.0");
        await Run("validate --capture S1-C10001", 1, "recording_incompatible");
        Check(!(await Run("captures"))["complete"]!.GetValue<bool>(), "Missing incomplete listing flag.");
    }
}
