// Sounding · Controlled retail client verification
//
// Purpose
//   Check the native client against the same staged plugin on Windows and under Proton.
// Responsibilities
//   Use only a fresh test session, hold a real Export on the rig's writer gate,
//   observe it from another controller, and verify release and sequence continuity.
// Related components
//   The separate rig helper delays the first export worker and records the invocation count.

using System.Text.Json;
using static Sounding.Client.Tests.Fixture;

namespace Sounding.Client.Tests;

internal static class RetailFixture
{
    /// <summary>Refuses a non-test session before sending any requests.</summary>
    internal static async Task RunAsync(string steam, string runningGame)
    {
        var installed = Installation.Open(runningGame);
        string observedPath = File.ReadAllText(Path.Combine(installed.GameDirectory, "BepInEx", "Sounding", "probe", "player-path"));
        var installation = Installation.Discover(steam, runningGame, OperatingSystem.IsLinux() ? observedPath : null);
        Check(Installation.Discover(runningGameDirectory: runningGame).GameDirectory == installation.GameDirectory,
            "Default Steam discovery disagrees with the running installation.");
        string gate = Path.Combine(installation.GameDirectory, "BepInEx", "Sounding", "probe", "gate104");
        Check(File.Exists(gate), "Missing test-only export gate.");
        var client = new ControlClient(installation, Guid.NewGuid());
        var observer = new ControlClient(installation, Guid.NewGuid());
        var first = await client.ReadSnapshotAsync();
        Check(first.NextSequence == 1 && first.State == "idle" && first.Ready && first.Enabled &&
            first.Data.GetProperty("sounding_version").GetString() == ControlClient.Version, "Expected a fresh test session.");
        Console.WriteLine($"PASS native Steam discovery, active game match, and fresh session {ControlClient.Version}");

        async Task<SessionSnapshot> Current()
        {
            var current = await client.ReadSnapshotAsync();
            Check(current.SessionId == first.SessionId, "Test session changed.");
            return current;
        }

        var start = await client.SendAsync(await Current(), "start", JsonSerializer.SerializeToElement(new
        {
            mode = "continuous", name = "Client verification", preset = "baseline"
        }));
        Confirm(start, 1);
        var armed = await Current();
        Check(armed.CaptureId.HasValue && armed.CaptureId == start.Response!.Value.GetProperty("result").GetProperty("capture_guid").GetGuid(),
            "Start did not allocate the selected capture.");
        Confirm(await client.SendAsync(armed, "mark", JsonSerializer.SerializeToElement(new { label = "Client marker" })), 2);
        Confirm(await client.SendAsync(await Current(), "freeze"), 3);
        Console.WriteLine("PASS Start, Mark, and Freeze with pinned identities");
        for (int i = 4; i < 42; i++) Confirm(await observer.ObserveAsync(await Current()), i);
        var frozen = await Current();
        Check(frozen.State == "frozen" && frozen.NextSequence == 42, "Unexpected export target.");
        var export = client.SendAsync(frozen, "export");
        await Task.Delay(TimeSpan.FromMilliseconds(5600));
        var writing = await Current();
        Check(writing.State == "writing" && !export.IsCompleted, "The test gate must hold Export past the slot wait.");
        var status = await observer.ObserveAsync(writing);
        var capabilities = await observer.ObserveAsync(await Current(), true);
        Confirm(status, 43);
        Confirm(capabilities, 44);
        var pending = writing.Data.GetProperty("pending_operation").GetProperty("request_guid").GetGuid();
        foreach (var exchange in new[] { status, capabilities })
        {
            var observed = exchange.Response!.Value.GetProperty("result");
            Check(observed.GetProperty("recorder_state").GetString() == "writing" &&
                observed.GetProperty("pending_operation").GetProperty("request_guid").GetGuid() == pending &&
                observed.GetProperty("state_revision").GetInt64() == writing.Revision, "Observer displaced the pending export.");
        }
        Check(!export.IsCompleted, "Export completed before the live observations.");
        var premature = await client.SendAsync(await Current(), "finish");
        Check(premature.Verified && premature.Outcome == "rejected" && premature.ReasonCode == "invalid_recorder_state" &&
            premature.Request.Sequence == 45, "Finish during Writing must be rejected.");
        Console.WriteLine("PASS Writing past 5 s, Status 43, Capabilities 44, and rejected Finish 45");

        var published = await export;
        Confirm(published, 42);
        Check(published.Request.RequestId == pending && File.ReadAllText(gate).Trim() == "1", "Repeated export worker.");
        var completed = await Current();
        Check(completed.State == "frozen" && completed.NextSequence == 46, "Late export changed progress or released.");
        var lookup = await client.SendAsync(completed, "recover", original: published.Request);
        Confirm(lookup, 46);
        Check(lookup.Response!.Value.GetProperty("recovery_source").GetString() == "retained_result", "Missing export replay.");
        Confirm(await client.SendAsync(await Current(), "finish"), 47);
        var idle = await Current();
        Check(idle.State == "idle" && idle.NextSequence == 48 && idle.ControllerId == null &&
            idle.CaptureId == null && File.ReadAllText(gate).Trim() == "1", "Release or replay failed.");
        Console.WriteLine("PASS single late Export 42, retained lookup 46, Finish 47, and Idle with 48 next");
    }

    /// <summary>Checks both protocol verification and the expected successful command outcome.</summary>
    private static void Confirm(Exchange exchange, int sequence) =>
        Check(exchange.Verified && exchange.Outcome == "succeeded" && exchange.Request.Sequence == sequence,
            $"Expected {sequence}, observed {exchange.Request.Sequence} {exchange.Outcome} {exchange.ReasonCode} {exchange.LocalDiagnostic?.Code}.");
}
