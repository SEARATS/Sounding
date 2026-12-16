using System;
using Noesis;

namespace Sounding
{
    // Paint value snapshots. Neither the windows nor their event handlers need a ring or a lease.
    internal static class ViewContent
    {
        private static string Number(double? value, string unit = "") =>
            value.HasValue ? value.Value.ToString("0.0") + unit : "—";

        private static string Counter(CounterValue value, double divisor = 1, string unit = "") =>
            value.Value is long n ? (divisor == 1 ? n.ToString("N0") : Number(n / divisor, unit)) : value.Reason.ToString();

        internal static void Panel(Surface s, CapturePanel model, CaptureSession session)
        {
            var views = model.Views;
            var state = views.State;
            var frozen = session.Frozen;
            var history = session.IsSampling ? session.History : null;
            var frames = frozen?.Frames ?? history?.Frames;
            var segment = frozen?.LastSegment ?? session.CurrentSegment;
            bool review = state == CaptureState.Frozen;
            var selected = views.Selected(session);
            bool manual = !session.External;
            bool saved = frozen?.PublishedPath != null;
            bool confirming = model.Confirmation != ViewCommand.None;
            string blocked = manual ? "Unavailable in this recorder state." : "Take Manual Control to interrupt automation.";
            s.Label("Status", state + (session.CaptureId == null ? "" : manual ? " · Manual" : " · External" +
                (session.ControllerName == null ? "" : " · " + session.ControllerName)));
            var mode = state == CaptureState.Idle ? session.ManualMode : session.Mode;
            s.Caption(ViewCommand.Mode, mode == RecordingMode.Continuous ? "Continuous" : "Freeze on hitch");
            s.Enable(ViewCommand.Mode, state == CaptureState.Idle, "Choose the recording mode before arming.");
            string? scenario = session.Scenario ?? (frozen?.LatestContext ?? history?.LatestContext)?.Display;
            s.Element<FrameworkElement>("DestinationLock").Visibility = session.NameLocked
                ? Visibility.Visible : Visibility.Collapsed;
            ToolTipService.SetToolTip(s.Element<FrameworkElement>("DestinationLock"), session.CaptureNameLocked
                ? "Session and capture names and destinations are locked by a publication attempt."
                : "The session name and folder are locked. A new capture has its own name.");
            s.Label("Identity", CapturePanel.IdentityLabel(session) + (scenario == null ? "" : " · " + scenario) +
                CapturePanel.CheckpointLabel(session) + (model.ControlNotice == null ? "" : "\n" + model.ControlNotice));
            s.Enable(ViewCommand.Indicator, session.IsSampling);
            s.Caption(ViewCommand.Indicator, views.ShowIndicator(session) ? "Hide indicator" : "Show indicator");
            s.Caption(ViewCommand.Overlay, views.OverlayVisible ? "Hide overlay" : "Show overlay");
            s.Caption(ViewCommand.Place, model.Placing ? "Lock displays" : "Move displays");
            s.Caption(ViewCommand.Budget, $"Budget {model.Budget} FPS");
            bool closing = state == CaptureState.Closing;
            s.Element<Button>("Arm").Visibility = closing ? Visibility.Collapsed : Visibility.Visible;
            s.Element<Button>("Retry").Visibility = closing ? Visibility.Visible : Visibility.Collapsed;
            s.Enable(ViewCommand.Arm, manual && state == CaptureState.Idle && session.ManualError == null, session.ManualError ?? blocked);
            s.Enable(ViewCommand.Retry, closing, "No pending cleanup.");
            s.Enable(ViewCommand.Mark, manual && session.IsSampling, blocked);
            s.Enable(ViewCommand.Freeze, manual && state == CaptureState.Armed, blocked);
            s.Enable(ViewCommand.Stop, manual && session.IsSampling, blocked);
            s.Enable(ViewCommand.Cancel, manual && session.IsSampling, blocked);
            s.Element<TextBox>("Scenario").IsEnabled = manual && session.Scenario == null && !saved &&
                state != CaptureState.Closing && state != CaptureState.Writing;
            s.Enable(ViewCommand.Export, manual && review && !saved, saved ? "Already saved." : blocked);
            s.Enable(ViewCommand.Finish, manual && review && saved, manual && review ? "Export before finishing." : blocked);
            s.Enable(ViewCommand.Discard, manual && review, blocked);
            s.Enable(ViewCommand.Takeover, !manual, "No external owner.");
            s.ConfirmationId = model.ConfirmationId;
            s.Element<StackPanel>("Controls").IsEnabled = !confirming;
            s.Element<Border>("ConfirmationDialog").Visibility = confirming ? Visibility.Visible : Visibility.Collapsed;
            if (confirming)
            {
                bool cancel = model.Confirmation == ViewCommand.Cancel;
                bool discard = model.Confirmation == ViewCommand.Discard;
                s.Label("PromptTitle", cancel ? "Cancel recording?" : discard ? "Discard frozen capture?" : "Take manual control?");
                s.Label("PromptDetail", model.Warning(session));
                s.Caption(ViewCommand.Confirm, cancel ? "Yes, cancel recording" : discard ? "Yes, discard" : "Yes, take control");
                s.Caption(ViewCommand.Dismiss, cancel ? "No, keep recording" : discard ? "No, keep capture" : "No, keep automation");
            }
            s.Enable(ViewCommand.Previous, selected.HasValue && selected.Value.Number > frames![0].Number);
            s.Enable(ViewCommand.Next, selected.HasValue && selected.Value.Number < frames![frames.Count - 1].Number);
            s.Enable(ViewCommand.Worst, selected.HasValue);
            s.Enable(ViewCommand.Latest, selected.HasValue);
            s.Label("Message", closing ? "Cleanup is incomplete. Select Retry to finish releasing resources." :
                !manual ? "External Control owns this capture. Inspection remains available." :
                model.Message.Length > 0 ? model.Message :
                review ? saved ? "Saved. Finish releases this capture." : "Export before Finish, or discard the unsaved capture." :
                "Freeze records a tail. Stop now opens review immediately.");
            var pace = views.LastSecond;
            long hz = session.Clock.Frequency;
            s.Label("Summary", Number(pace.Fps));
            s.Label("Peak", Number(pace.Maximum * 1000.0 / hz, " ms"));
            s.Label("FrameCount", pace.Count.ToString("N0"));
            s.Label("Segment", segment?.Number.ToString() ?? "—");
            s.Label("Boundary", segment?.Boundary.ToString() ?? "Waiting");
            s.Label("Alignment", segment == null ? "—" : "±1 frame");
            s.Label("Retained", (frames?.Count ?? 0).ToString("N0"));
            s.Label("Overwritten", (frames?.Overwritten ?? 0).ToString("N0"));
            s.Label("TailDrops", (frozen?.TailFrameDrops ?? history?.TailFrameDrops ?? 0).ToString("N0"));
            s.Label("FrameBudget", Number(1000.0 / model.Budget, " ms"));

            var frame = selected ?? (frames != null && frames.Count > 0 ? frames[frames.Count - 1] : (FrameRecord?)null);
            var row = frame.GetValueOrDefault();
            var c = row.Counters;
            var mission = row.Mission;
            s.Label("Frame", frame?.Number.ToString("N0") ?? "—");
            s.Label("FrameSegment", frame?.Segment.Number.ToString() ?? "—");
            s.Label("Duration", frame.HasValue ? $"{(row.EndTicks - row.StartTicks) * 1000.0 / hz:0.00} ms" : "—");
            s.Label("Hitch", !frame.HasValue ? "—" : row.IsHitch ? "Yes" : "No");
            s.Label("CpuMain", frame.HasValue ? Counter(c.MainThread, 1e6, " ms") : "—");
            s.Label("CpuRender", frame.HasValue ? Counter(c.RenderThread, 1e6, " ms") : "—");
            s.Label("Draws", frame.HasValue ? Counter(c.DrawCalls) : "—");
            s.Label("Batches", frame.HasValue ? Counter(c.Batches) : "—");
            s.Label("Triangles", frame.HasValue ? Counter(c.Triangles) : "—");
            s.Label("Mission", frame.HasValue ? mission.Status.ToString() : "—");
            s.Label("MissionTime", Number(mission.Seconds, " s"));
            s.Label("Requested", Number(mission.Requested, "×"));
            s.Label("Achieved", Number(mission.Achieved, "×"));

            MemorySample? prior = null;
            var memory = frozen?.Memory ?? history?.Memory;
            if (frame.HasValue && memory != null)
            {
                for (int i = memory.Count - 1; i >= 0; i--)
                {
                    var sample = memory[i];
                    if (sample.Ticks > row.EndTicks || sample.Segment.Number != row.Segment.Number) continue;
                    prior = sample;
                    break;
                }
            }
            string absent = frame.HasValue ? "None in segment" : "—";
            s.Label("MemoryAge", prior.HasValue ? Number((row.EndTicks - prior.Value.Ticks) / (double)hz, " s") : absent);
            s.Label("Managed", prior.HasValue ? Counter(prior.Value.Counters.GcUsed, 1048576, " MiB") : "—");
            s.Label("TotalUsed", prior.HasValue ? Counter(prior.Value.Counters.TotalUsed, 1048576, " MiB") : "—");

            var markers = frozen?.Markers ?? history?.Markers;
            CaptureMarker? marker = null;
            if (frame.HasValue && markers != null)
            {
                for (int i = markers.Count - 1; i >= 0; i--)
                {
                    var item = markers[i];
                    if (item.Ticks > row.EndTicks || item.Segment.Number != row.Segment.Number) continue;
                    marker = item;
                    break;
                }
            }
            s.Label("Marker", marker?.Kind.ToString() ?? absent);
            s.Label("MarkerAge", Number((row.EndTicks - marker?.Ticks) * 1000.0 / hz, " ms"));
        }

