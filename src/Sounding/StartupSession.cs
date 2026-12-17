// Sounding · Startup gate
//
// Purpose
//   Keep discovery and manual arming behind Keel readiness and report ownership.
// Responsibilities
//   Own one capture session and distinguish blocked input from an already retained capture.

using System;

namespace Sounding
{
    internal enum StartupGate
    {
        WaitingForStartup,
        ReportOwnsInput,
        Ready,
        Unreadable
    }

    internal enum ArmResult
    {
        None,
        Armed,
        WaitingForStartup,
        ReportOwnsInput,
        CaptureRetained,
        Unreadable
    }

    internal sealed class StartupSession : IDisposable
    {
        private readonly Action discover;
        private bool disposed;

        /// <summary>Creates the recorder for this enable cycle without running discovery or reserving a number.</summary>
        internal StartupSession(Action discover, SessionClock? clock = null, Action<CaptureSampling>? attach = null,
            Guid? sessionId = null, Func<SessionAllocation>? reserve = null, Action<string>? warn = null,
            Func<ScenarioContext>? detect = null)
        {
            this.discover = discover;
            Captures = new CaptureSession(clock ?? new SessionClock(), attach, sessionId, reserve, warn, detect);
        }

        internal CaptureSession Captures { get; }
        internal bool DiscoveryComplete { get; private set; }
        internal bool Armed => Captures.IsSampling;

        /// <summary>Runs discovery once on readiness and accepts an Arm edge only for an eligible idle session.</summary>
        internal ArmResult Advance(StartupGate gate, bool armPressed)
        {
            if (disposed)
                return ArmResult.None;

            switch (gate)
            {
                case StartupGate.WaitingForStartup:
                    return armPressed ? ArmResult.WaitingForStartup : ArmResult.None;
                case StartupGate.ReportOwnsInput:
                    return armPressed ? ArmResult.ReportOwnsInput : ArmResult.None;
                case StartupGate.Ready:
                    break;
                default:
                    return armPressed ? ArmResult.Unreadable : ArmResult.None;
            }

            if (!DiscoveryComplete)
            {
                discover();
                DiscoveryComplete = true;
            }

            if (!armPressed || Captures.External)
                return ArmResult.None;

            if (Captures.State != CaptureState.Idle)
                return ArmResult.CaptureRetained;
            if (Captures.ManualError != null || Captures.DescriptionError != null) return ArmResult.None;
            Captures.StartCapture();
            return ArmResult.Armed;
        }

        /// <summary>Blocks further input before releasing the session and clearing successful discovery.</summary>
        public void Dispose()
        {
            disposed = true;
            Captures.Dispose();
            DiscoveryComplete = false;
        }
    }
}
