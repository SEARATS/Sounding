using System;
using System.Threading.Tasks;

namespace Sounding
{
    internal enum ViewCommand
    {
        None, Panel, Overlay, Indicator, Place, Reset, Budget, Arm, Mark, Freeze, Stop, Cancel,
        Previous, Next, Worst, Latest, Export, Finish, Discard,
        ClosePanel, CloseOverlay, CloseIndicator
    }

    // A visible control names the recording it was painted for. Apply its command in LateUpdate,
    // after checking focus and Keel's current input gate, never from inside a Noesis event.
    internal sealed class CapturePanel
    {
        internal readonly CaptureViews Views = new CaptureViews(256);
        private readonly CaptureWriter writer;
        private Task<string>? export;
        private Guid exportId;

        internal CapturePanel(CaptureWriter? writer = null) => this.writer = writer ?? new CaptureWriter();
        internal bool Placing { get; private set; }
        internal int Budget { get; private set; } = 60;
        internal string Message { get; private set; } = "";
        internal string? ControlNotice { get; set; }
        internal string Scenario { get; set; } = "Baseline";
        internal Guid Target { get; private set; }
        internal bool Visible => Views.PanelVisible || Views.OverlayVisible;

        internal CaptureView Refresh(CaptureSession session)
        {
            CaptureView due = Views.Refresh(session);
            if ((due & CaptureView.Panel) == 0) return due;
            var frozen = session.Frozen;
            Guid id = Identity(session);
            if (id != Target)
            {
                Target = id;
                Message = "";
            }
            if (frozen != null && frozen.Frames.Count != 0 && Views.Selected(session) == null)
                Views.Select(session, id, frozen.Frames[frozen.Frames.Count - 1].Number);
            if (export != null && export.IsCompleted)
            {
                if (exportId == Target)
                {
                    if (export.IsFaulted)
                        Message = "Export failed. " + export.Exception!.GetBaseException().Message;
                    else
                        Message = export.IsCanceled ? "Export canceled." : "Saved to " + export.Result;
                }
                export = null;
            }
            return due;
        }

        internal void LeaveMission(CaptureSession session)
        {
            if (Views.PanelVisible) session.Mark(MarkerKind.PanelHidden);
            if (Views.OverlayVisible) session.Mark(MarkerKind.OverlayHidden);
            Views.PanelVisible = Views.OverlayVisible = Placing = false;
        }

        internal static Guid Identity(CaptureSession session) =>
            session.CaptureId ?? Guid.Empty;

        internal static string IdentityLabel(CaptureSession session) =>
            (session.CaptureRef ?? session.SessionRef ?? "Unassigned") +
            (session.IdentityWarning == null ? "" : "  ·  " + session.IdentityWarning);

        internal static string IndicatorLabel(CaptureSession session)
        {
            bool tail = session.State == CaptureState.Tail;
            if (session.IsTemporary) return tail ? "Tail · temporary" : "Recording · temporary";
            if (session.IdentityWarning != null) return tail ? "Tail · check IDs" : "Recording · check IDs";
            return tail ? "Recording tail" : "Recording";
        }

        internal void Apply(ViewCommand command, Guid target, StartupSession startup, StartupGate gate,
            string exportRoot)
        {
            if (gate != StartupGate.Ready) return;
            var session = startup.Captures;
            // Title clicks arrive through the same input gate as panel controls. A late
            // close must never toggle a closed window open or affect a new recording.
            if (command == ViewCommand.ClosePanel || command == ViewCommand.CloseOverlay ||
                command == ViewCommand.CloseIndicator)
            {
                if (target != Identity(session)) return;
                if (command == ViewCommand.CloseIndicator)
                {
                    if (session.IsSampling) Views.HiddenIndicator = target;
                    return;
                }
                if (command == ViewCommand.CloseOverlay)
                {
                    if (Views.OverlayVisible) session.Mark(MarkerKind.OverlayHidden);
                    Views.OverlayVisible = false;
                    return;
                }
                if (!Views.PanelVisible) return;
                command = ViewCommand.Panel;
            }
            if (command == ViewCommand.Panel)
            {
                Views.PanelVisible = !Views.PanelVisible;
                if (!Views.PanelVisible) Placing = false;
                session.Mark(Views.PanelVisible ? MarkerKind.PanelShown : MarkerKind.PanelHidden);
                return;
            }
            if (!Views.PanelVisible || target != Identity(session)) return;

            switch (command)
            {
                case ViewCommand.Overlay:
                    Views.OverlayVisible = !Views.OverlayVisible;
                    session.Mark(Views.OverlayVisible ? MarkerKind.OverlayShown : MarkerKind.OverlayHidden);
                    return;
                case ViewCommand.Indicator:
                    if (session.IsSampling)
                        Views.HiddenIndicator = Views.HiddenIndicator == target ? Guid.Empty : target;
                    return;
                case ViewCommand.Place: Placing = !Placing; return;
                case ViewCommand.Reset: Placing = false; return;
                case ViewCommand.Budget: Budget = Budget == 60 ? 120 : Budget == 120 ? 30 : 60; return;
                case ViewCommand.Arm:
                    if (session.State == CaptureState.Idle || session.State == CaptureState.Closing)
                        startup.Advance(gate, true);
                    return;
                case ViewCommand.Mark: session.Mark(); return;
                case ViewCommand.Freeze: session.Freeze(); return;
                case ViewCommand.Stop: session.Stop(); return;
                case ViewCommand.Cancel: session.Cancel(); return;
            }

            var frozen = session.Frozen;
            if (frozen == null) return;
            switch (command)
            {
                case ViewCommand.Finish: session.Finish(target); return;
                case ViewCommand.Discard: session.Discard(target); return;
                case ViewCommand.Export:
                    if (session.State != CaptureState.Frozen || export != null) return;
                    exportId = target;
                    export = writer.ExportAsync(session, target, exportRoot, Scenario, Views.Selected(session)?.Number);
                    Message = "Writing capture...";
                    return;
            }

            var frames = frozen.Frames;
            if (frames.Count == 0) return;
            long selected = Views.Selected(session)?.Number ?? frames[frames.Count - 1].Number;
            long number = selected;
            switch (command)
            {
                case ViewCommand.Previous: number = selected - 1; break;
                case ViewCommand.Next: number = selected + 1; break;
                case ViewCommand.Latest: number = frames[frames.Count - 1].Number; break;
                case ViewCommand.Worst:
                    ulong worst = 0;
                    for (int i = 0; i < frames.Count; i++)
                    {
                        var row = frames[i];
                        ulong length = unchecked((ulong)(row.EndTicks - row.StartTicks));
                        if (length > worst) { worst = length; number = row.Number; }
                    }
                    break;
            }
            Views.Select(session, target, number);
        }
    }
}