        internal static void Overlay(Surface s, CapturePanel model)
        {
            var views = model.Views;
            var plot = views.Plot;
            s.Label("Fps", "Game FPS   " + Number(views.LastSecond.Fps));
            s.Label("Mode", views.State.ToString());
            double budget = 1000.0 / model.Budget;
            var peaks = plot.Peaks;
            var medians = plot.Medians;
            s.Label("BudgetLabel", $"Budget {budget:0.0} ms");
            s.Label("WindowLabel", $"Last {FramePlot.Seconds} s (ms)");
            s.Element<Rectangle>("BudgetLine").Margin = new Thickness(0, FramePlot.Y(budget, peaks.FrameMs, 58), 0, 0);
            s.Label("FrameMedian", Number(medians.FrameMs));
            s.Label("FramePeak", Number(peaks.FrameMs));
            s.Label("MainMedian", Number(medians.MainMs));
            s.Label("MainPeak", Number(peaks.MainMs));
            s.Label("RenderMedian", Number(medians.RenderMs));
            s.Label("RenderPeak", Number(peaks.RenderMs));
            s.Label("GpuLabel", plot.GpuClockUnreliable ? "GPU unavailable (clock precision)" : "GPU (unaligned)");
            s.Label("GpuMedian", plot.GpuClockUnreliable ? "" : Number(medians.GpuReceivedMs));
            s.Label("GpuPeak", plot.GpuClockUnreliable ? "" : Number(peaks.GpuReceivedMs));
            Draw("Frames", 58, peaks.FrameMs, c => c.FrameMs);
            Draw("Main", 21, peaks.MainMs, c => c.MainMs);
            Draw("Render", 21, peaks.RenderMs, c => c.RenderMs);
            Draw("Gpu", 21, peaks.GpuReceivedMs, c => c.GpuReceivedMs);

            void Draw(string name, int height, double? max, Func<FramePlot.Column, double?> read)
            {
                if (!max.HasValue)
                {
                    s.Element<Path>(name).Data = null;
                    return;
                }
                var geometry = new StreamGeometry();
                using (var context = geometry.Open())
                {
                    for (int x = 0; x < plot.Width; x++)
                    {
                        var value = read(plot[x]);
                        if (!value.HasValue) continue;
                        float y = FramePlot.Y(value.Value, max, height);
                        context.BeginFigure(new Point(x + .5f, height), false, false);
                        context.LineTo(new Point(x + .5f, y), true, false);
                    }
                    context.Close();
                }
                s.Element<Path>(name).Data = geometry;
            }
        }
    }
}
