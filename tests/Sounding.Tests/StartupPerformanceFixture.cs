// Sounding · Startup work tests
//
// Purpose
//   Detect repeated assembly scans, unnecessary state reads, and lingering hooks.
// Responsibilities
//   Drive real plugin callbacks with counted substitutes across incompatible, idle, and active states.

using System.Reflection;
using Sounding;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.LowLevel;
using UnityEngine.SceneManagement;

internal static class StartupPerformanceFixture
{
    /// <summary>Isolates the installation root for startup and shortcut checks.</summary>
    internal static void Run()
    {
        string root = WriterFixture.Scratch();
        BepInEx.Paths.BepInExRootPath = root;
        try { Exercise(root); }
        finally
        {
            BepInEx.Paths.BepInExRootPath = "";
            Directory.Delete(root, true);
        }
    }

    /// <summary>Measures discovery, readiness polling, focused input, and cutoff on quiet frames.</summary>
    private static void Exercise(string root)
    {
        var plugin = new Plugin(_ => null);
        int scans = HarmonyLib.Harmony.Reads;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        Action Message(string name) => typeof(Plugin).GetMethod(name, flags)!.CreateDelegate<Action>(plugin);
        StartupSession? Session() => (StartupSession?)typeof(Plugin).GetField("session", flags)!.GetValue(plugin);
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
        var warnings = plugin.Logger.Warnings;
        int searches = domain.Searches;
        int sets = PlayerLoop.Sets;
        var originalLoop = PlayerLoop.Current;
        int focusReads = Application.FocusReads;
        enable();
        disable();
        Frame(true);
        Require(domain.Searches == searches, "Disabled plugin resolved Keel.");

        void Reject(Type? type, string diagnostic)
        {
            domain.KeelType = type;
            int before = warnings.Count;
            enable();
            for (int i = 0; i < 10_000; i++) Frame(false);
            Press();
            Keyboard.current.HeldKey = Key.F1 + 8;
            Press();
            Keyboard.current.HeldKey = Key.F1 + 7;
            Require(domain.Searches == ++searches && Application.FocusReads == focusReads &&
                PlayerLoop.Sets == sets && !SceneManager.Subscribed && NativeWindows.Last == null && Session() == null,
                $"Unsupported Keel {type} searched again, activated, or retained a hook.");
            Require(warnings.Count == before + 1 && warnings[^1].Contains(diagnostic) && warnings[^1].Contains("0.9.0"),
                $"Missing or repeated diagnostic for {type}.");
            disable();
            disable();
        }

        Reject(null, "not found");
        Reject(typeof(LegacyKeel), "GetUiState");
        ModernKeel.Version = "0.8.9";
        Reject(typeof(ModernKeel), "too old");
        ModernKeel.Version = "invalid";
        Reject(typeof(ModernKeel), "malformed");
        Require(ModernKeel.Reads == 0, "Old or malformed Keel was polled.");
        ModernKeel.Version = "0.9.0";
        ModernKeel.Missing = true;
        Reject(typeof(ModernKeel), "no state");
        ModernKeel.Missing = false;
        ModernKeel.Reads = 0;
        enable();
        Frame(false);
        Require(domain.Searches == ++searches && ModernKeel.Reads == 1, "Re-enable did not bind and poll once.");
        ModernKeel.Ready = true;
        for (int i = 0; i < 15; i++) Frame(false);
        Require(ModernKeel.Reads == 1 && Session()?.DiscoveryComplete == false, "Polled before 250 ms elapsed.");
        Frame(false);
        Require(ModernKeel.Reads == 2 && Session()?.DiscoveryComplete == true, "Missed readiness at the next poll.");
        for (int i = 0; i < 10_000; i++) Frame(false);
        Require(domain.Searches == searches && ModernKeel.Reads == 2 && Application.FocusReads == focusReads,
            "A settled idle frame performed assembly lookup, snapshot, or focus work.");

        Require(HarmonyLib.Harmony.Reads == scans + 1 && plugin.Methods != null, "Expected one ready catalog.");
        Application.Focused = false;
        Press();
        Require(ModernKeel.Reads == 2, "An unfocused shortcut reached Keel.");
        var id = Session()!.Captures.Id;
        Require(id != Guid.Empty && Session()!.Captures.SessionRef == null &&
            !Directory.EnumerateFileSystemEntries(root).Any(), "Idle or rejected input touched allocation state.");
        Application.Focused = true;
        PlayerLoop.Current = new PlayerLoopSystem { subSystemList = [new() { type = typeof(UnityEngine.PlayerLoop.TimeUpdate) }] };
        Press();
        Frame(true);
        Require(ModernKeel.Reads == 3 && Session()?.Armed == true && PlayerLoop.Sets == sets + 1 &&
                SceneManager.Subscribed, "Focused shortcut did not arm exactly once.");
        Require(Session()!.Captures.CaptureRef == "S0001-C0001" &&
            !Directory.EnumerateDirectories(Path.Combine(root, "Sounding")).Any(),
            "Manual shortcut failed to reserve independently of control and export storage.");
        for (int i = 0; i < 1000; i++) Frame(false);
        Require(HarmonyLib.Harmony.Reads == scans + 1, "Sampling repeated discovery.");
        var previous = plugin.Methods!;
        Require(plugin.RescanMethods().Revision == 2 && previous.Revision == 1 &&
            HarmonyLib.Harmony.Reads == scans + 2, "Explicit scan must publish once.");
        ModernKeel.Throw = true;
        Press();
        Press();
        Require(ModernKeel.Reads == 4 && plugin.Methods == null && Session() == null && !SceneManager.Subscribed && NativeWindows.Last == null &&
            PlayerLoop.Sets == sets + 2 && PlayerLoop.Current.subSystemList!.Length == 1 &&
            warnings[^1].Contains("fixture failure"), "Failing live API left a hook or kept polling.");
        disable();
        Message("OnDestroy")();
        PlayerLoop.Current = originalLoop;

        // A settled Keel gate returns early on ordinary frames. Tail cleanup must still run.
        ModernKeel.Throw = false;
        ModernKeel.Version = "0.10.0";
        enable();
        Frame(false);
        Require(HarmonyLib.Harmony.Reads == scans + 3 && plugin.Methods?.Revision == 1 && Session()?.DiscoveryComplete == true, "Compatible later Keel failed after re-enable.");
        Require(Session()!.Captures.Id != id && Session()!.Captures.SessionRef == null,
            "Re-enable reused the session identity.");
        long now = 0;
        using var startup = new StartupSession(() => { }, new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch));
        startup.Advance(StartupGate.Ready, true);
        startup.Captures.Freeze();
        Session()!.Dispose();
        typeof(Plugin).GetField("session", flags)!.SetValue(plugin, startup);
        now = 2001;
        Frame(false);
        Require(startup.Captures.Frozen?.CutoffTicks == 2000 && ModernKeel.Reads == 5,
            "A quiet plugin frame missed the cutoff or polled Keel again.");
        disable();
        Console.WriteLine("PASS one startup catalog per enable, one explicit refresh, no automatic rescans over 1,000 armed frames, inactive and settled idle work (10,000 frames each), startup polling, input edges, and hook cleanup");
    }

    /// <summary>Reports unexpected work or a missed callback effect.</summary>
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    private static class LegacyKeel { public const string Version = "0.10.0"; }
    private sealed record UiState(bool StartupComplete, bool ReportOpen);

    private static class ModernKeel
    {
        public static string Version = "0.9.0";
        internal static int Reads;
        internal static bool Ready, Missing, Throw;

        /// <summary>Counts state reads and simulates missing or throwing Keel responses.</summary>
        public static UiState? GetUiState()
        {
            Reads++;
            if (Throw) throw new InvalidOperationException("fixture failure");
            return Missing ? null : new UiState(Ready, false);
        }
    }
}
