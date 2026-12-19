// Sounding · Panel and layout tests
//
// Purpose
//   Detect broken markup contracts, unreachable controls, and commands applied to stale targets.
// Responsibilities
//   Inspect embedded views and replay placement, input gating, export, and confirmation choices.

using System.Reflection;
using System.Threading;
using System.Xml.Linq;
using Sounding;
using UnityEngine;
using UnityEngine.InputSystem;
using static WriterFixture;

internal static class PanelFixture
{
    /// <summary>Runs layout and input checks alongside isolated publication and release scenarios.</summary>
    internal static void Run()
    {
        CheckMarkup();
        CheckPlacement();
        WindowTransfer transfer = default;
        Check(transfer.Wait(true, false) && !transfer.Wait(true, false),
            "A missing destination must recover after one refresh.");
        transfer = default;
        Check(!transfer.Wait(false, false) && !transfer.Wait(true, true) && transfer.Wait(true, false),
            "Close or monitor loss waited for a transfer.");
        CheckInput();
        ConfiguredShortcuts();
        string root = Scratch();
        try
        {
            CheckControls(root);
            Confirmations(root);
        }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS panel markup, placement, gated input, controls, visibility, navigation, export, and stale events");
    }

    /// <summary>Checks named template parts, scrolling layout, command coverage, and compact-view columns.</summary>
    private static void CheckMarkup()
    {
        var assembly = typeof(PanelFixture).Assembly;
        XName name = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";
        foreach (string view in new[] { "Panel", "Shell", "Indicator", "Overlay", "HostItem", "TitleButtons" })
        {
            using var resource = assembly.GetManifestResourceStream("Sounding." + view + ".xaml");
            var document = XDocument.Load(resource!);
            var labels = document.Descendants().Where(e => e.Name.LocalName == "TextBlock" && e.Attribute(name) != null)
                .ToDictionary(e => e.Attribute(name)!.Value);
            void CheckColumn(string key, string column) =>
                Check((string?)labels[key].Attribute("Grid.Column") == column &&
                    (string?)labels[key].Attribute("TextAlignment") == "Right", $"Misaligned {key}.");
            if (view == "Panel")
            {
                var controls = document.Descendants().Single(e => (string?)e.Attribute(name) == "Controls");
                var rows = controls.Elements().First().Elements().Select(e => (string?)e.Attribute("Height"));
                var details = controls.Elements().Single(e => (string?)e.Attribute(name) == "Details");
                var footer = controls.Elements().Single(e => (string?)e.Attribute("Grid.Row") == "2");
                Check(controls.Name.LocalName == "Grid" && rows.SequenceEqual(new[] { "Auto", "*", "Auto" }) &&
                    details.Name.LocalName == "ScrollViewer" && (string?)details.Attribute("Grid.Row") == "1" &&
                    footer.Descendants().Any(e => (string?)e.Attribute(name) == "Export") &&
                    footer.Descendants().Any(e => (string?)e.Attribute(name) == "Budget"),
                    "Pop-Out needs a scrolling review between the header and the visible footer.");
                Check(document.Descendants().Any(e => e.Name.LocalName == "ControlTemplate" &&
                    (string?)e.Attribute("TargetType") == "TextBox" &&
                    e.Descendants().Any(child => (string?)child.Attribute(name) == "PART_ContentHost")),
                    "Sea Power needs an explicit content host to render text input.");
            }
            if (view == "Overlay")
            {
                Check(document.Descendants().Any(e => e.Name.LocalName == "TextBlock" &&
                    (string?)e.Attribute("Text") == "Bottleneck   Not implemented"),
                    "The overlay must disclose that bottleneck diagnosis is pending.");
                foreach (string lane in new[] { "Frame", "Main", "Render", "Gpu" })
                {
                    CheckColumn(lane + "Median", "1");
                    CheckColumn(lane + "Peak", "2");
                }
            }
            if (view == "Shell")
            {
                Check(!document.Descendants().Any(e => (string?)e.Attribute("TargetName") == "TitleButtons" &&
                    (string?)e.Attribute("Value") == "Collapsed"), "Locked views must still construct title buttons.");
                var slot = document.Descendants().Single(e => (string?)e.Attribute(name) == "TitleButtons");
                Check(slot.Name.LocalName == "ContentPresenter" && (string?)slot.Attribute("Grid.Column") == "1" &&
                    (string?)slot.Attribute("ContentTemplate") == "{TemplateBinding ButtonsTemplate}",
                    "The header needs a dedicated button presenter for AGI.");
            }
            if (view == "TitleButtons")
            {
                var close = document.Descendants().Single(e => (string?)e.Attribute(name) == "CloseButton");
                Check(close.Name.LocalName == "Button" && close.Parent?.Name.LocalName == "StackPanel" &&
                    (string?)close.Parent.Attribute("Orientation") == "Horizontal",
                    "The close button needs a shared row for optional title commands.");
            }
            if (view != "Panel") continue;
            Check((string?)labels["Identity"].Attribute("TextWrapping") == "Wrap",
                "The panel needs a wrapping identity and allocation warning.");
            var dialog = document.Descendants().Single(e => (string?)e.Attribute(name) == "ConfirmationDialog");
            var choices = dialog.Descendants().Where(e => e.Name.LocalName == "ContentControl").ToArray();
            Check((string?)dialog.Attribute("Visibility") == "Collapsed" &&
                (string?)choices[0].Attribute(name) == "Dismiss" && (string?)choices[1].Attribute(name) == "Confirm" &&
                (string?)choices[1].Attribute("Focusable") == "False" && (string?)labels["PromptDetail"].Attribute("TextWrapping") == "Wrap",
                "The prompt needs distinct refusal and deliberate confirmation.");
            foreach (string key in new[] { "Summary", "Frame", "CpuMain", "Draws", "Managed", "Marker" })
                CheckColumn(key, "1");
            foreach (string key in new[] { "Peak", "FrameSegment", "CpuRender", "Batches", "TotalUsed", "MarkerAge" })
                CheckColumn(key, "4");
            var buttons = document.Descendants().Where(e => e.Name.LocalName == "ContentControl" && e.Attribute("Tag") == null)
                .Select(b => b.Attribute(name)!.Value);
            Check(buttons.Order().SequenceEqual(Enum.GetNames<ViewCommand>().Skip(1).Take((int)ViewCommand.Discard).Order()), "Panel commands changed.");
        }
    }

