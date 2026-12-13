using System.Reflection;
using System.Threading;
using System.Xml.Linq;
using Sounding;
using UnityEngine;
using UnityEngine.InputSystem;
using static WriterFixture;

internal static class PanelFixture
{
    internal static void Run()
    {
        CheckMarkup();
        CheckPlacement();
        CheckInput();
        string root = Scratch();
        try { CheckControls(root); }
        finally { Directory.Delete(root, true); }
        Console.WriteLine("PASS panel markup, placement, gated input, controls, visibility, navigation, export, and stale events");
    }

    private static void CheckMarkup()
    {
        var assembly = typeof(PanelFixture).Assembly;
        XName name = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";
        foreach (string view in new[] { "Panel", "Shell", "Indicator", "Overlay" })
        {
            using var resource = assembly.GetManifestResourceStream("Sounding." + view + ".xaml");
            var document = XDocument.Load(resource!);
            var labels = document.Descendants().Where(e => e.Name.LocalName == "TextBlock" && e.Attribute(name) != null)
                .ToDictionary(e => e.Attribute(name)!.Value);
            void CheckColumn(string key, string column) =>
                Check((string?)labels[key].Attribute("Grid.Column") == column &&
                    (string?)labels[key].Attribute("TextAlignment") == "Right", $"Misaligned {key}.");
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
            if (view != "Panel") continue;
            foreach (string key in new[] { "Summary", "Frame", "CpuMain", "Draws", "Managed", "Marker" })
                CheckColumn(key, "1");
            foreach (string key in new[] { "Peak", "FrameSegment", "CpuRender", "Batches", "TotalUsed", "MarkerAge" })
                CheckColumn(key, "4");
            var buttons = document.Descendants().Where(e => e.Name.LocalName == "Button")
                .Select(b => b.Attribute(name)!.Value);
            Check(buttons.Order().SequenceEqual(Enum.GetNames<ViewCommand>().Skip(1).Order()), "Panel commands changed.");
        }
    }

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

    public sealed record Report(bool StartupComplete, bool ReportOpen);
    private static bool reportOpen;
    public static Report GetUiState() => new Report(true, reportOpen);

    private static void CheckInput()
    {
        var plugin = new Plugin();
        Action Message(string name) => typeof(Plugin)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(plugin);
        var tick = Message("LateUpdate");
        var keyboard = Keyboard.current;
        var domain = Sounding.AppDomain.CurrentDomain;
        var previous = domain.KeelType;
        domain.KeelType = typeof(PanelFixture);
        keyboard.HeldKey = Key.F1 + 8;
        Message("Awake")();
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

    private static void CheckControls(string root)
    {
        long now = 0;
        CaptureSampling source = null!;
        using var startup = new StartupSession(() => { }, new SessionClock(() => now, 1000, DateTimeOffset.UnixEpoch),
            s => source = s);
        var session = startup.Captures;
        WaitCallback? work = null;
        var panel = new CapturePanel(new CaptureWriter(enqueue: callback => { work = callback; return true; }));
        void Click(ViewCommand command) => panel.Apply(command, panel.Target, startup, StartupGate.Ready, false, root);
        Click(ViewCommand.Panel);
        panel.Refresh(session);
        Click(ViewCommand.Arm);
        now += 250;
        panel.Refresh(session);
        var old = panel.Target;
        Click(ViewCommand.Overlay);
        Click(ViewCommand.Place);
        Click(ViewCommand.Mark);
        Click(ViewCommand.Panel);
        Check(!panel.Placing && panel.Views.OverlayVisible && session.IsSampling, "Hiding stopped capture.");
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
        Click(ViewCommand.Worst);
        Check(Selected() == 1, "Lost the slowest frame.");
        Click(ViewCommand.Next);
        Click(ViewCommand.Export);
        Click(ViewCommand.Panel);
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
        panel.Apply(ViewCommand.Cancel, old, startup, StartupGate.Ready, false, root);
        Check(session.IsSampling && Selected() == null, "Stale command reached the new capture.");
        now += 250;
        panel.Refresh(session);
        Click(ViewCommand.Cancel);
        Check(session.State == CaptureState.Idle, "Cancel did not return to idle.");
    }
}
