using System;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using SeapowerUI.ViewModels;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Sounding
{
    [BepInPlugin("dev.sewerlabs.sounding", "Sounding", "0.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private ConfigEntry<int>? armFunctionKey;
        private StartupSession? session;
        private Func<StartupGate>? readKeel;
        private float nextStartupCheck;
        private bool probedKeel;
        private bool retryKeelOnPress;
        private bool armHeldLastFrame;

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
                Logger.LogInfo($"Sounding startup discovery complete ({Chainloader.PluginInfos.Count} BepInEx registrations)."));
            nextStartupCheck = 0;
            probedKeel = false;
            armHeldLastFrame = false;
        }

        private void LateUpdate()
        {
            if (session == null || armFunctionKey == null)
                return;

            session.Captures.PollTail();
            Keyboard? keyboard = Keyboard.current;
            bool armHeld = keyboard != null && keyboard.ctrlKey.isPressed && keyboard.shiftKey.isPressed &&
                keyboard[Key.F1 + (armFunctionKey.Value - 1)].isPressed && Application.isFocused;
            bool armPressed = armHeld && !armHeldLastFrame;
            armHeldLastFrame = armHeld;

            if (!probedKeel || (armPressed && retryKeelOnPress))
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
            if (!armPressed && (readKeel == null || session.DiscoveryComplete || Time.unscaledTime < nextStartupCheck))
                return;

            nextStartupCheck = Time.unscaledTime + 0.25f;
            StartupGate gate = readKeel?.Invoke() ?? StartupGate.ManualOnly;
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
            session = null;
            Logger.LogInfo("Sounding startup controls released.");
        }
    }
}
