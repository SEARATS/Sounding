// Sounding · Player frame boundaries
//
// Purpose
//   Measure player frame intervals using an available timing source.
// Responsibilities
//   Manage heartbeat installation, transitions, and teardown.

using System;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace Sounding
{
    // Per-arm target. Never compete with a replacement loop or re-install during capture.
    internal sealed class FrameHeartbeat : IDisposable
    {
        private CaptureSampling? sampling;
        private readonly PlayerLoopSystem.UpdateFunction callback;
        private bool installed;
        private bool fallback;
        private int? lastFrame;

        /// <summary>Attempts one installation after TimeUpdate and leaves Update available if the loop cannot be used.</summary>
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

        /// <summary>Accepts player-loop edges only until this capture switches to fallback.</summary>
        private void OnLoop()
        {
            if (sampling != null && !fallback)
                Pulse(Time.frameCount);
        }

        /// <summary>Permanently selects Update for this capture if the expected loop edge did not arrive.</summary>
        internal void Update()
        {
            if (sampling == null) return;
            int frame = Time.frameCount;
            if (frame == lastFrame) return;
            fallback = true;
            Pulse(frame);
        }

        /// <summary>Suppresses duplicate frame numbers and reports gaps using wraparound arithmetic.</summary>
        private void Pulse(int frame)
        {
            if (lastFrame == frame) return;
            bool skipped = lastFrame.HasValue && unchecked(frame - lastFrame.Value) != 1;
            lastFrame = frame;
            sampling!.Heartbeat(fallback ? FrameBoundary.UpdateFallback : FrameBoundary.PlayerLoopStart, skipped);
        }

        /// <summary>Disconnects sampling first and publishes a revised loop only if it contained this registration.</summary>
        public void Dispose()
        {
            sampling = null;
            if (!installed) return;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            if (Remove(ref loop)) PlayerLoop.SetPlayerLoop(loop);
            installed = false;
        }

        /// <summary>Removes matching callbacks recursively while preserving peer nodes and their relative order.</summary>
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
