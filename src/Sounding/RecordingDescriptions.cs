using System;

namespace Sounding
{
    internal sealed partial class CaptureSession
    {
        internal bool DetectionEnabled { get; set; } = true;
        internal Action<bool>? SaveDetection { get; set; }
        internal string? DescriptionError { get; private set; }
        internal bool MayDescribe => !External && !PendingRelease &&
            (State == CaptureState.Idle || IsSampling || State == CaptureState.Frozen && Frozen!.PublishedPath == null);

        internal void ToggleDetection()
        {
            if (State != CaptureState.Idle || External) return;
            SaveDetection?.Invoke(!DetectionEnabled);
            DetectionEnabled = !DetectionEnabled;
        }

        // Validate a proposed edit before replacing the plan. A skipped checkpoint
        // cannot commit stale text while the user corrects an invalid field.
        internal bool Describe(Guid target, string session, string capture, string scenario)
        {
            if (!MayDescribe || target != (CaptureId ?? Guid.Empty)) return false;
            string? name = session.Length == 0 ? null : session;
            string? title = capture.Length == 0 ? null : capture;
            if (NameLocked && name != SessionName || CaptureNameLocked && title != CaptureName) return false;
            if (!RecordingText.Valid(session, 64, true)) return Invalid("Session name", 64);
            if (!RecordingText.Valid(capture, 64, true)) return Invalid("Capture name", 64);
            if (scenario.Length != 0 && (!RecordingText.Valid(scenario, 128, false) || !ScenarioContext.SafeTitle(scenario)))
                return Invalid("Scenario", 128);
            if (InstallationRoot != null && CaptureRef != null && Destination == null)
            {
                try
                {
                    planned = CheckpointDestination.Create(InstallationRoot, SessionRef!, Clock.UtcAnchor.ToLocalTime(),
                        name, CaptureRef, title, sessionDirectory);
                }
                catch (CheckpointPathException error)
                {
                    DescriptionError = error.Message;
                    return false;
                }
            }
            SessionName = name;
            CaptureName = title;
            Scenario = scenario.Length == 0 ? null : scenario;
            var history = History ?? Frozen?.History;
            if (history != null)
            {
                history.SessionName = SessionName;
                history.CaptureName = CaptureName;
                history.Scenario = Scenario;
            }
            DescriptionError = null;
            return true;

            bool Invalid(string field, int limit)
            {
                DescriptionError = $"{field} needs up to {limit} characters. Omit paths, personal details, and line breaks.";
                return false;
            }
        }

        internal string? PreviewPath
        {
            get
            {
                if (planned == null || DescriptionError != null) return null;
                var format = lockedFormat ?? ReadFormat?.Invoke() ?? Format;
                return planned.FinalPath + (format == CaptureFormat.Compressed ? ".zip" : "");
            }
        }

        internal bool Shortened => planned?.Shortened == true;
        internal string? PlannedCheckpoints => Checkpoints == null ? null : planned?.DirectoryPath;
    }
}
