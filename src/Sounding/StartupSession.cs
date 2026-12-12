using System;

namespace Sounding
{
    internal enum StartupGate
    {
        WaitingForStartup,
        ReportOwnsInput,
        Ready,
        ManualOnly,
        Unreadable
    }

    internal enum ArmResult
    {
        None,
        Armed,
        Disarmed,
        WaitingForStartup,
        ReportOwnsInput,
        NeedsMainMenu,
        CaptureRetained,
        CleanupRetried,
        Unreadable
    }

    internal sealed class StartupSession : IDisposable
    {
        private readonly Action discover;
        private bool disposed;

        internal StartupSession(Action discover, SessionClock? clock = null, Action<CaptureSampling>? attach = null)
        {
            this.discover = discover;
            Captures = new CaptureSession(clock ?? new SessionClock(), attach);
        }

        internal CaptureSession Captures { get; }
        internal bool DiscoveryComplete { get; private set; }
        internal bool Armed => Captures.IsSampling;

        internal ArmResult Advance(StartupGate gate, bool armPressed, bool atMainMenu = false)
        {
            if (disposed)
                return ArmResult.None;

            switch (gate)
            {
                case StartupGate.WaitingForStartup:
                    return armPressed ? ArmResult.WaitingForStartup : ArmResult.None;
                case StartupGate.ReportOwnsInput:
                    return armPressed ? ArmResult.ReportOwnsInput : ArmResult.None;
                case StartupGate.Unreadable:
                    return armPressed ? ArmResult.Unreadable : ArmResult.None;
                case StartupGate.ManualOnly:
                    if (!armPressed)
                        return ArmResult.None;
                    if (Captures.State == CaptureState.Idle && !atMainMenu)
                        return ArmResult.NeedsMainMenu;
                    break;
            }

            if (!DiscoveryComplete)
            {
                discover();
                DiscoveryComplete = true;
            }

            if (!armPressed)
                return ArmResult.None;

            if (Captures.State == CaptureState.Closing)
            {
                Captures.RetryCleanup();
                return ArmResult.CleanupRetried;
            }
            if (Captures.Cancel())
                return ArmResult.Disarmed;

            if (Captures.State != CaptureState.Idle)
                return ArmResult.CaptureRetained;
            Captures.StartCapture();
            return ArmResult.Armed;
        }

        public void Dispose()
        {
            disposed = true;
            Captures.Dispose();
            DiscoveryComplete = false;
        }
    }
}
