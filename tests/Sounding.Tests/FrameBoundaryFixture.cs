// Sounding · Player boundary tests
//
// Purpose
//   Detect duplicate samples, bridged gaps, and damage to other loop registrations.
// Responsibilities
//   Simulate loop replacement, nested peers, input ownership, and repeated capture setup.

using System.Reflection;
using Sounding;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace UnityEngine.PlayerLoop { internal struct TimeUpdate { } }
namespace UnityEngine.LowLevel
{
    internal struct PlayerLoopSystem
    {
        public delegate void UpdateFunction();
        public Type? type;
        public UpdateFunction? updateDelegate;
        public PlayerLoopSystem[]? subSystemList;
    }

    internal static class PlayerLoop
    {
        internal static int Gets, Sets;
        internal static PlayerLoopSystem Current;
        /// <summary>Counts loop inspections and returns the current fixture tree.</summary>
        public static PlayerLoopSystem GetCurrentPlayerLoop() { Gets++; return Current; }
        /// <summary>Counts replacements and installs the supplied loop for subsequent callbacks.</summary>
        public static void SetPlayerLoop(PlayerLoopSystem value) { Sets++; Current = value; }
    }
}

internal static class FrameBoundaryFixture
{
    public const string Version = "0.9.0";
    public static bool Report;
    /// <summary>Exposes a ready Keel snapshot with controllable report ownership.</summary>
    public static SnapshotForGate GetUiState() => new(true, Report);
    public sealed record SnapshotForGate(bool StartupComplete, bool ReportOpen);