    /// <summary>Verifies anchors, viewport clamping, preference migration, and bounded transfer waiting.</summary>
    private static void CheckPlacement()
    {
        var config = new BepInEx.Configuration.ConfigFile();
        var panel = new ViewPlacement(config, CaptureView.Panel);
        var overlay = new ViewPlacement(config, CaptureView.Overlay);
        var indicator = new ViewPlacement(config, CaptureView.Indicator);
        Check(panel.Resolve(1920, 1080, 540, 546) == (320, 55), "Panel moved.");
        foreach (float width in new[] { 1280f, 1536f, 1920f, 2560f })
        {
            var a = indicator.Resolve(width, 720, 207, 58);
            var b = overlay.Resolve(width, 720, 282, 309);
            Check(a.X + 207 == width - 18 && b.X + 282 == width - 18, "Right edges drifted.");
            Check(a.Y >= 64 && b.Y > a.Y + 58 && b.X > 320 + 540, "Default displays overlap.");
        }

        overlay.Save(1400, 620);
        Check(overlay.Resolve(1280, 720, 282, 309) == (998, 411), "Saved position outside viewport.");
        overlay = new ViewPlacement(config, CaptureView.Overlay);
        Check(overlay.Resolve(1920, 1080, 282, 309) == (1400, 620), "Clamping overwrote a saved position.");
        overlay.Reset();
        Check(overlay.Resolve(1920, 1080, 282, 309) == (1620, 154), "Reset lost right anchor.");
        Check(overlay.Resolve(200, 200, 282, 309) == (0, 0), "Oversized display lost its header.");

        overlay.Save(18, 86);
        indicator.Save(18, 16);
        Check(new ViewPlacement(config, CaptureView.Overlay).Resolve(1920, 1080, 282, 309) == (1620, 154) &&
              new ViewPlacement(config, CaptureView.Indicator).Resolve(1920, 1080, 207, 58) == (1695, 84),
            "Previous preview defaults covered Formation Manager.");
        indicator.Save(18, 90);
        Check(new ViewPlacement(config, CaptureView.Indicator).Resolve(1920, 1080, 207, 58) == (18, 90),
            "Custom placement near the old default was lost.");
    }

    public const string Version = "0.9.0";
    public sealed record Report(bool StartupComplete, bool ReportOpen);
    private static bool reportOpen;
    /// <summary>Supplies a ready startup snapshot with a controllable report gate.</summary>
    public static Report GetUiState() => new Report(true, reportOpen);

    private delegate bool ReadKey(out ViewCommand action);

