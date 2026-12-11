using Sounding;

internal static class LifecycleFixtures
{
    internal static void Run()
    {
        int discoveries = 0;
        using var modern = new StartupSession(() => discoveries++);
        var read = KeelUiProbe.Bind(typeof(ModernKeel)) ?? throw new InvalidDataException("Missing Keel UI state binding.");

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
        Check(modern.Advance(read(), true) == ArmResult.Disarmed && !modern.Armed, "Closing report restores input");
        Check(modern.Advance(read(), true) == ArmResult.Armed, "Session can arm again");
        modern.Dispose();
        modern.Dispose();
        Check(!modern.Armed && !modern.DiscoveryComplete && modern.Advance(read(), true) == ArmResult.None && discoveries == 1,
            "Repeated disposal releases an armed session and ignores later input");
        using var reloaded = new StartupSession(() => discoveries++);
        Check(reloaded.Advance(read(), true) == ArmResult.Armed && discoveries == 2, "Reload starts a fresh session");

        Check(KeelUiProbe.Bind(typeof(LegacyKeel)) == null, "Older Keel selects manual arming");
        using var legacy = new StartupSession(() => discoveries++);
        Check(legacy.Advance(StartupGate.ManualOnly, false, atMainMenu: true) == ArmResult.None && discoveries == 2,
            "Older Keel waits for explicit input even at the menu");
        Check(legacy.Advance(StartupGate.ManualOnly, true) == ArmResult.NeedsMainMenu && discoveries == 2,
            "Older Keel blocks arming outside the menu");
        Check(legacy.Advance(StartupGate.ManualOnly, true, atMainMenu: true) == ArmResult.Armed && discoveries == 3,
            "Older Keel discovers and arms on menu input");
        Check(legacy.Advance(StartupGate.ManualOnly, true) == ArmResult.Disarmed, "An armed session can disarm outside the menu");

        var broken = KeelUiProbe.Bind(typeof(BrokenKeel));
        Check(broken?.Invoke() == StartupGate.Unreadable && legacy.Advance(StartupGate.Unreadable, true) == ArmResult.Unreadable,
            "An unreadable modern API blocks input");
        Console.WriteLine("PASS startup, report input, legacy manual arm, and repeated teardown");
    }

    private static void Check(bool pass, string scenario)
    {
        if (!pass)
            throw new InvalidDataException(scenario);
    }

    private sealed record UiState(bool StartupComplete, bool ReportOpen);

    private static class ModernKeel
    {
        internal static UiState State { get; set; } = new(false, false);
        public static UiState GetUiState() => State;
    }

    private static class LegacyKeel { }

    private static class BrokenKeel
    {
        public static UiState GetUiState() => throw new InvalidOperationException();
    }
}
