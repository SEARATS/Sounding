// Sounding · BepInEx entry point
//
// Purpose
//   Coordinate Keel startup, Unity callbacks, and the lifetime of one enabled session.
// Responsibilities
//   Gate input, attach capture providers, dispatch controls, and refresh independent windows.
// Threading and performance
//   Unity owns the session. Script identification runs separately from game-state reads.

using System;
using System.IO;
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
    /// <summary>Hosts Sounding in the Windows player, including under Proton.</summary>
    /// <remarks>Unity drives the callbacks on its main thread. Keel must expose readable startup and report state.</remarks>
    [BepInDependency(ControlsDependency.Id, "0.4.0")]
    [BepInPlugin("dev.sewerlabs.sounding", "Sounding", ProductVersion.Value)]
    public sealed class Plugin : BaseUnityPlugin
    {
        private readonly Func<Type?, string?> checkControls;

        /// <summary>Creates the Unity plugin with the production dependency check.</summary>
        public Plugin() : this(keel => ControlsDependency.Check(keel, System.AppDomain.CurrentDomain.GetAssemblies())) { }

        /// <summary>Supplies the startup check when the plugin is hosted by an offline fixture.</summary>
        internal Plugin(Func<Type?, string?> checkControls)
        {
            this.checkControls = checkControls;
        }

        private ConfigEntry<int>? armFunctionKey, panelFunctionKey;
        private CapturePanel? panel;
        private NativeWindows? windows;
        private ViewCommand pending;
        private Guid pendingTarget;
        private bool uiFailed;
        private Guid sessionId;
        private Guid reportedBroadCapture;
        private ControlSettings? controlSettings;
        private ExternalControl? control;
        private StartupSession? session;
        private Func<StartupGate>? readKeel;
        private float nextStartupCheck;
        private bool bindKeel;
        private Task<MissionBinding>? mission;
        private float nextScenarioCheck;
        private char? beginKey, endKey;
        private string? pendingEnd;
        private FrameHeartbeat? heartbeat;
        private ShortcutGate shortcuts = new ShortcutGate();

        /// <summary>Starts a fresh session identity and defers Keel lookup until the first late update.</summary>
        private void OnEnable()
        {
            ReleaseSession();
            sessionId = Guid.NewGuid();
            // Resolve once on the first LateUpdate, after loader initialization.
            bindKeel = true;
            nextStartupCheck = 0;
            shortcuts = new ShortcutGate();
            pending = ViewCommand.None;
            uiFailed = false;
        }

        internal MethodCatalog? Methods { get; private set; }
        private Type? catalogApi;

        /// <summary>Refreshes registration evidence on the main thread, including patches in already loaded images.</summary>
        /// <returns>The newly published snapshot. Earlier snapshots remain unchanged.</returns>
        /// <exception cref="InvalidOperationException">The startup gate has not opened or the plugin has stopped.</exception>
        /// <remarks>Explicit discovery only. A failed scan leaves the previous publication in place.</remarks>
        internal MethodCatalog RescanMethods()
        {
            var api = catalogApi ?? throw new InvalidOperationException("Method discovery is inactive.");
            var next = new CatalogScan().Read(api, System.AppDomain.CurrentDomain.GetAssemblies(),
                checked((Methods?.Revision ?? 0) + 1));
            session?.Captures.PublishMethods(next);
            Methods = next;
            return next;
        }
        private string? loaderVersion;

        /// <summary>Binds Keel once per enable, reads control settings, and defers discovery until startup permits it.</summary>
        private void Initialize()
        {
            bindKeel = false;
            string keelVersion;
            Type? keel;
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(candidate => candidate.GetName().Name == "SeaPowerKeel");
                keel = assembly?.GetType("SeaPowerKeel.Keel");
                readKeel = KeelUiProbe.Bind(keel, out string reason, out keelVersion);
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

            try
            {
                string? issue = checkControls(keel);
                if (issue != null)
                {
                    ControlsUnavailable(issue);
                    return;
                }
            }
            catch (Exception error)
            {
                ControlsUnavailable(error.GetBaseException().Message);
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
            beginKey = Binding("BeginPhaseKey", "B");
            endKey = Binding("EndPhaseKey", "E");
            if (beginKey != null && beginKey == endKey)
                Logger.LogWarning("Begin and End use the same key. Choose distinct phase shortcuts.");
            char? Binding(string name, string fallback)
            {
                string value = Config.Bind("Controls", name, fallback,
                    "Letter to press with Ctrl+Shift. Use A-Z excluding M, S, and D, or None to disable.").Value;
                char? key = ShortcutGate.Binding(value);
                if (key == null && !string.IsNullOrEmpty(value) && !value.Equals("None", StringComparison.OrdinalIgnoreCase))
                    Logger.LogWarning(name + " disabled. Choose a valid letter or None.");
                return key;
            }

            var detection = Config.Bind("Recording", "DetectScenario", true,
                "Detect the current game context and localized mission title during recording.");
            session = new StartupSession(() =>
            {
                var scripts = typeof(MenuSystemViewModel).Assembly;
                mission = Task.Run(() => MissionBinding.Identify(scripts));
                if (controlSettings.Enabled)
                    control = new ExternalControl(Paths.BepInExRootPath, controlSettings, keelVersion, Application.version,
                        Application.unityVersion, message => Logger.LogInfo(message), message => Logger.LogWarning(message));
                try
                {
                    catalogApi = keel;
                    var catalog = RescanMethods();
                    Logger.LogInfo($"Sounding startup discovery complete ({catalog.Registrations.Count} BepInEx registrations). " +
                        $"Catalog entries={catalog.Entries.Count}, bodies={catalog.Bodies.Count}, excluded={catalog.Excluded}, " +
                        $"errors={catalog.Errors}, limited={catalog.Limited}.");
                }
                catch (Exception error)
                {
                    Logger.LogWarning("Method catalog unavailable. " + error.GetType().Name);
                }
                ConfigureFocusedPreset(Methods);
            }, attach: Attach, sessionId: sessionId, reserve: new SessionAllocator(Paths.BepInExRootPath).Reserve,
                warn: message => Logger.LogWarning(message),
                detect: () => RetailScenario.Read(mission));
            session.Captures.DetectionEnabled = detection.Value;
            session.Captures.ManualBroadDiscovery = Config.Bind("Recording", "BroadDiscovery", false,
                "Select up to 256 method probes on manual Arm and log coverage when the recording freezes.").Value;
            session.Captures.SaveDetection = enabled => detection.Value = enabled;
            if (System.IO.Path.IsPathFullyQualified(Paths.BepInExRootPath))
                session.Captures.InstallationRoot = Paths.BepInExRootPath;
            var format = Config.Bind("Storage", "CaptureFormat", CaptureFormat.Compressed,
                "Save final recordings as a Compressed ZIP or an Uncompressed directory. Checkpoints stay in directories.");
            session.Captures.ReadFormat = () => format.Value;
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

        /// <summary>Handles the opt-in list, save, save batch, or use action once after startup discovery.</summary>
        /// <param name="catalog">The first published catalog for this enable.</param>
        private void ConfigureFocusedPreset(MethodCatalog? catalog)
        {
            var captures = session!.Captures;
            string action = Config.Bind("Recording", "FocusedAction", "Off",
                "Off, List, Save, SaveBatch, or Use the focused next-run preset. Settings are read on startup.").Value;
            string mod = Config.Bind("Recording", "FocusedModGuid", "", "Owner GUID for List, Save, or SaveBatch.").Value;
            string module = Config.Bind("Recording", "FocusedModule", "", "Effective module MVID for Save.").Value;
            string tokens = Config.Bind("Recording", "FocusedTokens", "", "Comma-separated hexadecimal method tokens for Save.").Value;
            int batch = Config.Bind("Recording", "FocusedBatch", 1, "One-based whole-mod batch number for SaveBatch.").Value;
            if (action.Equals("Off", StringComparison.OrdinalIgnoreCase)) return;

            void Log(string message) => Logger.LogInfo(message);
            bool use = action.Equals("Use", StringComparison.OrdinalIgnoreCase);
            try
            {
                if (catalog == null) throw new InvalidOperationException("Method discovery is inactive.");
                if (action.Equals("List", StringComparison.OrdinalIgnoreCase))
                {
                    FocusedPreset.List(catalog, mod, Log);
                    return;
                }
                string path = Path.Combine(Paths.BepInExRootPath, "config", "dev.sewerlabs.sounding.focused.json");
                FocusedPreset? selection = null;
                if (action.Equals("SaveBatch", StringComparison.OrdinalIgnoreCase))
                    selection = FocusedPreset.CreateBatch(catalog, mod, batch);
                else if (action.Equals("Save", StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(module, "D", out Guid id))
                    selection = FocusedPreset.Create(catalog, mod, id, tokens);
                if (selection != null)
                {
                    selection.Save(path);
                    if (action.Equals("SaveBatch", StringComparison.OrdinalIgnoreCase)) selection.Match(catalog, Log);
                    Log("Focused next-run preset saved. Set FocusedAction to Use and restart to preview it.");
                }
                else if (use && !captures.ManualBroadDiscovery)
                    captures.UseFocusedPreset(FocusedPreset.Load(path), Log);
                else
                    throw new InvalidDataException("Check FocusedAction, FocusedModule, FocusedBatch, and BroadDiscovery.");
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                error is FormatException || error is ArgumentException || error is InvalidOperationException ||
                error is System.Collections.Generic.KeyNotFoundException || error is System.Text.Json.JsonException)
            {
                const string guidance = "Focused preset unavailable. Check the recording settings and preset file.";
                if (use) captures.ManualError ??= guidance;
                Logger.LogWarning(guidance + " " + error.GetType().Name);
            }
        }

        private int PanelKey => panelFunctionKey!.Value != armFunctionKey!.Value
            ? panelFunctionKey.Value : armFunctionKey.Value == 9 ? 10 : 9;

        /// <summary>Logs the compatibility failure and leaves input and sampling inactive until re-enabled.</summary>
        private void Incompatible(string reason)
        {
            Logger.LogWarning($"Sounding inactive. {reason}. Install or enable Keel {KeelUiProbe.Minimum} " +
                "or newer with GetUiState(), StartupComplete, and ReportOpen, then restart Sea Power.");
            ReleaseSession();
        }

        /// <summary>Leaves Sounding inactive when Keel cannot supply the bundled UI dependency.</summary>
        private void ControlsUnavailable(string reason)
        {
            Logger.LogWarning($"Sounding inactive. {reason}. Restore the packaged Controls.dll v0.4.0, " +
                "check competing Controls & Settings installations, and restart Sea Power.");
            ReleaseSession();
        }

        /// <summary>Connects capture-owned timing and counter providers and snapshots metadata for offline publication.</summary>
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

        /// <summary>Gives the heartbeat its fallback edge if the player loop missed this frame.</summary>
        private void Update() => heartbeat?.Update();

        /// <summary>Checks a single focused chord and suppresses repeats, conflicts, and input during editing.</summary>
        private bool ReadShortcut(out ViewCommand command)
        {
            var keyboard = Keyboard.current;
            var found = ViewCommand.None;
            bool conflict = false;
            if (keyboard != null && keyboard.ctrlKey.isPressed && keyboard.shiftKey.isPressed)
            {
                Check(Key.F1 + armFunctionKey!.Value - 1, ViewCommand.Arm);
                Check(Key.F1 + PanelKey - 1, ViewCommand.Panel);
                Check(Key.M, ViewCommand.Mark);
                Check(Key.S, ViewCommand.Stop);
                Check(Key.D, ViewCommand.Discard);
                if (beginKey is char begin) Check(Key.A + (begin - 'A'), ViewCommand.BeginPhase);
                if (endKey is char end) Check(Key.A + (end - 'A'), ViewCommand.EndPhase);
            }
            command = found;
            return shortcuts.Press(found, conflict, found != ViewCommand.None && Application.isFocused,
                found != ViewCommand.None && windows?.Editing == true);

            void Check(Key key, ViewCommand action)
            {
                if (!keyboard![key].isPressed) return;
                if (found != ViewCommand.None) conflict = true;
                found = action;
            }
        }

        /// <summary>Applies cutoffs, edits, and controls before checkpoint scheduling and window refresh.</summary>
        private void LateUpdate()
        {
            if (bindKeel) Initialize();
            if (session == null || armFunctionKey == null)
                return;

            session.Captures.PollTail();
            if (session.Captures.DetectionEnabled && session.Captures.IsSampling && Time.unscaledTime >= nextScenarioCheck)
            {
                nextScenarioCheck = Time.unscaledTime + 0.25f;
                session.Captures.PollScenario();
            }
            if (panel != null)
            {
                panel.SyncDescriptions(session.Captures);
                panel.PollNotes(session.Captures);
                windows?.ReadEdits(panel, session.Captures);
            }
            HandleInput();
            if (control != null && session != null) control.Tick(session.Captures, Time.unscaledTime);
            // Apply any manual or external termination before considering a due write.
            session?.Captures.PollCheckpoints();
            ReportBroadCoverage();
            RefreshWindows();
        }

        /// <summary>Logs the frozen arm-time coverage once, including groups with no successful probe.</summary>
        private void ReportBroadCoverage()
        {
            var capture = session?.Captures.Frozen;
            var coverage = capture?.BroadCoverage;
            if (capture == null || coverage == null ||
                reportedBroadCapture == capture.LastSegment.CaptureId) return;
            reportedBroadCapture = capture.LastSegment.CaptureId;
            Logger.LogInfo($"Sounding broad discovery {capture.LastSegment.CaptureRef}, catalog {coverage.Revision}, " +
                (coverage.Limited ? "eligible counts are lower bounds." : "complete catalog scan."));
            foreach (var row in coverage.Rows)
            {
                string group = row.Guid ?? (row.Shared ? "[shared]" : "[unresolved]");
                Logger.LogInfo($"Sounding broad discovery {group}: eligible={row.Eligible}, " +
                    $"budget excluded={row.BudgetExcluded}, failed={row.Failed}, installed={row.Instrumented}, " +
                    $"observed={row.Observed}, installed with zero observed calls={row.NoCalls}.");
            }
        }

        /// <summary>Retains the first pending action with the capture and any phase or review target shown at click time.</summary>
        private void Queue(ViewCommand action, Guid target)
        {
            if (pending != ViewCommand.None) return;
            pending = action;
            pendingTarget = target;
            pendingEnd = action == ViewCommand.EndPhase ? windows?.PaintedPhase :
                action >= ViewCommand.Branch1 && action <= ViewCommand.JumpBookmark ? windows?.ReviewTarget(action) : null;
        }

        /// <summary>Paints only due views and isolates a failed refresh until the panel shortcut retries it.</summary>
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
                if (windows == null)
                {
                    panel.BeginHint = KeyHint(beginKey) + "  ·  Blank label uses the next ID";
                    panel.EndHint = KeyHint(endKey) + "  ·  Add bookmark with Ctrl+Shift+M";
                    windows = new NativeWindows(Config, Queue);
                }
                string KeyHint(char? key) => key == null ? "Shortcut off" :
                    beginKey == endKey ? "Key conflict" : "Ctrl+Shift+" + key;
                windows.Paint(panel, captures, due);
            }
            catch (Exception error)
            {
                uiFailed = true;
                Logger.LogWarning("View refresh failed. The panel shortcut retries. " + error);
                ReleaseWindows();
            }
        }

        /// <summary>Unlinks the current host before disposal so failed cleanup cannot leave it selected for painting.</summary>
        private void ReleaseWindows()
        {
            var current = windows;
            windows = null;
            try { current?.Dispose(); }
            catch (Exception error) { Logger.LogWarning("View cleanup failed. " + error); }
        }

        /// <summary>Gives shortcut edges priority over queued clicks and checks Keel ownership before dispatch.</summary>
        private void HandleInput()
        {
            if (session == null || readKeel == null) return;
            var action = pending;
            pending = ViewCommand.None;
            bool pressed = ReadShortcut(out var command);
            bool armPressed = pressed && command == ViewCommand.Arm;
            if (pressed) action = command == ViewCommand.Panel ? ViewCommand.Panel : ViewCommand.None;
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
                        if (action == ViewCommand.Reset) windows?.Reset();
                        panel.Apply(action, pendingTarget, session, gate, Paths.BepInExRootPath, pendingEnd);
                    }
                    catch (Exception error) { Logger.LogWarning("Sounding control failed. " + error); }
                    return;
                }
                if (command == ViewCommand.Mark || command == ViewCommand.BeginPhase || command == ViewCommand.EndPhase)
                {
                    panel ??= new CapturePanel();
                    panel.Shortcut(command, captures);
                }
                if (command == ViewCommand.Stop && captures.Stop()) Logger.LogInfo("Sounding capture stopped.");
                if (command == ViewCommand.Discard && !captures.External && captures.State == CaptureState.Frozen)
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

        /// <summary>Ends the enabled session and relinquishes its registrations.</summary>
        private void OnDisable() => ReleaseSession();

        /// <summary>Repeats cleanup safely if Unity already disabled the plugin.</summary>
        private void OnDestroy() => ReleaseSession();

        /// <summary>Avoids touching secondary view objects during player shutdown.</summary>
        private void OnApplicationQuit()
        {
            // Other mods may already have dismantled a second Noesis view.
            windows?.Abandon();
            ReleaseSession();
        }

        /// <summary>Retires views and recorder state and attempts control cleanup even if the recorder fails to detach.</summary>
        private void ReleaseSession()
        {
            bindKeel = false;
            readKeel = null;
            catalogApi = null;
            Methods = null;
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