    /// <summary>Exercises configured, disabled, and conflicting phase keys through plugin input.</summary>
    private static void ConfiguredShortcuts()
    {
        var keyboard = Keyboard.current;
        var domain = Sounding.AppDomain.CurrentDomain;
        var previous = domain.KeelType;
        domain.KeelType = typeof(PanelFixture);
        try
        {
            CheckBindings("z", "None", Key.A + 25, ViewCommand.BeginPhase);
            CheckBindings("", "Y", Key.A + 24, ViewCommand.EndPhase);
            CheckBindings("B", "b", Key.B, ViewCommand.None);
        }
        finally
        {
            keyboard.HeldKey = Key.F1 + 7;
            keyboard.ShortcutHeld = false;
            domain.KeelType = previous;
        }

        void CheckBindings(string begin, string end, Key key, ViewCommand expected)
        {
            var plugin = new Plugin(_ => null);
            plugin.Config.Bind("Controls", "BeginPhaseKey", begin, "");
            plugin.Config.Bind("Controls", "EndPhaseKey", end, "");
            MethodInfo Method(string name) => typeof(Plugin).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
            Method("OnEnable").Invoke(plugin, null);
            try
            {
                Method("LateUpdate").Invoke(plugin, null);
                var read = Method("ReadShortcut").CreateDelegate<ReadKey>(plugin);
                bool Press(Key letter, ViewCommand command)
                {
                    keyboard.ShortcutHeld = false;
                    read(out _);
                    keyboard.HeldKey = letter;
                    keyboard.ShortcutHeld = true;
                    bool pressed = read(out var actual);
                    return (command == ViewCommand.None ? !pressed : pressed && actual == command) && !read(out _);
                }
                Check(Press(Key.B, ViewCommand.None) && Press(Key.E, ViewCommand.None) &&
                    Press(key, expected) && Press(Key.M, ViewCommand.Mark), "Rebound, disabled, or duplicated keys leaked.");
            }
            finally
            {
                keyboard.ShortcutHeld = false;
                Method("OnDisable").Invoke(plugin, null);
            }
        }
    }

    /// <summary>Checks focused input and report ownership against the plugin callbacks.</summary>
    private static void CheckInput()
    {
        var plugin = new Plugin(_ => null);
        Action Message(string name) => typeof(Plugin)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(plugin);
        var tick = Message("LateUpdate");
        var keyboard = Keyboard.current;
        var domain = Sounding.AppDomain.CurrentDomain;
        var previous = domain.KeelType;
        domain.KeelType = typeof(PanelFixture);
        keyboard.HeldKey = Key.F1 + 8;
        Message("OnEnable")();
        void Press()
        {
            keyboard.ShortcutHeld = false;
            tick();
            keyboard.ShortcutHeld = true;
            tick();
        }
        reportOpen = true;
        Press();
        Check(NativeWindows.Last == null, "Keel had the input.");
        reportOpen = false;
        Application.Focused = false;
        Press();
        Application.Focused = true;
        tick();
        Check(NativeWindows.Last == null, "Refocusing while held opened the panel.");
        Press();
        tick();
        var windows = NativeWindows.Last;
        Check(windows != null, "Panel shortcut failed.");
        keyboard.ShortcutHeld = false;
        reportOpen = true;
        windows!.Click(ViewCommand.Panel, Guid.Empty);
        tick();
        Check(NativeWindows.Last == windows, "A panel click bypassed Keel.");
        reportOpen = false;
        windows.Click(ViewCommand.Panel, Guid.Empty);
        tick();
        Check(NativeWindows.Last == null, "Hidden idle host retained.");
        Message("OnDisable")();
        domain.KeelType = previous;
        keyboard.HeldKey = Key.F1 + 7;
    }

