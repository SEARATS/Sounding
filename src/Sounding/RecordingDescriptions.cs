// Sounding · Manual recording descriptions
//
// Purpose
//   Keep panel edits and path previews consistent with the recording metadata.
// Responsibilities
//   Validate descriptions, refresh the destination plan while it is editable,
//   and save the automatic scenario detection preference through configuration.
// Design considerations
//   The session name lasts until disable. Releasing a capture clears its name
//   and scenario override while leaving any session directory lock in place.
//   Reopening a saved recording reads its metadata independently of these edits.
// Design references
//   Sections 05, 103, 110–111, and 115–116 of the development specification.

using System;

namespace Sounding
{
    internal sealed partial class CaptureSession
    {
        internal bool DetectionEnabled { get; set; } = true;
        // The plugin supplies the configuration callback. Offline sessions may omit it.
        internal Action<bool>? SaveDetection { get; set; }
        internal string? DescriptionError { get; private set; }
        internal bool MayDescribe => !External && !PendingRelease &&
            (State == CaptureState.Idle || IsSampling || State == CaptureState.Frozen && Frozen!.PublishedPath == null);

        /// <summary>Saves and toggles the detection preference while idle and under manual control.</summary>
        internal void ToggleDetection()
        {
            if (State != CaptureState.Idle || External) return;
            SaveDetection?.Invoke(!DetectionEnabled);
            DetectionEnabled = !DetectionEnabled;
        }

        /// <summary>
        /// Applies a manual edit for the current capture, or prepares the next capture for <see cref="Guid.Empty"/>.
        /// Empty names select generated defaults, and an empty scenario clears the override.
        /// </summary>
        internal bool Describe(Guid target, string session, string capture, string scenario)
        {
            if (!MayDescribe || target != (CaptureId ?? Guid.Empty)) return false;
            string? name = session.Length == 0 ? null : session;
            string? title = capture.Length == 0 ? null : capture;
            if (NameLocked && name != SessionName || CaptureNameLocked && title != CaptureName) return false;
            // Keep the accepted text and plan until the entire edit validates. A description
            // error hides the old preview and makes the checkpoint scheduler skip the write.
            if (!RecordingText.Valid(session, 64, true)) return Invalid("Session name", 64);
            if (!RecordingText.Valid(capture, 64, true)) return Invalid("Capture name", 64);
            // The scenario title check also caps its UTF-16 length at 128 code units.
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
            // Retain up to 64 text elements in each display name. The planner limits
            // each filesystem suffix to 32 text elements and may shorten it further.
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

        /// <summary>Returns the planned final path when descriptions are valid, using the locked format once chosen.</summary>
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
