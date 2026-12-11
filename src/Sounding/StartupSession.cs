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

        internal StartupSession(Action discover) => this.discover = discover;

        internal bool DiscoveryComplete { get; private set; }
        internal bool Armed { get; private set; }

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

            Armed = !Armed;
            return Armed ? ArmResult.Armed : ArmResult.Disarmed;
        }

        public void Dispose()
        {
            disposed = true;
            Armed = false;
            DiscoveryComplete = false;
        }
    }
}