    /// <summary>Exercises warmed sampling, fallback, peer preservation, and re-arming.</summary>
    internal static void Run()
    {
        static void Check(bool pass, string error)
        {
            if (!pass) throw new InvalidDataException(error);
        }
        long now = 0;
        int reads = 0, peer = 0;
        FrameHeartbeat? hook = null;
        var clock = new SessionClock(() => { reads++; return now; }, 1000, DateTimeOffset.UnixEpoch);
        using var session = new CaptureSession(clock, sampling => hook = new FrameHeartbeat(sampling));
        var other = new PlayerLoopSystem { type = typeof(FrameBoundaryFixture), updateDelegate = () => peer++ };
        var root = new PlayerLoopSystem { subSystemList = [new() {type = typeof(TimeUpdate)}, other] };
        PlayerLoop.Current = root;
        void Frame()
        {
            Time.frameCount++;
            now += 3;
            foreach (var node in PlayerLoop.Current.subSystemList!) node.updateDelegate?.Invoke();
            now += 2;
            hook!.Update();
            now += 5;
        }
        session.StartCapture();
        var stale = PlayerLoop.Current.subSystemList![1].updateDelegate!;
        Frame();
        Frame();
        var live = session.History!;
        Check(live.Frames.Count == 1 && live.Frames[0].StartTicks == 3 && live.Frames[0].EndTicks == 13 &&
            live.Frames[0].Segment.BoundaryLabel == "player_loop_start", "Wrong observed player-loop interval.");
        PlayerLoop.Current = root;
        Frame();
        stale();
        Frame();
        Check(live.Frames.Count == 2 && live.Frames[1].Number == 2 && live.Markers.Count == 1 &&
            live.Markers[0].Kind == MarkerKind.BoundaryChanged && live.Frames[1].StartTicks == 25 &&
            live.Frames[1].EndTicks == 35 && live.Frames[1].Segment.PossibleFrameMisalignment &&
            live.Frames[1].Segment.BoundaryLabel == "update_fallback", "Fallback double-counted or spanned the gap.");
        session.Stop();
        int before = reads;
        Frame();
        Check(reads == before && peer == 5, "Fallback kept running or removed the other mod.");
        session.Discard(session.Frozen!.LastSegment.CaptureId);
        session.StartCapture();
        Frame(); // Establish the first segment and warm the callback before measuring.
        int gets = PlayerLoop.Gets;
        long allocated = AllocationCheck.Begin();
        for (int i = 0; i < 10000; i++) { Frame(); stale(); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Check(bytes == 0 && PlayerLoop.Gets == gets && session.History!.Frames[4095].Number == 10000,
            $"Heartbeat allocated {bytes} bytes, traversed the loop, or sampled twice.");
        session.Stop();
        before = reads;
        Frame();
        Check(reads == before && peer == 10007 && PlayerLoop.Current.subSystemList!.Length == 2, "Loop cleanup lost a peer or sampled.");
        session.Discard(session.Frozen!.LastSegment.CaptureId);
        PlayerLoop.Current = new PlayerLoopSystem { subSystemList = [other] };
        session.StartCapture();
        Frame();
        Frame();
        Time.frameCount++;
        Frame();
        Check(session.History!.Frames.Count == 1 && session.History.Markers[0].Kind == MarkerKind.FrameSkipped &&
            session.CurrentSegment!.BoundaryLabel == "update_fallback", "Unavailable hook or missed frame was misreported.");
        session.Cancel();
        CheckPeerCleanup("Stop", s => s.Stop());
        CheckPeerCleanup("Cancel", s => s.Cancel());
        CheckPeerCleanup("Unload", s => s.Dispose());
        PlayerLoop.Current = root;
        Controls();
        Console.WriteLine("PASS frame boundaries: 10000 warmed intervals, zero managed bytes, replacement, fallback, nested peers after Stop, Cancel, and unload, re-arm, and controls");
    }

    /// <summary>Checks that cleanup removes the recorder while retaining children added by a peer.</summary>
    private static void CheckPeerCleanup(string action, Action<CaptureSession> cleanup)
    {
        var calls = new List<string>();
        PlayerLoopSystem Peer(string name) => new()
        {
            type = typeof(FrameBoundaryFixture), updateDelegate = () => calls.Add(name)
        };
        PlayerLoop.Current = new PlayerLoopSystem { subSystemList = [new() { type = typeof(TimeUpdate) }] };
        using var session = new CaptureSession(new SessionClock(), sampling => new FrameHeartbeat(sampling));
        session.StartCapture();

        // A peer edits the live loop after installation, including a group under our node.
        var nodes = PlayerLoop.Current.subSystemList!;
        var hook = nodes[1];
        var group = new PlayerLoopSystem { subSystemList = [Peer("nested")] };
        hook.subSystemList = [Peer("first"), group, Peer("last")];
        PlayerLoop.Current.subSystemList = [nodes[0], Peer("before"), hook, Peer("after")];
        cleanup(session);

        var kept = PlayerLoop.Current.subSystemList!;
        if (kept.Length != 6 || kept[0].type != typeof(TimeUpdate) ||
            kept[3].subSystemList?.Length != 1 || kept.Any(n => n.type == typeof(FrameHeartbeat)))
            throw new InvalidDataException($"{action} changed the peer hierarchy or left the heartbeat installed.");
        foreach (var node in kept)
        {
            node.updateDelegate?.Invoke();
            if (node.subSystemList != null)
                foreach (var child in node.subSystemList) child.updateDelegate?.Invoke();
        }
        if (!calls.SequenceEqual(["before", "first", "nested", "last", "after"]))
            throw new InvalidDataException($"{action} lost, duplicated, or reordered peer callbacks.");
    }

    /// <summary>Checks input gating and recorder transitions at simulated player boundaries.</summary>
    private static void Controls()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        Sounding.AppDomain.CurrentDomain.KeelType = typeof(FrameBoundaryFixture);
        var plugin = new Plugin(_ => null);
        Action Bind(string name) => typeof(Plugin).GetMethod(name, flags)!.CreateDelegate<Action>(plugin);
        Bind("OnEnable")();
        var update = Bind("LateUpdate");
        update();
        var captures = ((StartupSession)typeof(Plugin).GetField("session", flags)!.GetValue(plugin)!).Captures;
        void Press(Key key)
        {
            Keyboard.current.HeldKey = key;
            Keyboard.current.ShortcutHeld = true;
            update();
            update();
            Keyboard.current.ShortcutHeld = false;
            update();
        }
        Press(Key.F1 + 7);
        if (!captures.IsTemporary || !plugin.Logger.Warnings.Any(w => w.Contains("TMP-")))
            throw new InvalidDataException("Unavailable installation state must warn and keep manual input usable.");
        var first = captures.CaptureId;
        Press(Key.F1 + 7);
        if (!captures.IsSampling || captures.CaptureId != first) throw new InvalidDataException("Repeated Arm lost the active capture.");
        Report = true;
        Press(Key.S);
        Report = false;
        Application.Focused = false;
        Press(Key.S);
        Application.Focused = true;
        Press(Key.M);
        Press(Key.S);
        var frozen = captures.Frozen ?? throw new InvalidDataException("Stop missed.");
        if (frozen.Catalog is not { Width: 1920, Height: 1080, FrameCap: 60, VSync: 1, PluginIds: ["test.example"] })
            throw new InvalidDataException("The arm-time display and registry snapshot was lost before the first frame.");
        if (frozen.Markers.Count != 1 || frozen.Markers[0].Kind != MarkerKind.Manual)
            throw new InvalidDataException("Mark was repeated or an unfocused command was accepted.");
        using (captures.BeginExport(frozen.LastSegment.CaptureId))
        {
            Press(Key.D);
            if (captures.State != CaptureState.Writing) throw new InvalidDataException("Discard interrupted writing.");
        }
        Press(Key.F1 + 7);
        Report = true;
        Press(Key.D);
        Report = false;
        Application.Focused = false;
        Press(Key.D);
        Application.Focused = true;
        if (captures.Frozen != frozen || ((CapturePanel?)typeof(Plugin).GetField("panel", flags)!.GetValue(plugin))?.Visible == true)
            throw new InvalidDataException("Repeated Arm or a gated Discard affected the closed panel.");
        Press(Key.D);
        var panel = (CapturePanel)typeof(Plugin).GetField("panel", flags)!.GetValue(plugin)!;
        if (captures.State != CaptureState.Frozen || !panel.Views.PanelVisible || panel.Confirmation != ViewCommand.Discard)
            throw new InvalidDataException("Unsaved discard bypassed confirmation.");
        var queue = typeof(Plugin).GetMethod("Queue", flags)!.CreateDelegate<Action<ViewCommand, Guid>>(plugin);
        var firstPrompt = panel.ConfirmationId;
        Press(Key.D);
        if (panel.ConfirmationId != firstPrompt || captures.Frozen != frozen)
            throw new InvalidDataException("Repeated or held Discard confirmed a prompt.");
        queue(ViewCommand.Dismiss, firstPrompt);
        update();
        if (panel.Confirmation != ViewCommand.None || captures.Frozen != frozen)
            throw new InvalidDataException("Refusing Discard lost the capture.");
        Press(Key.D);
        queue(ViewCommand.Confirm, firstPrompt);
        update();
        if (captures.Frozen != frozen) throw new InvalidDataException("A stale confirmation was accepted.");
        queue(ViewCommand.Confirm, panel.ConfirmationId);
        update();
        Press(Key.F1 + 7);
        if (captures.CurrentSegment?.Generation != 2) throw new InvalidDataException("Could not re-arm.");
        Bind("OnDisable")();
    }
}
