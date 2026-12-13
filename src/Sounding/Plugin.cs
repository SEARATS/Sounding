using System;
using System.Linq;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using SeapowerUI.ViewModels;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Sounding
{
    [BepInPlugin("dev.sewerlabs.sounding", "Sounding", Plugin.Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Version = "0.1.0";
        private ConfigEntry<int>? armFunctionKey;
        private StartupSession? session;
        private Func<StartupGate>? readKeel;
        private float nextStartupCheck;
        private bool probedKeel;
        private bool retryKeelOnPress;
        private Task<MissionBinding>? mission;
        private FrameHeartbeat? heartbeat;
        private Shortcut held;
        private enum Shortcut { None, Arm, Mark, Stop, Discard, Conflict }

        private void Awake()
        {
            armFunctionKey = Config.Bind("Controls", "ArmFunctionKey", 8, new ConfigDescription(
                "Function key number (1–12) to press with Ctrl+Shift to arm or disarm Sounding.",
                new AcceptableValueRange<int>(1, 12)));
            Logger.LogInfo($"Sounding controls initialized (Ctrl+Shift+F{armFunctionKey.Value}).");
        }

        private void OnEnable()
        {
            ReleaseSession();
            session = new StartupSession(() =>
            {
                var scripts = typeof(MenuSystemViewModel).Assembly;
                mission = Task.Run(() => MissionBinding.Identify(scripts));
                Logger.LogInfo($"Sounding startup discovery complete ({Chainloader.PluginInfos.Count} BepInEx registrations).");
            }, attach: Attach);

            nextStartupCheck = 0;
            probedKeel = false;
            held = Shortcut.None;
        }

        private void Attach(CaptureSampling sampling)
        {
            if (mission != null) sampling.Mission = new MissionClock(sampling, mission);
            sampling.Counters = RetailCounters.Attach(sampling);
            // Snapshot plain values once on the main thread. The export worker never queries Unity or the loader.
            var catalog = sampling.Counters.Catalog;
            try
            {
                catalog.GameVersion = Application.version;
                catalog.Width = Screen.width;
                catalog.Height = Screen.height;
                catalog.FrameCap = Application.targetFrameRate;
                catalog.VSync = QualitySettings.vSyncCount;
            }
            catch (Exception) { /* Display metadata is optional. */ }
            try { catalog.PluginIds = Chainloader.PluginInfos.Keys.ToArray(); }
            catch (Exception) { /* A changing registry cannot prevent capture. */ }
            heartbeat = new FrameHeartbeat(sampling);
        }

        private void Update() => heartbeat?.Update();

        private Shortcut ReadShortcut()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.ctrlKey.isPressed || !keyboard.shiftKey.isPressed)
                return Shortcut.None;
            var command = keyboard[Key.F1 + (armFunctionKey!.Value - 1)].isPressed ? Shortcut.Arm : Shortcut.None;
            if (keyboard[Key.M].isPressed) command = command == Shortcut.None ? Shortcut.Mark : Shortcut.Conflict;
            if (keyboard[Key.S].isPressed) command = command == Shortcut.None ? Shortcut.Stop : Shortcut.Conflict;
            if (keyboard[Key.D].isPressed) command = command == Shortcut.None ? Shortcut.Discard : Shortcut.Conflict;
            return command;
        }

        private void LateUpdate()
        {
            if (session == null || armFunctionKey == null)
                return;

            session.Captures.PollTail();
            var command = ReadShortcut();
            bool pressed = held == Shortcut.None && command != Shortcut.None &&
                command != Shortcut.Conflict && Application.isFocused;
            held = command;
            bool armPressed = pressed && command == Shortcut.Arm;

            if (!probedKeel || (pressed && retryKeelOnPress))
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(candidate => candidate.GetName().Name == "SeaPowerKeel");
                Type? keel = assembly?.GetType("SeaPowerKeel.Keel");
                readKeel = KeelUiProbe.Bind(keel);
                // A loaded type cannot gain GetUiState. Retry only if Keel could still arrive.
                retryKeelOnPress = keel == null;
                if (!probedKeel && readKeel == null)
                    Logger.LogInfo("Keel UI state API unavailable. Arm Sounding manually from the main menu.");
                probedKeel = true;
            }

            // Keel updates its report in Update. Read its state here before handling any Sounding input.
            // GetUiState allocates a snapshot, so poll only while waiting for startup or on an input edge.
            if (!pressed && (readKeel == null || session.DiscoveryComplete || Time.unscaledTime < nextStartupCheck))
                return;

            nextStartupCheck = Time.unscaledTime + 0.25f;
            StartupGate gate = readKeel?.Invoke() ?? StartupGate.ManualOnly;
            if (pressed && !armPressed)
            {
                if (gate != StartupGate.Ready && gate != StartupGate.ManualOnly) return;
                var captures = session.Captures;
                if (command == Shortcut.Mark && captures.Mark()) Logger.LogInfo("Sounding marker recorded.");
                if (command == Shortcut.Stop && captures.Stop()) Logger.LogInfo("Sounding capture stopped.");
                if (command == Shortcut.Discard && captures.Frozen is FrozenCapture frozen &&
                    captures.Discard(frozen.LastSegment.CaptureId)) Logger.LogInfo("Sounding capture discarded.");
                return;
            }
            bool atMainMenu = gate == StartupGate.ManualOnly && session.Captures.State == CaptureState.Idle && AtMainMenu();
            ArmResult result = session.Advance(gate, armPressed, atMainMenu);
            switch (result)
            {
                case ArmResult.Armed:
                    Logger.LogInfo(gate == StartupGate.ManualOnly ? "Sounding armed manually at the main menu." : "Sounding armed.");
                    break;
                case ArmResult.Disarmed:
                    Logger.LogInfo("Sounding disarmed.");
                    break;
                case ArmResult.CaptureRetained:
                    Logger.LogInfo("Finish or discard the frozen capture before arming again.");
                    break;
                case ArmResult.CleanupRetried:
                    Logger.LogInfo("Sounding capture cleanup retried.");
                    break;
                case ArmResult.WaitingForStartup:
                    Logger.LogInfo("Sounding arm ignored while Keel startup is in progress.");
                    break;
                case ArmResult.ReportOwnsInput:
                    Logger.LogInfo("Sounding arm ignored while Keel's report is open.");
                    break;
                case ArmResult.NeedsMainMenu:
                    Logger.LogInfo("Sounding manual arming requires the main menu.");
                    break;
                case ArmResult.Unreadable:
                    Logger.LogWarning("Sounding arm ignored because Keel's UI state could not be read.");
                    break;
            }
        }

        private static bool AtMainMenu()
        {
            if (SceneManager.GetSceneByName("mission").isLoaded || SceneManager.GetSceneByName("linear-campaign").isLoaded)
                return false;

            var menu = UnityEngine.Object.FindFirstObjectByType<MenuSystemViewModel>();
            return menu != null && menu.CurrentWindow?.GetType().FullName == "SeapowerUI.MainMenuView";
        }

        private void OnDisable() => ReleaseSession();

        private void OnDestroy() => ReleaseSession();

        private void OnApplicationQuit() => ReleaseSession();

        private void ReleaseSession()
        {
            StartupSession? current = session;
            if (current == null)
                return;

            current.Dispose();
            mission = null;
            heartbeat = null;
            session = null;
            Logger.LogInfo("Sounding startup controls released.");
        }
    }
}