    /// <summary>Replays panel controls, selection, and export while checking recording and view identity.</summary>
    private static void CheckControls(string root)
    {
        long now = 0;
        CaptureSampling source = null!;
        using var startup = new StartupSession(() => { }, new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            s => source = s);
        var session = startup.Captures;
        WaitCallback? work = null;
        var panel = new CapturePanel(new CaptureWriter(enqueue: callback => { work = callback; return true; }));
        void Click(ViewCommand command) => panel.Apply(command, panel.Target, startup, StartupGate.Ready, root);
        Click(ViewCommand.Panel);
        panel.Refresh(session);
        Check(session.ManualMode == RecordingMode.FreezeOnHitch, "Unexpected Manual default.");
        Click(ViewCommand.Mode);
        Click(ViewCommand.Arm);
        Click(ViewCommand.Mode);
        Check(session.Mode == RecordingMode.Continuous && session.ManualMode == session.Mode,
            "Mode selection changed while armed.");
        now += 250;
        panel.Refresh(session);
        var old = panel.Target;
        Click(ViewCommand.Overlay);
        Click(ViewCommand.Place);
        Click(ViewCommand.Mark);
        Click(ViewCommand.CloseIndicator);
        Click(ViewCommand.CloseIndicator);
        Check(!panel.Views.ShowIndicator(session) && session.IsSampling, "Indicator close stopped recording.");
        Click(ViewCommand.ClosePanel);
        now += 250;
        Check(panel.Refresh(session) == CaptureView.Overlay, "A hidden indicator was refreshed.");
        Click(ViewCommand.Panel);
        now += 250;
        Check(panel.Refresh(session) == (CaptureView.Panel | CaptureView.Overlay) && panel.Target == old,
            "Reopening the panel restored the indicator or changed the recording.");
        Click(ViewCommand.Indicator);
        now += 250;
        Check((panel.Refresh(session) & CaptureView.Indicator) != 0 && session.IsSampling,
            "The panel did not restore the indicator during recording.");
        Click(ViewCommand.Place);
        Click(ViewCommand.ClosePanel);
        Click(ViewCommand.ClosePanel);
        Check(!panel.Placing && panel.Views.OverlayVisible && session.IsSampling, "Hiding stopped capture.");
        Click(ViewCommand.CloseOverlay);
        Click(ViewCommand.CloseOverlay);
        Check(!panel.Visible && panel.Views.ShowIndicator(session), "Overlay close affected another view.");
        source.SampleFrame(now, now += 31);
        source.SampleFrame(now, now += 10);
        source.SampleFrame(now, now += 16);
        Click(ViewCommand.Panel);
        Click(ViewCommand.Freeze);
        Check(session.State == CaptureState.Tail, "Freeze did not start a tail.");
        Click(ViewCommand.Stop);
        now += 250;
        panel.Refresh(session);
        long? Selected() => panel.Views.Selected(session)?.Number;
        Check(Selected() == 3 && session.Frozen!.Markers.Count >= 4, "Default review or visibility markers missing.");
        Click(ViewCommand.Overlay);
        Click(ViewCommand.Place);
        panel.LeaveMission(session);
        Check(!panel.Visible && !panel.Placing && Selected() == 3 && session.State == CaptureState.Frozen,
            "Mission exit covered the menu or released the selected capture.");
        Click(ViewCommand.Panel);
        Click(ViewCommand.Worst);
        Check(Selected() == 1, "Lost the slowest frame.");
        Click(ViewCommand.Next);
        Click(ViewCommand.Export);
        Click(ViewCommand.ClosePanel);
        Click(ViewCommand.Panel);
        now += 250;
        panel.Refresh(session);
        Click(ViewCommand.Discard);
        Click(ViewCommand.Finish);
        Check(Selected() == 2 && session.State == CaptureState.Writing, "Writer ownership or selection lost.");
        work!(null);
        now += 250;
        panel.Refresh(session);
        Check(panel.Message.StartsWith("Saved to ") && session.State == CaptureState.Frozen && Selected() == 2,
            "Publication failed. " + panel.Message);
        Click(ViewCommand.Finish);
        now += 250;
        panel.Refresh(session);
        Click(ViewCommand.Arm);
        panel.Apply(ViewCommand.Cancel, old, startup, StartupGate.Ready, root);
        Check(session.IsSampling && Selected() == null, "Stale command reached the new capture.");
        now += 250;
        panel.Refresh(session);
        panel.Apply(ViewCommand.CloseIndicator, old, startup, StartupGate.Ready, root);
        Check(panel.Views.ShowIndicator(session), "Stale close hid a new indicator.");
        Click(ViewCommand.CloseIndicator);
        Click(ViewCommand.Cancel);
        panel.Apply(ViewCommand.Confirm, panel.ConfirmationId, startup, StartupGate.Ready, root);
        now += 250;
        panel.Refresh(session);
        Check(session.ManualMode == RecordingMode.Continuous, "Cancel reset the selected mode.");
        Click(ViewCommand.Mode);
        Click(ViewCommand.Arm);
        Check(session.Mode == RecordingMode.FreezeOnHitch, "Could not restore freeze-on-hitch.");
        now += 250;
        panel.Refresh(session);
        Check(panel.Views.ShowIndicator(session) && panel.Target != panel.Views.HiddenIndicator,
            "New recording inherited a dismissed indicator.");
        Click(ViewCommand.Cancel);
        panel.Apply(ViewCommand.Confirm, panel.ConfirmationId, startup, StartupGate.Ready, root);
        Check(session.State == CaptureState.Idle, "Cancel did not return to idle.");
    }

