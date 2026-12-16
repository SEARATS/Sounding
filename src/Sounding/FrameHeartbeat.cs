using System;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace Sounding
{
    internal enum FrameBoundary { PlayerLoopStart, UpdateFallback }
    internal enum MarkerKind { Manual, BoundaryChanged, FrameSkipped, SceneChanged, ClockReset, MissionChanged, Hitch, PanelShown, PanelHidden, OverlayShown, OverlayHidden, External, ManualTakeover, ScenarioChanged }
    internal readonly struct CaptureMarker
    {
        internal readonly long Order;
        internal readonly ScenarioContext Previous, Current;
        internal readonly long? Frame, Start;
        internal readonly MissionReading Mission;

        internal CaptureMarker(CaptureSegment segment, long ticks, MarkerKind kind, long order = 0,
            ScenarioContext previous = default, ScenarioContext current = default,
            long? frame = null, long? start = null, MissionReading mission = default)
        {
            Order = order;
            Previous = previous;
            Current = current;
            Frame = frame;
            Start = start;
            Mission = mission;
            Segment = segment;
            Ticks = ticks;
            Kind = kind;
        }
        internal CaptureSegment Segment { get; }
        internal long Ticks { get; }
        internal MarkerKind Kind { get; }
    }

    // Per-arm target. Never compete with a replacement loop or re-install during capture.
    internal sealed class FrameHeartbeat : IDisposable
    {
        private CaptureSampling? sampling;
        private readonly PlayerLoopSystem.UpdateFunction callback;
        private bool installed;
        private bool fallback;
        private int? lastFrame;

        internal FrameHeartbeat(CaptureSampling sampling)
        {
            this.sampling = sampling;
            callback = OnLoop;
            sampling.Own(this);
            try
            {
                var loop = PlayerLoop.GetCurrentPlayerLoop();
                var list = loop.subSystemList;
                int index = list == null ? -1 : Array.FindIndex(list, item => item.type == typeof(TimeUpdate));
                if (index >= 0)
                {
                    // The time update establishes the frame number. Run before script updates.
                    var nodes = new PlayerLoopSystem[list!.Length + 1];
                    Array.Copy(list, nodes, index + 1);
                    nodes[index + 1] = new PlayerLoopSystem { type = typeof(FrameHeartbeat), updateDelegate = callback };
                    Array.Copy(list, index + 1, nodes, index + 2, list.Length - index - 1);
                    loop.subSystemList = nodes;
                    installed = true;
                    PlayerLoop.SetPlayerLoop(loop);
                    return;
                }
            }
            catch (Exception)
            {
                // A partially applied installation is still ours to remove at cutoff.
            }
            fallback = true;
        }

        private void OnLoop()
        {
            if (sampling != null && !fallback)
                Pulse(Time.frameCount);
        }

        internal void Update()
        {
            if (sampling == null) return;
            int frame = Time.frameCount;
            if (frame == lastFrame) return;
            fallback = true;
            Pulse(frame);
        }

        private void Pulse(int frame)
        {
            if (lastFrame == frame) return;
            bool skipped = lastFrame.HasValue && unchecked(frame - lastFrame.Value) != 1;
            lastFrame = frame;
            sampling!.Heartbeat(fallback ? FrameBoundary.UpdateFallback : FrameBoundary.PlayerLoopStart, skipped);
        }

        public void Dispose()
        {
            sampling = null;
            if (!installed) return;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            if (Remove(ref loop)) PlayerLoop.SetPlayerLoop(loop);
            installed = false;
        }

        private bool Remove(ref PlayerLoopSystem parent)
        {
            var nodes = parent.subSystemList;
            if (nodes == null) return false;
            // Walk backwards so splicing children into a removed slot leaves earlier indices valid.
            for (int i = nodes.Length - 1; i >= 0; i--)
            {
                var node = nodes[i];
                bool childChanged = node.subSystemList != null && Remove(ref node);
                if (node.type == typeof(FrameHeartbeat) && node.updateDelegate == callback)
                {
                    // A peer can attach children beneath our node after installation.
                    var children = node.subSystemList ?? Array.Empty<PlayerLoopSystem>();
                    var kept = new PlayerLoopSystem[nodes.Length - 1 + children.Length];
                    Array.Copy(nodes, kept, i);
                    Array.Copy(children, 0, kept, i, children.Length);
                    Array.Copy(nodes, i + 1, kept, i + children.Length, nodes.Length - i - 1);
                    nodes = kept;
                }
                else if (childChanged)
                {
                    // Leave the current loop intact until SetPlayerLoop succeeds.
                    if (nodes == parent.subSystemList) nodes = (PlayerLoopSystem[])nodes.Clone();
                    nodes[i] = node;
                }
            }
            if (nodes == parent.subSystemList) return false;
            parent.subSystemList = nodes;
            return true;
        }
    }
}
