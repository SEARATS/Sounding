using Sounding;

internal static class LifecycleFixtures
{
    internal static void Run()
    {
        int discoveries = 0;
        using var modern = new StartupSession(() => discoveries++);
        var read = KeelUiProbe.Bind(typeof(ModernKeel), out _) ?? throw new InvalidDataException("Missing Keel UI state binding.");

        ModernKeel.State = new(false, false);
        Check(modern.Advance(read(), true) == ArmResult.WaitingForStartup && discoveries == 0, "Startup blocks input and discovery");
        ModernKeel.State = new(true, true);
        Check(modern.Advance(read(), true) == ArmResult.ReportOwnsInput && discoveries == 0, "Keel report owns input");
        ModernKeel.State = new(true, false);
        Check(modern.Advance(read(), false) == ArmResult.None && discoveries == 1 && !modern.Armed, "Readiness discovers once without arming");
        Check(modern.Advance(read(), true) == ArmResult.Armed && discoveries == 1, "Ready session arms without rediscovery");
        ModernKeel.State = new(true, true);
        Check(modern.Advance(read(), true) == ArmResult.ReportOwnsInput && modern.Armed, "Open report preserves existing arm state");
        ModernKeel.State = new(true, false);
        Check(modern.Advance(read(), true) == ArmResult.CaptureRetained && modern.Armed, "Repeated Arm lost the recording");
        Check(modern.Captures.Cancel(), "Explicit Cancel failed");
        Check(modern.Advance(read(), true) == ArmResult.Armed, "Session can arm again");
        modern.Dispose();
        modern.Dispose();
        Check(!modern.Armed && !modern.DiscoveryComplete && modern.Advance(read(), true) == ArmResult.None && discoveries == 1,
            "Repeated disposal releases an armed session and ignores later input");
        using var reloaded = new StartupSession(() => discoveries++);
        Check(reloaded.Advance(read(), true) == ArmResult.Armed && discoveries == 2, "Reload starts a fresh session");

        foreach (string version in new[] { "", "0.9", "0.9.", "0.9.0-beta", "0.9.0.0.1", " 0.9.0", "0.8.99" })
        {
            ModernKeel.Version = version;
            Check(KeelUiProbe.Bind(typeof(ModernKeel), out _) == null, $"Accepted invalid or old Keel '{version}'.");
        }
        ModernKeel.Version = "0.10.0";
        Check(KeelUiProbe.Bind(typeof(ModernKeel), out _)?.Invoke() == StartupGate.Ready, "Later compatible Keel rejected.");
        ModernKeel.Version = "0.9.0";
        Check(KeelUiProbe.Bind(typeof(BrokenKeel), out _) == null, "Accepted an unreadable public input flag.");
        Console.WriteLine("PASS Keel version, public API, startup, report input, and repeated teardown");
    }

    private static void Check(bool pass, string scenario)
    {
        if (!pass)
            throw new InvalidDataException(scenario);
    }

    private sealed record UiState(bool StartupComplete, bool ReportOpen);

    private static class ModernKeel
    {
        public static string Version = "0.9.0";
        internal static UiState State { get; set; } = new(false, false);
        public static UiState GetUiState() => State;
    }

    private sealed class BrokenKeel
    {
        public const string Version = "1.0.0";
        public static BrokenKeel GetUiState() => new();
        public bool StartupComplete => true;
        public bool ReportOpen { private get; set; }
    }
}