    /// <summary>Checks prompt identity, eligibility changes, and delayed responses to destructive actions.</summary>
    private static void Confirmations(string root)
    {
        long now = 0;
        using var startup = new StartupSession(() => { }, new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            reserve: new SessionAllocator(root).Reserve);
        var session = startup.Captures;
        var panel = new CapturePanel();
        void Click(ViewCommand action) => panel.Apply(action, action is ViewCommand.Confirm or ViewCommand.Dismiss
            ? panel.ConfirmationId : CapturePanel.Identity(session), startup, StartupGate.Ready, root);
        Click(ViewCommand.Panel);
        Click(ViewCommand.Arm);
        now += 12500;
        panel.Refresh(session);
        Click(ViewCommand.Cancel);
        string warning = panel.Warning(session);
        Check(panel.Confirmation == ViewCommand.Cancel && warning.Contains(session.CaptureRef!) &&
            warning.Contains(12.5.ToString("0.0") + " s") && warning.Contains("Checkpoints") &&
            warning.Contains("unsaved") && warning.Contains("no export"), "Incomplete active recording warning.");
        Click(ViewCommand.Cancel);
        Click(ViewCommand.Dismiss);
        Check(session.IsSampling && panel.Confirmation == ViewCommand.None, "Refusal canceled the recording.");
        Click(ViewCommand.Cancel);
        Click(ViewCommand.ClosePanel);
        Click(ViewCommand.Panel);
        Check(session.IsSampling && panel.Confirmation == ViewCommand.None, "Hiding the prompt confirmed or preserved it.");
        Click(ViewCommand.Cancel);
        session.Freeze();
        Click(ViewCommand.Confirm);
        Check(session.State == CaptureState.Tail && panel.Confirmation == ViewCommand.None,
            "An Armed prompt canceled the tail.");
        Click(ViewCommand.Cancel);
        now += 2000;
        Click(ViewCommand.Confirm);
        Check(session.State == CaptureState.Frozen, "Confirmation at the deadline lost the frozen capture.");
        Click(ViewCommand.Discard);
        using (session.BeginExport(session.CaptureId!.Value)) { }
        Click(ViewCommand.Confirm);
        Check(session.State == CaptureState.Frozen, "A confirmation survived a writer transition.");
        var writer = new CaptureWriter();
        var target = session.CaptureId!.Value;
        string block = Path.Combine(root, "blocked");
        File.WriteAllText(block, "occupied");
        Throws<IOException>(() => writer.ExportAsync(session, target, block, "Test").GetAwaiter().GetResult());
        Click(ViewCommand.Discard);
        Check(panel.Warning(session).Contains("Export failed"), "Lost failed publication status.");
        Click(ViewCommand.Dismiss);
        var archive = writer.ExportAsync(session, target, root, "Test").GetAwaiter().GetResult();
        var saved = File.ReadAllBytes(archive);
        Click(ViewCommand.ClosePanel);
        panel.RequestDiscard(session);
        Check(session.State == CaptureState.Frozen && panel.Visible && panel.Confirmation == ViewCommand.Discard &&
            panel.Warning(session).Contains("saved export will remain"), "Saved shortcut bypassed confirmation.");
        Click(ViewCommand.Dismiss);
        Click(ViewCommand.Discard);
        Check(session.State == CaptureState.Frozen && panel.Confirmation == ViewCommand.Discard, "Saved button released directly.");
        Click(ViewCommand.Confirm);
        Check(session.State == CaptureState.Idle && saved.Length > 0 && File.ReadAllBytes(archive).SequenceEqual(saved) &&
            CaptureReader.Validate(archive) == RecordingValidity.Valid, "Discard changed the saved ZIP.");
        Click(ViewCommand.Arm);
        Click(ViewCommand.Cancel);
        session.Cancel();
        session.StartCapture();
        Click(ViewCommand.Confirm);
        Check(session.IsSampling && panel.Confirmation == ViewCommand.None, "A stale confirmation canceled the replacement.");
        Click(ViewCommand.Cancel);
        session.Stop();
        panel.Refresh(session);
        Check(panel.Confirmation == ViewCommand.None, "A prompt survived a recorder transition.");
        Console.WriteLine("  Refusal, stale prompts, the Tail cutoff, writer transitions, and saved and failed publication.");
    }
}
