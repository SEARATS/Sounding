using System.Reflection;
using Sounding;
using UnityEngine;
using UnityEngine.InputSystem;

internal static class StartupPerformanceFixture
{
    internal static void Run()
    {
        var plugin = new Plugin();
        Action Message(string name) => typeof(Plugin)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(plugin);
        var enable = Message("OnEnable");
        var disable = Message("OnDisable");
        var tick = Message("LateUpdate");

        void Frame(bool shortcutHeld)
        {
            Keyboard.current.ShortcutHeld = shortcutHeld;
            Time.unscaledTime += 1f / 64;
            tick();
        }

        void Press()
        {
            Frame(false);
            Frame(true);
        }

        var domain = Sounding.AppDomain.CurrentDomain;
        Message("Awake")();
        enable();
        for (int i = 0; i < 10_000; i++)
            Frame(false);
        Require(domain.Searches == 1 && Application.FocusReads == 0, "Idle searched again for absent Keel or queried focus.");

        Press();
        Require(domain.Searches == 2, "An explicit shortcut did not retry missing Keel.");
        domain.KeelType = typeof(LegacyKeel);
        Press();
        for (int i = 0; i < 12; i++)
            Press();
        Require(domain.Searches == 3, "Legacy Keel was missed or searched for again after binding.");

        disable();
        domain.KeelType = typeof(ModernKeel);
        enable();
        Frame(false);
        Require(domain.Searches == 4 && ModernKeel.Reads == 1, "Re-enable did not bind and poll the new loader once.");
        ModernKeel.Ready = true;
        for (int i = 0; i < 15; i++)
            Frame(false);
        Require(ModernKeel.Reads == 1, "Startup was polled again before 250 ms elapsed.");
        Frame(false);
        Require(ModernKeel.Reads == 2, "Startup readiness was not checked at the next poll.");
        int focusReads = Application.FocusReads;
        for (int i = 0; i < 10_000; i++)
            Frame(false);
        Require(domain.Searches == 4 && ModernKeel.Reads == 2 && Application.FocusReads == focusReads,
            "A settled idle frame performed assembly lookup, snapshot, or focus work.");

        Application.Focused = false;
        Press();
        Require(ModernKeel.Reads == 2, "An unfocused shortcut reached Keel.");
        Application.Focused = true;
        Press();
        Frame(true);
        Require(ModernKeel.Reads == 3, "A focused shortcut must read exactly one fresh snapshot until released.");
        disable();

        // A settled Keel gate returns early on ordinary frames. Tail cleanup must still run.
        long now = 0;
        using var startup = new StartupSession(() => { }, new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch));
        startup.Advance(StartupGate.Ready, true);
        startup.Captures.Freeze();
        typeof(Plugin).GetField("session", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(plugin, startup);
        now = 2001;
        Frame(false);
        Require(startup.Captures.Frozen?.CutoffTicks == 2000 && ModernKeel.Reads == 3,
            "A quiet plugin frame missed the cutoff or polled Keel again.");
        disable();
        Console.WriteLine("PASS startup polling, idle work counts, legacy lookup reuse, and shortcut edges");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException(message);
    }

    private sealed class LegacyKeel { }
    private sealed record UiState(bool StartupComplete, bool ReportOpen);

    private static class ModernKeel
    {
        internal static int Reads;
        internal static bool Ready;

        public static UiState GetUiState()
        {
            Reads++;
            return new UiState(Ready, false);
        }
    }
}
