using System;
using System.Linq;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using SeapowerUI.ViewModels;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Sounding
{
    [BepInPlugin("dev.sewerlabs.sounding", "Sounding", ProductVersion.Value)]
    public sealed class Plugin : BaseUnityPlugin
    {
        private ConfigEntry<int>? armFunctionKey, panelFunctionKey;
        private CapturePanel? panel;
        private NativeWindows? windows;
        private ViewCommand pending;
        private Guid pendingTarget;
        private bool uiFailed;
        private Guid sessionId;
        private ControlSettings? controlSettings;
        private ExternalControl? control;
        private StartupSession? session;
        private Func<StartupGate>? readKeel;
        private float nextStartupCheck;
        private bool bindKeel;
        private Task<MissionBinding>? mission;
        private float nextScenarioCheck;
        private bool detectScenario;
        private FrameHeartbeat? heartbeat;
        private Shortcut held;
        private enum Shortcut { None, Panel, Arm, Mark, Stop, Discard, Conflict }

        private void OnEnable()
        {
            ReleaseSession();
            sessionId = Guid.NewGuid();
            // Resolve once on the first LateUpdate, after loader initialization.
            bindKeel = true;
            nextStartupCheck = 0;
            held = Shortcut.None;
            pending = ViewCommand.None;
            uiFailed = false;
        }

        private string? loaderVersion;

        private void Initialize()
        {
            bindKeel = false;
            string keelVersion;
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(candidate => candidate.GetName().Name == "SeaPowerKeel");
                readKeel = KeelUiProbe.Bind(assembly?.GetType("SeaPowerKeel.Keel"), out string reason, out keelVersion);
                if (readKeel == null)
                {
                    Incompatible(reason);
                    return;
                }
            }
            catch (Exception error)
            {
                Incompatible("Keel API lookup failed: " + error.GetBaseException().Message);
                return;
            }

            loaderVersion = keelVersion;
            armFunctionKey = Config.Bind("Controls", "ArmFunctionKey", 8, new ConfigDescription(
                "Function key number (1–12) to press with Ctrl+Shift to arm Sounding when idle.",
                new AcceptableValueRange<int>(1, 12)));
            panelFunctionKey = Config.Bind("Controls", "PanelFunctionKey", armFunctionKey.Value == 9 ? 10 : 9,
                new ConfigDescription("Function key number for Ctrl+Shift to show or hide the Sounding panel.",
                    new AcceptableValueRange<int>(1, 12)));
            Logger.LogInfo($"Sounding controls initialized (Ctrl+Shift+F{armFunctionKey.Value}).");
            Logger.LogInfo($"Sounding panel shortcut is Ctrl+Shift+F{PanelKey}.");
            controlSettings ??= new ControlSettings(Config.Bind("ExternalControl", "Enabled", false,
                "Enable controlled command verification on the next launch. Leave off for ordinary play.").Value,
                Environment.GetCommandLineArgs(), Config.Bind("ExternalControl", "PollIntervalMs", 100,
                    "Verification polling interval in milliseconds. Use 100 or 200.").Value);
            if (controlSettings.Override == "conflict")
                Logger.LogWarning("Both Sounding External Control flags were supplied. External Control is disabled.");
            Logger.LogInfo($"Sounding External Control saved={controlSettings.Saved}, effective={controlSettings.Enabled}, " +
                $"override={controlSettings.Override ?? "none"}.");
            detectScenario = Config.Bind("Recording", "DetectScenario", true,
                "Detect the current game context and localized mission title during recording.").Value;
            session = new StartupSession(() =>
            {
                var scripts = typeof(MenuSystemViewModel).Assembly;
                mission = Task.Run(() => MissionBinding.Identify(scripts));
                if (controlSettings.Enabled)
                    control = new ExternalControl(Paths.BepInExRootPath, controlSettings, keelVersion, Application.version,
                        Application.unityVersion, message => Logger.LogInfo(message), message => Logger.LogWarning(message));
                Logger.LogInfo($"Sounding startup discovery complete ({Chainloader.PluginInfos.Count} BepInEx registrations).");
            }, attach: Attach, sessionId: sessionId, reserve: new SessionAllocator(Paths.BepInExRootPath).Reserve,
                warn: message => Logger.LogWarning(message),
                detect: detectScenario ? () => RetailScenario.Read(mission) : (Func<ScenarioContext>?)null);
            if (System.IO.Path.IsPathFullyQualified(Paths.BepInExRootPath))
                session.Captures.InstallationRoot = Paths.BepInExRootPath;
            var format = Config.Bind("Storage", "CaptureFormat", CaptureFormat.Compressed,
                "Save final recordings as a Compressed ZIP or an Uncompressed directory. Checkpoints stay in directories.");
            session.Captures.ReadFormat = () => format.Value;
            session.Captures.ReadManualScenario = () => windows?.Scenario ?? panel?.Scenario;
            string interval = Config.Bind("Recording", "CheckpointInterval", "",
                "Manual checkpoint interval in whole seconds, at least 30. Leave both settings blank to disable.").Value;
            string limit = Config.Bind("Recording", "CheckpointLimit", "",
                "Completed checkpoints per manual capture, 1 through 480. Blank defaults to 30 when enabled.").Value;
            if (CheckpointOptions.TryParse(interval.Length == 0 ? null : interval, limit.Length == 0 ? null : limit,
                out var options) && options.Fits(session.Captures.Clock.ReadTicks(), session.Captures.Clock.Frequency))
                session.Captures.ManualCheckpoints = options;
            else
            {
                session.Captures.ManualError = CheckpointOptions.Guidance;
                Logger.LogWarning("Manual Arm disabled. " + CheckpointOptions.Guidance);
            }
        }

        private int PanelKey => panelFunctionKey!.Value != armFunctionKey!.Value
            ? panelFunctionKey.Value : armFunctionKey.Value == 9 ? 10 : 9;

        private void Incompatible(string reason)
        {
            Logger.LogWarning($"Sounding inactive. {reason}. Install or enable Keel {KeelUiProbe.Minimum} " +
                "or newer with GetUiState(), StartupComplete, and ReportOpen, then restart Sea Power.");
            ReleaseSession();
        }

        private void Attach(CaptureSampling sampling)
        {
            if (mission != null) sampling.Mission = new MissionClock(sampling, mission);
            sampling.Counters = RetailCounters.Attach(sampling);
            // Snapshot plain values once on the main thread. The export worker never queries Unity or the loader.
            var catalog = sampling.Counters.Catalog;
            try
            {
                catalog.KeelVersion = loaderVersion;
                catalog.BepInExVersion = typeof(BaseUnityPlugin).Assembly.GetName().Version?.ToString();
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
            if (keyboard[Key.F1 + PanelKey - 1].isPressed) command = command == Shortcut.None ? Shortcut.Panel : Shortcut.Conflict;
            if (keyboard[Key.M].isPressed) command = command == Shortcut.None ? Shortcut.Mark : Shortcut.Conflict;
            if (keyboard[Key.S].isPressed) command = command == Shortcut.None ? Shortcut.Stop : Shortcut.Conflict;
            if (keyboard[Key.D].isPressed) command = command == Shortcut.None ? Shortcut.Discard : Shortcut.Conflict;
            return command;
        }

        private void LateUpdate()
        {
            if (bindKeel) Initialize();
            if (session == null || armFunctionKey == null)
                return;

            session.Captures.PollTail();
            if (detectScenario && session.Captures.IsSampling && Time.unscaledTime >= nextScenarioCheck)
            {
                nextScenarioCheck = Time.unscaledTime + 0.25f;
                session.Captures.PollScenario();
            }
            HandleInput();
            if (control != null && session != null) control.Tick(session.Captures, Time.unscaledTime);
            // Apply any manual or external termination before considering a due write.
            session?.Captures.PollCheckpoints();
            RefreshWindows();
        }

        private void Queue(ViewCommand action, Guid target)
        {
            if (pending != ViewCommand.None) return;
            pending = action;
            pendingTarget = target;
        }

        private void RefreshWindows()
        {
            if (uiFailed || session == null) return;
            try
            {
                var captures = session.Captures;
                if (panel?.Visible != true && (!captures.IsSampling || panel?.Views.ShowIndicator(captures) == false))
                {
                    if (windows != null) ReleaseWindows();
                    return;
                }
                panel ??= new CapturePanel();
                panel.ControlNotice = control?.Notice;
                var due = panel.Refresh(captures);
                if (due == CaptureView.None) return;
                windows ??= new NativeWindows(Config, Queue);
                windows.Paint(panel, captures, due);
            }
            catch (Exception error)
            {
                uiFailed = true;
                Logger.LogWarning("View refresh failed. The panel shortcut retries. " + error);
                ReleaseWindows();
            }
        }

        private void ReleaseWindows()
        {
            var current = windows;
            windows = null;
            try { current?.Dispose(); }
            catch (Exception error) { Logger.LogWarning("View cleanup failed. " + error); }
        }

        private void HandleInput()
        {
            if (session == null || readKeel == null) return;
            var action = pending;
            pending = ViewCommand.None;
            var command = ReadShortcut();
            bool pressed = held == Shortcut.None && command != Shortcut.None &&
                command != Shortcut.Conflict && Application.isFocused;
            held = command;
            bool armPressed = pressed && command == Shortcut.Arm;
            if (pressed) action = command == Shortcut.Panel ? ViewCommand.Panel : ViewCommand.None;
            else if (action != ViewCommand.None) pressed = Application.isFocused;

            // Keel updates its report in Update. Read its state here before handling any Sounding input.
            // GetUiState allocates a snapshot, so poll only while waiting for startup or on an input edge.
            if (!pressed && (session.DiscoveryComplete || Time.unscaledTime < nextStartupCheck))
                return;

            nextStartupCheck = Time.unscaledTime + 0.25f;
            StartupGate gate;
            try { gate = readKeel(); }
            catch (Exception error)
            {
                Incompatible("Keel.GetUiState() failed: " + error.GetBaseException().Message);
                return;
            }
            if (gate == StartupGate.Unreadable)
            {
                Incompatible("Keel.GetUiState() returned no state");
                return;
            }
            ArmResult result = session.Advance(gate, armPressed);
            if (pressed && !armPressed)
            {
                if (gate != StartupGate.Ready) return;
                var captures = session.Captures;
                if (action != ViewCommand.None)
                {
                    try
                    {
                        panel ??= new CapturePanel();
                        if (action == ViewCommand.Panel && uiFailed)
                        {
                            uiFailed = false;
                            panel.Views.PanelVisible = false;
                        }
                        if (windows?.Scenario is string scenario) panel.Scenario = scenario;
                        if (action == ViewCommand.Reset) windows?.Reset();
                        panel.Apply(action, pendingTarget, session, gate, Paths.BepInExRootPath);
                    }
                    catch (Exception error) { Logger.LogWarning("Sounding control failed. " + error); }
                    return;
                }
                if (command == Shortcut.Mark && captures.Mark()) Logger.LogInfo("Sounding marker recorded.");
                if (command == Shortcut.Stop && captures.Stop()) Logger.LogInfo("Sounding capture stopped.");
                if (command == Shortcut.Discard && !captures.External && captures.State == CaptureState.Frozen)
                {
                    uiFailed = false;
                    panel ??= new CapturePanel();
                    panel.RequestDiscard(captures);
                }
                return;
            }
            switch (result)
            {
                case ArmResult.Armed:
                    Logger.LogInfo("Sounding armed.");
                    break;
                case ArmResult.CaptureRetained:
                    Logger.LogInfo("Arm requires an idle recorder. Open the Sounding panel to review the current capture.");
                    break;
                case ArmResult.WaitingForStartup:
                    Logger.LogInfo("Sounding arm ignored while Keel startup is in progress.");
                    break;
                case ArmResult.ReportOwnsInput:
                    Logger.LogInfo("Sounding arm ignored while Keel's report is open.");
                    break;
            }
        }

        private void OnDisable() => ReleaseSession();

        private void OnDestroy() => ReleaseSession();

        private void OnApplicationQuit()
        {
            // Other mods may already have dismantled a second Noesis view.
            windows?.Abandon();
            ReleaseSession();
        }

        private void ReleaseSession()
        {
            bindKeel = false;
            readKeel = null;
            StartupSession? current = session;
            if (current == null)
                return;

            ReleaseWindows();
            panel = null;
            pending = ViewCommand.None;
            try { current.Dispose(); }
            finally
            {
                control?.Dispose();
                control = null;
            }
            mission = null;
            heartbeat = null;
            session = null;
            Logger.LogInfo("Sounding startup controls released.");
        }
    }
}
