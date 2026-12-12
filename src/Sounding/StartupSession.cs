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
        Unreadable
    }

    internal sealed class StartupSession : IDisposable
    {
        private readonly Action discover;
        private bool disposed;

        internal StartupSession(Action discover, SessionClock? clock = null)
        {
            this.discover = discover;
            Captures = new CaptureSession(clock ?? new SessionClock());
        }

        internal CaptureSession Captures { get; }
        internal bool DiscoveryComplete { get; private set; }
        internal bool Armed => Captures.CurrentSegment != null;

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
                    if (!Armed && !atMainMenu)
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

            if (Armed)
            {
                Captures.EndCapture();
                return ArmResult.Disarmed;
            }

            Captures.StartCapture();
            return ArmResult.Armed;
        }

        public void Dispose()
        {
            disposed = true;
            Captures.EndCapture();
            DiscoveryComplete = false;
        }
    }
}
